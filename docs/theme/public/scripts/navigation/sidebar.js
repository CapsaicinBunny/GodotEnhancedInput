/** @format */

import { element, icon, iconButton, textButton } from "../core/dom.js";
import { desktop } from "../core/layout.js";
import { readPreference, writePreference } from "../core/preferences.js";
import { SECTIONS, sitePage } from "../core/site.js";
import { buildNavigationTree } from "./navigation-tree.js";

// The section sidebar. On wide screens it sits beside the article: drag its edge to resize it
// and use the header's menu button to hide it; both are remembered. On narrow screens it is a
// drawer over the article, opened by the same button and closed by Escape or the backdrop.
//
// The sidebar is added at once, so the layout does not shift, and filled when the toc loads.
export async function createSidebar ( sectionId, toggle )
{
  const section = SECTIONS.find( item => item.id === sectionId && item.toc );
  const main = document.querySelector( "body > main" );
  if ( !section || !main?.querySelector( "article" ) ) return;
  main.classList.add( "gei-doc-layout" );

  const aside = element( "aside", "gei-sidebar" );
  aside.id = "gei-sidebar";
  aside.setAttribute( "aria-label", `${ section.name } navigation` );

  const head = element( "div", "gei-sidebar-head" );
  const title = element( "a", "gei-sidebar-title gei-nav-link", section.name );
  title.href = sitePage( section.href ).href;
  if ( location.pathname === new URL( title.href ).pathname ) title.setAttribute( "aria-current", "page" );
  const hide = iconButton( "chevron-double-left", "Hide navigation", "gei-sidebar-hide" );
  hide.append( icon( "x-lg" ) );
  head.append( title, hide );

  const filterBox = element( "div", "gei-sidebar-filter" );
  const filter = element( "input", "form-control" );
  filter.type = "search";
  filter.placeholder = "Filter by title";
  filter.autocomplete = "off";
  filter.spellcheck = false;
  filter.disabled = true;
  filter.setAttribute( "aria-label", `Filter ${ section.name } by title` );
  const clear = iconButton( "x", "Clear filter", "gei-sidebar-clear" );
  clear.hidden = true;
  filterBox.append( icon( "funnel" ), filter, clear );

  const actions = element( "div", "gei-sidebar-actions" );
  const expandAll = textButton( "Expand all" );
  const collapseAll = textButton( "Collapse all" );
  actions.append( expandAll, collapseAll );

  const scroller = element( "div", "gei-sidebar-scroll" );
  const status = element( "p", "gei-sidebar-status", "Loading navigation…" );
  status.setAttribute( "role", "status" );
  scroller.append( status );

  const handle = element( "div", "gei-sidebar-resize" );
  aside.append( head, filterBox, actions, scroller, handle );
  main.prepend( aside );

  const backdrop = element( "div", "gei-sidebar-backdrop" );
  document.body.append( backdrop );

  enableResizing( main, aside, handle );
  let reveal = () => {};
  const visibility = controlVisibility( { main, aside, toggle, hide, backdrop, filter, onShow: () => reveal() } );

  const tocUrl = sitePage( section.toc );
  let tree;
  try
  {
    const response = await fetch( tocUrl );
    if ( !response.ok ) throw new Error( `${ tocUrl } returned ${ response.status }` );
    const { items } = await response.json();
    const entries = section.tocEntry ? items.find( item => item.name === section.tocEntry )?.items : items;
    if ( !entries?.length ) throw new Error( `${ tocUrl } has no ${ section.name } entries` );
    tree = buildNavigationTree( { entries, tocUrl, storageKey: `nav-open:${ section.id }`, showKinds: section.id === "api" } );
  }
  catch ( error )
  {
    status.textContent = "The navigation could not be loaded.";
    throw error;
  }

  const empty = element( "p", "gei-sidebar-status", "No matching titles" );
  empty.setAttribute( "role", "status" );
  empty.hidden = true;
  status.replaceWith( tree.element, empty );
  filter.disabled = false;

  reveal = () => revealActive( scroller, tree.activeLink() );
  if ( visibility.visible() ) reveal();

  const applyFilter = () =>
  {
    empty.hidden = tree.filter( filter.value );
    clear.hidden = !filter.value;
  };
  const clearFilter = () =>
  {
    filter.value = "";
    applyFilter();
    reveal();
  };
  filter.addEventListener( "input", applyFilter );
  filter.addEventListener( "keydown", event =>
  {
    if ( event.key === "Escape" && filter.value )
    {
      // Clear the filter first; a second Escape closes the drawer.
      event.stopPropagation();
      clearFilter();
    }
    else if ( event.key === "Enter" )
    {
      const first = tree.firstVisibleLink();
      if ( !first ) return;
      event.preventDefault();
      first.click();
    }
  } );
  clear.addEventListener( "click", () =>
  {
    clearFilter();
    filter.focus();
  } );
  expandAll.addEventListener( "click", () => tree.setAll( true ) );
  collapseAll.addEventListener( "click", () => tree.setAll( false ) );
}

