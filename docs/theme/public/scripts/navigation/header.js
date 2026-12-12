/** @format */

import { element, icon, iconButton, isEditable } from "../core/dom.js";
import { compact } from "../core/layout.js";
import { REPOSITORY, SECTIONS, sitePage } from "../core/site.js";
import { densityMenu } from "./density.js";

// Rebuilds DocFX's single-row navbar as a documentation header modelled on Unity's.
//
// Wide screens (992px and up):
//   [menu] [logo · name]                      [Search documentation  Ctrl K] [Aa] [theme] [GitHub]
//   [Version: v1 ⌄] | Home  Manual  API reference                                        [Download]
//
// Narrow screens: search becomes an icon that opens the box over the top row, the sections a
// dropdown beside a sidebar button, and the version menu a row under the header that scrolls away.
//   [logo · name]                                             [search] [Aa] [theme] [GitHub]
//   [sidebar] | Manual                                                                       ⌄
//   Version: v1 ⌄
//
// It moves DocFX's own #navbar (theme picker) and #search form rather than copying them, so
// DocFX still renders into them and keeps its search behaviour. DocFX's section links, which it
// renders into #navbar as dropdowns, are hidden by CSS: the section tabs replace them and the
// sidebar holds each section's pages.
export function buildHeader ( section )
{
  const header = document.querySelector( "body > header" );
  const legacy = header?.querySelector( "#autocollapse" );
  if ( !legacy ) return null;
  const brandLink = legacy.querySelector( ".navbar-brand" );
  const logo = brandLink?.querySelector( "#logo" );
  const name = brandLink?.textContent.trim() || document.title.split( "|" ).pop().trim() || "Documentation";
  const navbar = legacy.querySelector( "#navbar" );
  const search = legacy.querySelector( "#search" );

  // Wide screens: brings a hidden sidebar back. Narrow screens use the sidebar button instead.
  const menuToggle = element( "button", "gei-nav-toggle" );
  menuToggle.type = "button";
  menuToggle.hidden = true; // The sidebar shows its buttons on pages that have one.
  menuToggle.append( icon( "list" ) );
  const sidebarButton = element( "button", "gei-sidebar-button" );
  sidebarButton.type = "button";
  sidebarButton.hidden = true;
  sidebarButton.append( icon( "layout-sidebar" ) );

  const brand = element( "a", "gei-brand gei-nav-link" );
  brand.href = brandLink?.href || sitePage( "index.html" ).href;
  if ( logo )
  {
    logo.alt = "";
    brand.append( logo );
  }
  const text = element( "span", "gei-brand-text" );
  text.append( element( "span", "gei-brand-name", name ), element( "span", "gei-brand-tagline", "Documentation" ) );
  brand.append( text );

  // Search, text density, DocFX's theme menu (rendered into #navbar), then GitHub last.
  const openButton = iconButton( "search", "Search documentation", "gei-header-icon gei-search-open" );
  const github = element( "a", "btn border-0 gei-header-icon gei-nav-link" );
  github.href = REPOSITORY;
  github.title = "GitHub repository";
  github.setAttribute( "aria-label", "GitHub repository" );
  github.append( icon( "github" ) );
  const tools = element( "div", "gei-header-tools" );
  let input = null;
  if ( search )
  {
    input = decorateSearch( search );
    tools.append( search );
  }
  tools.append( openButton, densityMenu() );
  if ( navbar ) tools.append( navbar );
  tools.append( github );

  // Section tabs (wide) and the section dropdown (narrow).
  const tabs = element( "nav", "gei-sections" );
  tabs.setAttribute( "aria-label", "Documentation sections" );
  const sectionMenu = element( "div", "dropdown gei-section-menu" );
  const sectionTrigger = element( "button", "gei-section-trigger" );
  sectionTrigger.type = "button";
  sectionTrigger.dataset.bsToggle = "dropdown";
  sectionTrigger.setAttribute( "aria-expanded", "false" );
  const currentName = SECTIONS.find( item => item.id === section )?.name ?? "Documentation";
  sectionTrigger.setAttribute( "aria-label", `Section: ${ currentName }. Change section` );
  sectionTrigger.append( element( "span", "gei-section-current", currentName ), icon( "chevron-down", "gei-section-chevron" ) );
  const sectionList = element( "ul", "dropdown-menu gei-section-list" );
  for ( const { id, name: label, href } of SECTIONS )
  {
    const url = sitePage( href );
    const current = id === section ? ( location.pathname === url.pathname ? "page" : "true" ) : null;
    const tab = element( "a", `gei-section-link gei-nav-link gei-section-${ id }`, label );
    tab.href = url.href;
    const item = element( "a", "dropdown-item gei-nav-link", label );
    item.href = url.href;
    if ( current )
    {
      tab.setAttribute( "aria-current", current );
      item.setAttribute( "aria-current", current );
      item.classList.add( "active" );
    }
    tabs.append( tab );
    const row = element( "li" );
    row.append( item );
    sectionList.append( row );
  }
  sectionMenu.append( sectionTrigger, sectionList );

  const download = element( "a", "gei-download gei-nav-link" );
  download.href = `${ REPOSITORY }/releases`;
  download.append( element( "span", "", "Download" ), icon( "box-arrow-up-right" ) );

  const versionSlot = element( "div", "gei-version-slot" );
  const versionBar = element( "div", "gei-version-bar" );
  const compactVersionSlot = element( "div", "gei-header-row gei-version-slot" );
  versionBar.append( compactVersionSlot );

  header.className = "gei-header";
  legacy.replaceWith(
    row( "gei-header-top", menuToggle, brand, tools ),
    row( "gei-header-bottom", sidebarButton, versionSlot, tabs, sectionMenu, download ),
  );
  header.after( versionBar );

  const searchControls = input ? enableCompactSearch( header, search, input, openButton ) : null;
  return {
    header,
    toggles: [ menuToggle, sidebarButton ],
    versionSlots: { wide: versionSlot, compact: compactVersionSlot },
    search: input,
    openSearch: searchControls?.open,
  };
}

