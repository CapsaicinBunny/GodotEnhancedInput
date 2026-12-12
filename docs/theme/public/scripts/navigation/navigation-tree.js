/** @format */

import { element, icon } from "../core/dom.js";
import { readPreference, writePreference } from "../core/preferences.js";

const kinds = new Map( [ [ "Class", "C" ], [ "Struct", "S" ], [ "Interface", "I" ], [ "Enum", "E" ], [ "Delegate", "D" ] ] );

// Builds a section's navigation tree from DocFX toc entries.
//
// A group is a <details>: its chevron and row toggle it, and its name links to the group's own
// page when it has one. Groups open when they contain the current page, or when the reader opened
// them earlier: the groups a reader opens and closes are remembered across pages under storageKey.
// Filtering opens every group with a match; clearing the filter returns to the remembered state.
export function buildNavigationTree ( { entries, tocUrl, storageKey, showKinds } )
{
  const page = location.pathname;
  const remembered = new Set( readPreference( storageKey, [] ) );
  const groups = [];
  const list = element( "ul", "gei-tree" );
  const roots = entries.map( item => build( item, list, "" ) );

  function build ( item, parent, parentPath )
  {
    const path = parentPath ? `${ parentPath }/${ item.name }` : item.name;
    const target = item.href ? new URL( item.href, tocUrl ) : null;
    // A child that only links back to its group's own page repeats the group's link: leave it out.
    const children = ( item.items || [] ).filter( child =>
      child.items?.length || !target || !child.href || new URL( child.href, tocUrl ).href !== target.href );
    const row = element( "li" );
    parent.append( row );

    if ( !children.length )
    {
      const leaf = target ? link( item.name, target, "gei-tree-item gei-tree-leaf" ) : label( item.name, "gei-tree-item gei-tree-leaf" );
      if ( showKinds && kinds.has( item.type ) )
      {
        const badge = element( "span", "gei-tree-kind", kinds.get( item.type ) );
        badge.title = item.type;
        badge.setAttribute( "aria-hidden", "true" );
        leaf.append( badge );
      }
      row.append( leaf );
      return { row, title: normalize( item.name ), active: isCurrent( target ), children: [] };
    }

    const details = element( "details", "gei-tree-group" );
    const summary = element( "summary", "gei-tree-item gei-tree-summary" );
    summary.append( icon( "chevron-right", "gei-tree-chevron" ), target ? link( item.name, target, "gei-tree-label" ) : label( item.name, "gei-tree-label" ) );
    const sublist = element( "ul" );
    details.append( summary, sublist );
    row.append( details );

    const nested = children.map( child => build( child, sublist, path ) );
    const active = isCurrent( target ) || nested.some( node => node.active );
    details.open = active || remembered.has( path );

    // Remember only the reader's own toggles, not those of filtering or page loads. A click on the
    // group's link navigates instead of toggling.
    summary.addEventListener( "click", event =>
    {
      if ( !event.target.closest( "a" ) ) details.dataset.readerToggle = "true";
    } );
    details.addEventListener( "toggle", () =>
    {
      if ( !details.dataset.readerToggle ) return;
      delete details.dataset.readerToggle;
      remember( path, details.open );
      save();
    } );

    const node = { row, title: normalize( item.name ), active, details, path, children: nested };
    groups.push( node );
    return node;
  }

  function filterNode ( node, query, parentMatches )
  {
    const ownMatch = parentMatches || node.title.includes( query );
    const childMatches = node.children.map( child => filterNode( child, query, ownMatch ) );
    const visible = ownMatch || childMatches.some( Boolean );
    node.row.hidden = !visible;
    if ( node.details ) node.details.open = query ? visible : node.active || remembered.has( node.path );
    return visible;
  }

  function remember ( path, open )
  {
    if ( open ) remembered.add( path );
    else remembered.delete( path );
  }

  function save ()
  {
    writePreference( storageKey, remembered.size ? [ ...remembered ] : undefined );
  }

  function link ( name, url, className )
  {
    const anchor = element( "a", `${ className } gei-nav-link` );
    anchor.href = url.href;
    anchor.append( element( "span", "gei-tree-text", name ) );
    if ( isCurrent( url ) ) anchor.setAttribute( "aria-current", "page" );
    return anchor;
  }

  function label ( name, className )
  {
    const span = element( "span", className );
    span.append( element( "span", "gei-tree-text", name ) );
    return span;
  }

  function isCurrent ( url )
  {
    return url && url.pathname === page && ( !url.hash || url.hash === location.hash );
  }

  return {
    element: list,
    activeLink: () => list.querySelector( 'a[aria-current="page"]' ),

    // Shows the titles containing the query and every page under a matching title; returns whether any matched.
    filter ( query )
    {
      const normalized = normalize( query );
      return roots.map( node => filterNode( node, normalized, false ) ).some( Boolean );
    },

    firstVisibleLink: () => [ ...list.querySelectorAll( "a" ) ].find( anchor => !anchor.closest( "li[hidden]" ) ),

    setAll ( open )
    {
      for ( const group of groups )
      {
        if ( group.row.hidden ) continue;
        group.details.open = open;
        remember( group.path, open );
      }
      save();
    },
  };
}

function normalize ( value )
{
  return value.toLowerCase().replace( /\s+/g, "" );
}
