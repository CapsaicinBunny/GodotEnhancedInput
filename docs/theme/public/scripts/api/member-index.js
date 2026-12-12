/** @format */

import { element } from "../core/dom.js";

const sections = new Map( [
  [ "constructors", "Constructor" ],
  [ "fields", "Field" ],
  [ "properties", "Property" ],
  [ "methods", "Method" ],
  [ "events", "Event" ],
  [ "operators", "Operator" ],
  [ "extension-methods", "Extension method" ],
  [ "extensionmethods", "Extension method" ],
] );

export function memberIndex ()
{
  const article = document.querySelector( "article[data-uid]" );
  if ( !article || article.querySelector( ".gei-member-browser" ) ) return;
  const members = [];
  let first;
  for ( const heading of article.querySelectorAll( ":scope > h2[id]" ) )
  {
    const kind = sections.get( heading.id.toLowerCase() );
    if ( !kind ) continue;
    for (
      let member = heading.nextElementSibling;
      member && member.tagName !== "H2";
      member = member.nextElementSibling
    )
    {
      if ( !member.matches( "h3[data-uid][id]" ) ) continue;
      const name = ( member.querySelector( ":scope > span" ) || member ).textContent.trim();
      let summary = "", signature = "", type = null;
      for (
        let detail = member.nextElementSibling;
        detail && !detail.matches( "h2,h3,a[data-overload]" );
        detail = detail.nextElementSibling
      )
      {
        if ( detail.matches( ".summary" ) && !summary ) summary = ( detail.querySelector( "p" ) || detail ).textContent.trim();
        if ( !type && detail.matches( "dl.returns, dl.fieldValue, dl.propertyValue, dl.eventType, dl.field-value, dl.property-value, dl.event-type" ) )
        {
          type = detail.querySelector( "dt" );
        }
        if ( !signature && detail.matches( ".codewrapper, .gei-api-signature" ) )
          signature = ( detail.matches( "pre" ) ? detail : detail.querySelector( "pre" ) )?.textContent.trim() || "";
      }
      members.push( { kind, name, summary, signature, type, id: member.id } );
      first ||= heading;
    }
  }
  if ( !members.length ) return;
  const panel = element( "section", "gei-member-browser" );
  panel.setAttribute( "aria-label", "API member browser" );
  panel.id = "gei-member-index";
  const disclosure = element( "details", "gei-member-disclosure" );
  disclosure.open = true;
  disclosure.append( element( "summary", "gei-member-title", `Member index (${ members.length })` ) );
  panel.append( disclosure );
  const controls = element( 'div', 'gei-member-controls' );

  // Member search
  const search = element( 'input', 'form-control' );

  search.type = 'search';
  search.id = 'gei-member-search';
  search.name = 'member-search';
  search.placeholder = 'Filter members…';
  search.autocomplete = 'off';
  search.spellcheck = false;

  search.setAttribute( 'aria-label', 'Filter API members' );

  // Member type filter
  const select = element( 'select', 'form-select' );

  select.id = 'gei-member-kind';
  select.name = 'member-kind';

  select.setAttribute( 'aria-label', 'Member type' );
  for ( const kind of [ "All", ...new Set( members.map( ( m ) => m.kind ) ) ] )
  {
    const option = element(
      "option",
      "",
      kind === "All" ? `All (${ members.length })` : `${ kind } (${ members.filter( ( m ) => m.kind === kind ).length })`,
    );
    option.value = kind;
    select.append( option );
  }
  const sort = element( "select", "form-select" );
  sort.id = "gei-member-sort"; sort.name = "member-sort";
  sort.setAttribute( "aria-label", "Sort members" );
  for ( const [ value, label ] of [ [ "original", "By kind" ], [ "asc", "Name A–Z" ], [ "desc", "Name Z–A" ] ] )
  {
    const option = element( "option", "", label ); option.value = value; sort.append( option );
  }
  const clear = element( "button", "gei-code-button", "Clear" ); clear.type = "button";
  controls.append( search, select, sort, clear );
  disclosure.append( controls );
  const status = element( "p", "gei-member-status" );
  status.setAttribute( "role", "status" );
  disclosure.append( status );
  const scroll = element( "div", "gei-member-scroll" );
  const table = element( "table", "gei-member-table" );
  const head = table.createTHead().insertRow();
  for ( const title of [ "Kind", "Type / Returns", "Member", "Description" ] )
  {
    const th = element( "th", "", title );
    th.scope = "col";
    head.append( th );
  }
  const tbody = table.createTBody();
  scroll.append( table );
  disclosure.append( scroll );
  for ( const m of members )
  {
    const row = tbody.insertRow();
    row.insertCell().textContent = m.kind;
    const typeCell = row.insertCell();
    const type = m.type;
    if ( type )
    {
      for ( const child of type.childNodes ) typeCell.append( child.cloneNode( true ) );
      for ( const child of typeCell.querySelectorAll( "[id]" ) ) child.removeAttribute( "id" );
    } else
    {
      typeCell.textContent = inferType( m ) || "—";
    }
    const link = element( "a", "", m.name );
    link.href = "#" + encodeURIComponent( m.id );
    if ( m.signature ) link.title = m.signature;
    row.insertCell().append( link );
    row.insertCell().textContent = m.summary || "—";
    m.row = row;
  }
  function update ()
  {
    const query = search.value.trim().toLowerCase();
    const ordered = [ ...members ];
    if ( sort.value !== "original" ) ordered.sort( ( a, b ) => a.name.localeCompare( b.name, undefined, { numeric: true } ) * ( sort.value === "desc" ? -1 : 1 ) );
    for ( const m of ordered ) tbody.append( m.row );
    scroll.scrollTop = 0;
    let count = 0;
    for ( const m of members )
    {
      const visible =
        ( select.value === "All" || select.value === m.kind ) &&
        `${ m.name } ${ m.summary } ${ m.signature }`.toLowerCase().includes( query );
      m.row.hidden = !visible;
      if ( visible ) count++;
    }
    status.textContent = `${ count } of ${ members.length } members`;
    table.hidden = !count;
  }
  search.addEventListener( "input", update );
  select.addEventListener( "change", update );
  sort.addEventListener( "change", update );
  clear.addEventListener( "click", () => { search.value = ""; select.value = "All"; sort.value = "original"; update(); search.focus(); } );
  for ( const heading of new Set( members.map( m => document.getElementById( m.id ) ).filter( Boolean ) ) )
  {
    // A compact return link on each member, outside the signature itself. Its text comes from CSS so
    // the heading's text, which DocFX copies into the article outline, stays the member name.
    const back = element( "a", "gei-back-index" ); back.href = "#gei-member-index";
    back.dataset.label = "↑ Index"; back.setAttribute( "aria-label", "Back to the member index" );
    heading.append( back );
  }
  first.before( panel );
  update();
}

// Conservative fallback: do not pretend to parse arbitrary C# declarations.
function inferType ( m )
{
  if ( m.kind === "Constructor" ) return "";
  const name = m.name.split( "(" )[ 0 ].trim().split( "<" )[ 0 ];
  if ( !/^[A-Za-z_][\w]*$/.test( name ) ) return "";
  const signature = m.signature.replace( /^\s*(?:\[[^\n]*\]\s*)+/g, "" );
  const pattern = new RegExp( "^(?:(?:public|private|protected|internal|static|virtual|override|abstract|sealed|readonly|const|new|unsafe|extern|async|required|event)\\s+)*(.+?)\\s+" + name + "(?=\\s*(?:[({=;<]|$))" );
  const type = signature.match( pattern )?.[ 1 ]?.trim();
  return type && !/[{};=()]/.test( type ) && !/\b(?:public|private|protected|internal)\b/.test( type ) ? type : "";
}