function row ( className, ...children )
{
  const outer = element( "div", className );
  const inner = element( "div", "gei-header-row" );
  inner.append( ...children );
  outer.append( inner );
  return outer;
}

function decorateSearch ( form )
{
  const input = form.querySelector( "#search-query" );
  form.classList.add( "gei-search" );
  if ( !input ) return null;
  // The theme's search page (scripts/search) takes the box over: renaming it before DocFX
  // looks it up keeps DocFX's own search, and its index download, from starting.
  input.id = "gei-search-query";
  input.classList.add( "gei-search-input" );
  input.disabled = false;
  input.setAttribute( "aria-controls", "search-results" );
  const mac = /Mac|iPhone|iPad/.test( navigator.userAgentData?.platform || navigator.platform || "" );
  input.placeholder = "Search documentation";
  input.setAttribute( "aria-keyshortcuts", mac ? "Meta+K /" : "Control+K /" );
  const hint = element( "kbd", "gei-search-key", mac ? "⌘ K" : "Ctrl K" );
  hint.setAttribute( "aria-hidden", "true" );
  form.append( hint );
  return input;
}

// On narrow screens the search box is hidden behind the search icon. Opening it lays the box over
// the top row; closing it (its close button, or Escape) clears the query, which ends DocFX's search.
function enableCompactSearch ( header, form, input, openButton )
{
  const close = iconButton( "x-lg", "Close search", "gei-search-close" );
  form.append( close );

  function open ()
  {
    header.dataset.search = "open";
    input.focus();
    input.select();
  }

  function dismiss ( restoreFocus )
  {
    if ( input.value )
    {
      input.value = "";
      input.dispatchEvent( new Event( "input" ) );
    }
    delete header.dataset.search;
    if ( restoreFocus ) openButton.focus();
  }

  openButton.addEventListener( "click", open );
  close.addEventListener( "click", () => dismiss( true ) );
  input.addEventListener( "keydown", event =>
  {
    if ( event.key === "Escape" && compact.matches ) dismiss( true );
  } );
  compact.addEventListener( "change", () => { delete header.dataset.search; } );
  return { open: () => ( compact.matches ? open() : ( input.focus(), input.select() ) ) };
}

// Ctrl+K (⌘K on macOS) or "/" outside a text field opens the search box. The box stays
// disabled until DocFX has loaded the search index; the shortcut does nothing until then.
export function bindSearchShortcut ( input, open )
{
  document.addEventListener( "keydown", event =>
  {
    const combo = event.key.toLowerCase() === "k" && ( event.ctrlKey || event.metaKey ) && !event.altKey && !event.shiftKey;
    const slash = event.key === "/" && !event.ctrlKey && !event.metaKey && !event.altKey && !isEditable( event.target );
    if ( ( !combo && !slash ) || input.disabled ) return;
    event.preventDefault();
    open();
  } );
}