function controlVisibility ( { main, aside, toggle, hide, backdrop, filter, onShow } )
{
  const root = document.documentElement;
  let collapsed = readPreference( "sidebar-collapsed", false );
  main.classList.toggle( "gei-sidebar-collapsed", collapsed );

  const drawerOpen = () => root.dataset.geiDrawer === "open";
  const visible = () => ( desktop.matches ? !collapsed : drawerOpen() );

  function sync ()
  {
    if ( !toggle ) return;
    const open = visible();
    const label = open ? "Hide navigation" : "Show navigation";
    toggle.setAttribute( "aria-expanded", String( open ) );
    toggle.setAttribute( "aria-label", label );
    toggle.title = label;
  }

  function setCollapsed ( value )
  {
    const hadFocus = aside.contains( document.activeElement );
    collapsed = value;
    main.classList.toggle( "gei-sidebar-collapsed", value );
    writePreference( "sidebar-collapsed", value || undefined );
    sync();
    if ( value && hadFocus ) toggle?.focus();
    if ( !value ) onShow();
  }

  function setDrawer ( open, restoreFocus )
  {
    if ( open )
    {
      root.dataset.geiDrawer = "open";
      onShow();
      filter.focus( { preventScroll: true } );
    }
    else
    {
      delete root.dataset.geiDrawer;
      if ( restoreFocus ) toggle?.focus();
    }
    sync();
  }

  if ( toggle )
  {
    toggle.hidden = false;
    toggle.setAttribute( "aria-controls", aside.id );
    toggle.addEventListener( "click", () => ( desktop.matches ? setCollapsed( !collapsed ) : setDrawer( !drawerOpen() ) ) );
  }
  hide.addEventListener( "click", () => ( desktop.matches ? setCollapsed( true ) : setDrawer( false, true ) ) );
  backdrop.addEventListener( "click", () => setDrawer( false, true ) );
  document.addEventListener( "keydown", event =>
  {
    if ( event.key === "Escape" && drawerOpen() ) setDrawer( false, true );
  } );
  desktop.addEventListener( "change", () =>
  {
    setDrawer( false );
    if ( visible() ) onShow();
  } );
  sync();
  return { visible };
}

// Drag the sidebar's edge, or focus it and use the arrow keys (Shift for larger steps), Home and End.
// Double-click or Enter restores the default width.
function enableResizing ( main, aside, handle )
{
  const tokens = getComputedStyle( document.documentElement );
  const min = parseFloat( tokens.getPropertyValue( "--docs-sidebar-min-width" ) ) || 220;
  const max = parseFloat( tokens.getPropertyValue( "--docs-sidebar-max-width" ) ) || 380;
  const fallback = parseFloat( tokens.getPropertyValue( "--docs-sidebar-width" ) ) || 280;

  handle.tabIndex = 0;
  handle.setAttribute( "role", "separator" );
  handle.setAttribute( "aria-orientation", "vertical" );
  handle.setAttribute( "aria-label", "Resize navigation" );
  handle.setAttribute( "aria-controls", aside.id );
  handle.setAttribute( "aria-valuemin", String( min ) );
  handle.setAttribute( "aria-valuemax", String( max ) );
  handle.title = "Drag to resize. Double-click to reset.";

  let width = apply( readPreference( "sidebar-width", fallback ) );

  function apply ( value )
  {
    const next = Math.round( Math.min( max, Math.max( min, Number( value ) || fallback ) ) );
    if ( next === fallback ) main.style.removeProperty( "--docs-sidebar-width" );
    else main.style.setProperty( "--docs-sidebar-width", `${ next }px` );
    handle.setAttribute( "aria-valuenow", String( next ) );
    return next;
  }

  function save ()
  {
    writePreference( "sidebar-width", width === fallback ? undefined : width );
  }

  handle.addEventListener( "pointerdown", event =>
  {
    if ( event.button !== 0 ) return;
    event.preventDefault();
    handle.setPointerCapture( event.pointerId );
    const left = aside.getBoundingClientRect().left;
    main.classList.add( "gei-sidebar-resizing" );
    const move = moved => { width = apply( moved.clientX - left ); };
    const end = () =>
    {
      handle.removeEventListener( "pointermove", move );
      handle.removeEventListener( "pointerup", end );
      handle.removeEventListener( "pointercancel", end );
      main.classList.remove( "gei-sidebar-resizing" );
      save();
    };
    handle.addEventListener( "pointermove", move );
    handle.addEventListener( "pointerup", end );
    handle.addEventListener( "pointercancel", end );
  } );
  handle.addEventListener( "dblclick", () =>
  {
    width = apply( fallback );
    save();
  } );
  handle.addEventListener( "keydown", event =>
  {
    const step = event.shiftKey ? 48 : 16;
    const next = { ArrowLeft: width - step, ArrowRight: width + step, Home: min, End: max, Enter: fallback }[ event.key ];
    if ( next === undefined ) return;
    event.preventDefault();
    width = apply( next );
    save();
  } );
}

// Scrolls the sidebar, not the page, so the current page's entry is in view.
function revealActive ( scroller, link )
{
  if ( !link ) return;
  const view = scroller.getBoundingClientRect();
  const item = link.getBoundingClientRect();
  if ( !view.height || ( item.top >= view.top && item.bottom <= view.bottom ) ) return;
  scroller.scrollTop += item.top - view.top - scroller.clientHeight / 3;
}
