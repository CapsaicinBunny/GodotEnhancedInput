/** @format */

import { element, icon } from "../core/dom.js";
import { compact } from "../core/layout.js";
import { site, sitePage } from "../core/site.js";

// The version menu in the header, from the edition's versions.json:
//   { current: "<id>", versions: [{ id, label, status, href }] }
// Choosing another edition opens the same page there when it exists, and its home otherwise.
// On the version archive page it also lists every edition.
//
// slots.wide is in the header's second row; slots.compact is the row under a narrow header.
export async function versionNavigation ( slots )
{
  if ( !slots ) return;
  const response = await fetch( sitePage( "versions.json" ) );
  if ( !response.ok ) return;
  const { current, versions } = await response.json();
  const active = versions.find( version => version.id === current );
  if ( !active ) return;

  const picker = element( "details", "gei-doc-version" );
  const summary = element( "summary", "gei-version-trigger" );
  summary.setAttribute( "aria-label", `Version ${ active.label }${ active.status ? ", " + active.status : "" }. Change version` );
  summary.append( element( "span", "gei-version-prefix", "Version:" ), element( "strong", "gei-version-label", active.label ) );
  appendStatus( summary, active );
  summary.append( icon( "chevron-down", "gei-version-chevron" ) );

  const panel = element( "div", "gei-version-panel" );
  const list = element( "ul", "gei-version-list" );
  const archive = document.querySelector( "#version-archive + p" );
  const archiveList = element( "ul", "gei-version-list gei-version-archive" );
  for ( const version of versions )
  {
    const row = element( "li" );
    const choice = editionLink( version );
    if ( version.id === current ) choice.setAttribute( "aria-current", "true" );
    else choice.addEventListener( "click", event =>
    {
      if ( event.ctrlKey || event.metaKey || event.shiftKey || event.altKey ) return;
      event.preventDefault();
      openEdition( version );
    } );
    row.append( choice );
    list.append( row );

    if ( archive )
    {
      const archived = element( "li" );
      archived.append( editionLink( version ) );
      archiveList.append( archived );
    }
  }
  const allVersions = element( "a", "gei-version-all gei-nav-link", "Archived versions" );
  allVersions.href = sitePage( "versions.html" ).href;
  panel.append( list, allVersions );
  picker.append( summary, panel );
  const place = () =>
  {
    picker.open = false;
    ( compact.matches ? slots.compact : slots.wide ).append( picker );
  };
  place();
  compact.addEventListener( "change", place );
  archive?.after( archiveList );

  document.addEventListener( "click", event =>
  {
    if ( !picker.contains( event.target ) ) picker.open = false;
  } );
  picker.addEventListener( "keydown", event =>
  {
    if ( event.key !== "Escape" || !picker.open ) return;
    event.stopPropagation();
    picker.open = false;
    summary.focus();
  } );
}

function appendStatus ( container, version )
{
  if ( !version.status ) return;
  const status = element( "span", "gei-version-status", version.status );
  status.dataset.status = version.status.toLowerCase();
  container.append( status );
}

function editionLink ( version )
{
  const link = element( "a", "gei-version-choice gei-nav-link" );
  link.href = new URL( version.href, site ).href;
  link.append( element( "span", "gei-version-name", version.label ) );
  appendStatus( link, version );
  return link;
}

async function openEdition ( version )
{
  const destination = new URL( version.href, site );
  const page = location.pathname.slice( site.pathname.length );
  const equivalent = new URL( page, destination );
  try
  {
    const exists = await fetch( equivalent, { method: "HEAD" } );
    if ( exists.ok )
    {
      equivalent.search = location.search;
      equivalent.hash = location.hash;
      location.assign( equivalent );
      return;
    }
  }
  catch { /* Open the selected documentation home if the page cannot be found. */ }
  location.assign( destination );
}
