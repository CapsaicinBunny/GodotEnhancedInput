/** @format */

import { element, icon } from "../core/dom.js";
import { SECTIONS, sitePage } from "../core/site.js";
import { queryWords, searchProvider } from "./search-provider.js";

// The search page, modelled on Unity's documentation search: a Back link and a content type
// filter beside the results; a large search box; and for each result its title, its section,
// a Manual or API badge, a passage with the searched words marked, and where it sits in the
// navigation. It replaces DocFX's results in #search-results, which DocFX's stylesheet shows
// in place of the page while body has data-search.
//
// Typing in the header's search box searches as you type; the page's own box mirrors it.

const pageSize = 20;
const types = [
  { id: "all", name: "All" },
  { id: "manual", name: "Manual" },
  { id: "api", name: "API reference" },
];

export function enableSearchPage ( { header, input: headerInput } )
{
  const container = document.getElementById( "search-results" );
  if ( !container || !headerInput ) return;
  const siteName = document.querySelector( ".gei-brand-name" )?.textContent || "";
  const titleSuffix = siteName ? new RegExp( `\\s*\\|\\s*${ escapeRegExp( siteName ) }\\s*$` ) : null;

  let page = null;
  let query = "";
  let hits = [];
  let filter = "all";
  let shown = pageSize;
  let sequence = 0;
  let paths = null;

  headerInput.addEventListener( "focus", () => searchProvider(), { once: true } );
  headerInput.addEventListener( "input", () => update( headerInput.value ) );
  headerInput.addEventListener( "keydown", event =>
  {
    if ( event.key === "Enter" )
    {
      event.preventDefault();
      focusFirstResult();
    }
  } );

  async function update ( text )
  {
    query = text;
    if ( headerInput.value !== text ) headerInput.value = text;
    if ( page && page.input.value !== text ) page.input.value = text;
    if ( !queryWords( text ).length )
    {
      close();
      return;
    }
    open();
    if ( page.input.value !== text ) page.input.value = text;
    const ticket = ++sequence;
    page.status.textContent = "Searching…";
    const provider = searchProvider();
    const loading = setTimeout( () =>
    {
      if ( ticket === sequence ) page.status.textContent = "Loading the search index…";
    }, 300 );
    const [ found ] = await Promise.all( [ provider.search( text ), loadPaths() ] );
    clearTimeout( loading );
    if ( ticket !== sequence ) return; // A later query has started.
    hits = found.map( describe );
    shown = pageSize;
    render();
  }

  function open ()
  {
    page ??= build();
    document.body.setAttribute( "data-search", "true" );
    scrollTo( { top: 0 } );
  }

  function close ()
  {
    sequence++;
    document.body.removeAttribute( "data-search" );
  }

  function back ()
  {
    update( "" );
    delete header.dataset.search;
    headerInput.focus();
  }

  function build ()
  {
    container.replaceChildren();
    const layout = element( "div", "gei-search-page" );

    const filters = element( "aside", "gei-search-filters" );
    filters.setAttribute( "aria-label", "Search filters" );
    const backLink = element( "a", "gei-search-back gei-nav-link" );
    backLink.href = location.href.split( "#" )[ 0 ];
    backLink.append( icon( "arrow-left" ), element( "span", "", "Back" ) );
    backLink.addEventListener( "click", event =>
    {
      event.preventDefault();
      back();
    } );
    const fieldset = element( "fieldset", "gei-search-types" );
    fieldset.append( element( "legend", "", "Content type" ) );
    const counts = new Map();
    for ( const type of types )
    {
      const label = element( "label", "gei-search-type" );
      const radio = element( "input" );
      radio.type = "radio";
      radio.name = "gei-search-type";
      radio.value = type.id;
      radio.checked = type.id === filter;
      radio.addEventListener( "change", () =>
      {
        filter = type.id;
        shown = pageSize;
        render();
      } );
      const count = element( "span", "gei-search-type-count" );
      counts.set( type.id, count );
      label.append( radio, element( "span", "gei-search-type-name", type.name ), count );
      fieldset.append( label );
    }
    filters.append( backLink, element( "h2", "gei-search-filter-title", "Filter" ), fieldset );

    const main = element( "section", "gei-search-main" );
    main.setAttribute( "aria-label", "Search results" );
    const form = element( "form", "gei-search-hero" );
    form.setAttribute( "role", "search" );
    const box = element( "div", "gei-search-hero-box" );
    const input = element( "input", "form-control" );
    input.type = "search";
    input.placeholder = "Search documentation";
    input.autocomplete = "off";
    input.spellcheck = false;
    input.setAttribute( "aria-label", "Search documentation" );
    box.append( icon( "search" ), input );
    const submit = element( "button", "gei-search-submit", "Search" );
    submit.type = "submit";
    form.append( box, submit );
    form.addEventListener( "submit", event =>
    {
      event.preventDefault();
      focusFirstResult();
    } );
    input.addEventListener( "input", () => update( input.value ) );
    input.addEventListener( "keydown", event =>
    {
      if ( event.key === "Escape" ) back();
    } );

    const status = element( "p", "gei-search-status" );
    status.setAttribute( "role", "status" );
    const list = element( "ol", "gei-search-list" );
    const more = element( "button", "gei-search-more", "Show more results" );
    more.type = "button";
    more.addEventListener( "click", () =>
    {
      const next = list.children.length;
      shown += pageSize;
      render();
      list.children[ next ]?.querySelector( "a" )?.focus();
    } );
    main.append( form, status, list, more );
    layout.append( filters, main );
    container.append( layout );
    return { input, status, list, more, counts };
  }

  function render ()
  {
    const visible = filter === "all" ? hits : hits.filter( hit => hit.type === filter );
    for ( const type of types )
      page.counts.get( type.id ).textContent = String( type.id === "all" ? hits.length : hits.filter( hit => hit.type === type.id ).length );
    const words = queryWords( query ).map( word => word.toLowerCase() );
    page.status.replaceChildren();
    if ( !visible.length )
    {
      page.status.append( `No results for "`, element( "strong", "", query ), `".` );
      if ( filter !== "all" && hits.length ) page.status.append( " Try All content types." );
    }
    else page.status.append( `${ visible.length.toLocaleString() } result${ visible.length === 1 ? "" : "s" } for "`, element( "strong", "", query ), `"` );
    page.list.replaceChildren( ...visible.slice( 0, shown ).map( hit => result( hit, words ) ) );
    page.more.hidden = visible.length <= shown;
  }

  function result ( hit, words )
  {
    const item = element( "li", "gei-result" );
    const heading = element( "div", "gei-result-heading" );
    const link = element( "a", "gei-result-title gei-nav-link" );
    link.href = hit.url.href;
    link.append( highlight( hit.title, words ) );
    heading.append( link );
    const parent = hit.path.at( -1 );
    if ( parent && parent !== hit.title ) heading.append( element( "span", "gei-result-parent", `• ${ parent }` ) );
    const badge = element( "span", `gei-result-badge gei-result-${ hit.type }`, hit.type === "api" ? "API" : "Manual" );
    heading.append( badge );

    const passage = element( "p", "gei-result-passage" );
    passage.append( highlight( excerpt( hit.summary, words ), words ) );

    const where = element( "ol", "gei-result-path" );
    where.setAttribute( "aria-label", "Location" );
    for ( const name of hit.path ) where.append( element( "li", "", name ) );

    item.append( heading, passage, where );
    return item;
  }

  function describe ( hit )
  {
    const url = sitePage( hit.href );
    const type = hit.href.startsWith( "api/" ) || hit.href === "api-guide.html" ? "api" : "manual";
    const title = ( titleSuffix ? hit.title.replace( titleSuffix, "" ) : hit.title ).trim() || hit.href;
    const path = paths?.get( url.pathname ) ?? [ SECTIONS.find( section => section.id === type ).name ];
    return { url, type, title, path, summary: hit.summary || "" };
  }

  // Where each page sits in the navigation, from the manual's and the API reference's tocs.
  async function loadPaths ()
  {
    if ( paths ) return paths;
    const found = new Map();
    await Promise.all( SECTIONS.filter( section => section.toc ).map( async section =>
    {
      try
      {
        const tocUrl = sitePage( section.toc );
        const { items } = await fetch( tocUrl ).then( response => response.json() );
        const entries = section.tocEntry ? items.find( item => item.name === section.tocEntry )?.items : items;
        const walk = ( list, trail ) =>
        {
          for ( const item of list || [] )
          {
            if ( item.href )
            {
              const key = new URL( item.href, tocUrl ).pathname;
              if ( !found.has( key ) ) found.set( key, trail );
            }
            walk( item.items, [ ...trail, item.name ] );
          }
        };
        walk( entries, [ section.name ] );
      }
      catch { /* Results then show their section only. */ }
    } ) );
    paths = found;
    return paths;
  }

  function focusFirstResult ()
  {
    page?.list.querySelector( "a" )?.focus();
  }

  function escapeRegExp ( text )
  {
    return text.replace( /[.*+?^${}()|[\]\\]/g, "\\$&" );
  }

  // A passage around the first searched word, cut at word boundaries.
  function excerpt ( text, words )
  {
    const clean = text.replace( /\s+/g, " " ).trim();
    const lower = clean.toLowerCase();
    let at = -1;
    for ( const word of words )
    {
      const index = lower.indexOf( word );
      if ( index >= 0 && ( at < 0 || index < at ) ) at = index;
    }
    let start = Math.max( 0, at - 90 );
    if ( start > 0 ) start = clean.indexOf( " ", start ) + 1 || start;
    let end = Math.min( clean.length, start + 260 );
    if ( end < clean.length ) end = clean.lastIndexOf( " ", end ) > start ? clean.lastIndexOf( " ", end ) : end;
    return `${ start > 0 ? "… " : "" }${ clean.slice( start, end ) }${ end < clean.length ? " …" : "" }`;
  }

  // The text with every searched word marked.
  function highlight ( text, words )
  {
    const fragment = document.createDocumentFragment();
    const terms = words.filter( Boolean ).sort( ( a, b ) => b.length - a.length ).map( escapeRegExp );
    if ( !terms.length )
    {
      fragment.append( text );
      return fragment;
    }
    let end = 0;
    for ( const match of text.matchAll( new RegExp( terms.join( "|" ), "gi" ) ) )
    {
      fragment.append( text.slice( end, match.index ), element( "mark", "", match[ 0 ] ) );
      end = match.index + match[ 0 ].length;
    }
    fragment.append( text.slice( end ) );
    return fragment;
  }
}
