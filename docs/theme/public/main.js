/** @format */

import baseGdscript from "./vendor/gdscript.js";

// Preserve the existing GDScript grammar extension.
function gdscript ( hljs )
{
  const language = baseGdscript( hljs );
  const controlFlow = [ "break", "continue", "elif", "else", "for", "if", "match", "pass", "return", "when", "while" ];
  const { keyword, literal, built_in: builtIn, types } = language.keywords;
  const reserved = [ ...keyword, ...literal, ...builtIn, ...types ].join( "|" );
  const call = new RegExp( "\\b(?!(?:" + reserved + ")\\b)[A-Za-z_]\\w*(?=[ \\t]*\\()" );
  return {
    ...language,
    keywords: {
      keyword: keyword.filter( ( word ) => !controlFlow.includes( word ) ),
      "control-flow": controlFlow,
      literal,
      built_in: builtIn,
      type: types,
    },
    contains: [
      {
        begin: [ /\bfunc/, /[ \t]+/, /[A-Za-z_]\w*(?=[ \t]*\()/ ],
        beginScope: { 1: "keyword", 3: "function-declaration" },
      },
      { scope: "meta", match: /@[A-Za-z_]\w*/ },
      { scope: "node-reference", match: /[$%](?:"[^"\r\n]*"|'[^'\r\n]*'|[A-Za-z_][\w/]*)/ },
      { scope: "string", begin: /"""/, end: /"""/, contains: [ hljs.BACKSLASH_ESCAPE ] },
      { scope: "string", begin: /'''/, end: /'''/, contains: [ hljs.BACKSLASH_ESCAPE ] },
      hljs.APOS_STRING_MODE,
      ...language.contains,
      { scope: "function-call", match: call },
      { scope: "type", match: /\b[A-Z](?=[A-Za-z0-9]*[a-z])[A-Za-z0-9]*\b/ },
      { scope: "operator", match: /[-+*/%=!<>|&^~.:]/ },
    ],
  };
}

const flow = new Set(
  "if else switch case default for foreach while do break continue return throw try catch finally goto yield when".split(
    " ",
  ),
);
function enhanceCSharp ( { el, result } )
{
  if (
    !el ||
    ( ![ "cs", "csharp", "c#" ].includes( result?.language?.toLowerCase() ) &&
      !el.matches( ".lang-cs,.lang-csharp,.language-cs,.language-csharp" ) )
  )
    return;
  for ( const span of el.querySelectorAll( ".hljs-keyword" ) )
  {
    if ( !span.closest( ".hljs-meta" ) && flow.has( span.textContent ) ) span.classList.add( "hljs-control-flow" );
  }
  // Supplement only unclassified, top-level text. Never rewrite strings/comments.
  // These are lexical hints, not semantic C# analysis.
  const pattern = /\b([A-Za-z_]\w*)(?=[ \t]*\()|(?:\+=|-=|\*=|\/=|=>|==|!=|&&|\|\||[+*/%=!<>-])/g;
  for ( const node of [ ...el.childNodes ] )
  {
    if ( node.nodeType !== Node.TEXT_NODE ) continue;
    const source = node.data;
    const fragment = document.createDocumentFragment();
    let end = 0;
    for ( const match of source.matchAll( pattern ) )
    {
      fragment.append( source.slice( end, match.index ) );
      const span = document.createElement( "span" );
      span.className = match[ 1 ] ? "hljs-function-call" : "hljs-operator";
      span.textContent = match[ 0 ];
      fragment.append( span );
      end = match.index + match[ 0 ].length;
    }
    if ( end )
    {
      fragment.append( source.slice( end ) );
      node.replaceWith( fragment );
    }
  }
}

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
function element ( tag, className, value )
{
  const node = document.createElement( tag );
  if ( className ) node.className = className;
  if ( value !== undefined ) node.textContent = value;
  return node;
}
function foldReferenceDetails ()
{
  const article = document.querySelector( "article[data-uid]" );
  if ( !article ) return;
  for ( const list of article.querySelectorAll( ":scope > dl.inheritedMembers" ) )
  {
    const details = element( "details", "gei-inherited-members" );
    details.append( element( "summary", "", "Inherited members" ) );
    list.querySelector( ":scope > dt" )?.remove();
    list.replaceWith( details );
    details.append( list );
  }
  for ( const signature of article.querySelectorAll( ":scope > .codewrapper" ) )
  {
    const details = element( "details", "gei-api-signature" );
    details.append( element( "summary", "", "C# declaration" ) );
    signature.replaceWith( details );
    details.append( signature );
  }
}

async function versionNavigation ()
{
  const root = document.querySelector( 'meta[name="docfx:rel"]' )?.content || "./";
  const site = new URL( root, location.href );
  const brand = document.querySelector( ".navbar-brand" );
  if ( !brand ) return;
  const response = await fetch( new URL( "versions.json", site ) );
  if ( !response.ok ) return;
  const { current, versions } = await response.json();
  const active = versions.find( version => version.id === current );
  if ( !active ) return;
  const picker = element( "details", "gei-doc-version" );
  const summary = element( "summary", "gei-version-trigger" );
  summary.append( element( "span", "gei-version-prefix", "Version" ), element( "strong", "", active.label ) );
  appendStatus( summary, active );
  const panel = element( "div", "gei-version-panel" );
  const archive = document.querySelector( "#version-archive + p" );
  const list = element( "ul", "gei-version-list" );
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
  const allVersions = element( "a", "gei-version-all", "Version archive" );
  allVersions.href = new URL( "versions.html", site ).href;
  panel.append( list, allVersions );
  picker.append( summary, panel );
  brand.after( picker );
  archive?.after( archiveList );
  document.addEventListener( "click", event =>
  {
    if ( !picker.contains( event.target ) ) picker.open = false;
  } );
  picker.addEventListener( "keydown", event =>
  {
    if ( event.key !== "Escape" || !picker.open ) return;
    picker.open = false;
    summary.focus();
  } );

  function appendStatus ( container, version )
  {
    if ( version.status ) container.append( element( "span", "gei-version-status", version.status ) );
  }

  function editionLink ( version )
  {
    const link = element( "a", "gei-version-choice", version.label );
    link.href = new URL( version.href, site ).href;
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
}

async function documentationNavigation ()
{
  const root = document.querySelector( 'meta[name="docfx:rel"]' )?.content || "./";
  const site = new URL( root, location.href );
  const apiOverview = new URL( "api-guide.html", site );
  const home = new URL( "index.html", site );
  const page = location.pathname;
  if ( [ site.pathname, home.pathname, new URL( "versions.html", site ).pathname ].includes( page ) ) return;
  const inApi = page === apiOverview.pathname || page.startsWith( new URL( "api/", site ).pathname );
  const overview = inApi ? apiOverview : new URL( "manual.html", site );
  const toc = new URL( inApi ? "api/toc.json" : "toc.json", site );
  const main = document.querySelector( "main" );
  if ( !main?.querySelector( "article" ) ) return;
  const response = await fetch( toc );
  if ( !response.ok ) return;
  const { items } = await response.json();
  const entries = inApi ? items : items.find( item => item.name === "Manual" )?.items;
  if ( !entries?.length ) return;

  const title = inApi ? "API reference" : "Manual";
  const nav = element( "nav", "gei-doc-nav" );
  nav.setAttribute( "aria-label", title + " sections" );
  const side = element( "details", "gei-doc-sidebar" );
  const desktop = matchMedia( "(min-width: 992px)" );
  side.open = desktop.matches;
  desktop.addEventListener( "change", event => { side.open = event.matches; } );
  side.append( element( "summary", "", title + " navigation" ), nav );
  nav.append( link( "Documentation home", home, "gei-doc-home" ) );
  const filter = element( "input", "form-control gei-doc-filter" );
  filter.type = "search";
  filter.placeholder = "Filter by title";
  filter.setAttribute( "aria-label", "Filter " + title + " by title" );
  nav.append( filter, link( title, overview, "gei-doc-nav-title" ) );
  const list = element( "ul", "gei-doc-tree" );
  const roots = entries.map( item => buildItem( item, list ) );
  const empty = element( "p", "gei-doc-no-matches", "No matching titles" );
  empty.setAttribute( "role", "status" );
  empty.hidden = true;
  nav.append( list, empty );
  main.classList.add( "gei-doc-layout" );
  main.prepend( side );

  filter.addEventListener( "input", () =>
  {
    const query = normalize( filter.value );
    const matches = roots.map( node => filterItem( node, query, false ) );
    empty.hidden = matches.some( Boolean );
  } );

  function buildItem ( item, parent )
  {
    const row = element( "li" );
    const target = item.href ? new URL( item.href, toc ) : null;
    const children = item.items || [];
    parent.append( row );
    if ( !children.length )
    {
      row.append( target ? link( item.name, target ) : element( "span", "", item.name ) );
      return { row, title: normalize( item.name ), active: isCurrent( target ), children: [] };
    }
    const details = element( "details", "gei-doc-section" );
    const heading = element( "summary", "", item.name );
    const sublist = element( "ul" );
    details.append( heading, sublist );
    if ( target )
    {
      const intro = element( "li" );
      intro.append( link( "Section overview", target ) );
      sublist.append( intro );
    }
    const nested = children.map( child => buildItem( child, sublist ) );
    const active = isCurrent( target ) || nested.some( node => node.active );
    details.open = active;
    row.append( details );
    return { row, title: normalize( item.name ), active, details, children: nested };
  }

  function filterItem ( node, query, parentMatches )
  {
    const ownMatch = parentMatches || node.title.includes( query );
    const childMatches = node.children.map( child => filterItem( child, query, ownMatch ) );
    const visible = ownMatch || childMatches.some( Boolean );
    node.row.hidden = !visible;
    if ( node.details ) node.details.open = query ? visible : node.active;
    return visible;
  }

  function normalize ( value )
  {
    return value.toLowerCase().replace( /\s+/g, "" );
  }

  function isCurrent ( url )
  {
    return url && url.pathname === page && ( !url.hash || url.hash === location.hash );
  }

  function link ( name, url, style )
  {
    const anchor = element( "a", style, name );
    anchor.href = url.href;
    if ( isCurrent( url ) ) anchor.setAttribute( "aria-current", "page" );
    return anchor;
  }
}

function memberIndex ()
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
    // A compact return link on each member, outside the signature itself.
    const back = element( "a", "gei-back-index", "↑ Index" ); back.href = "#gei-member-index";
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

function button ( label, action )
{
  const btn = element( "button", "gei-code-button", label );
  btn.type = "button"; btn.addEventListener( "click", action ); return btn;
}
function copyControl ( getCode )
{
  let timer;
  const status = element( "span", "gei-code-status" ); status.setAttribute( "role", "status" );
  const copy = button( "Copy", async () =>
  {
    const code = getCode(); if ( !code ) return;
    try { await navigator.clipboard.writeText( code.textContent ); copy.textContent = "Copied"; status.textContent = "Code copied."; }
    catch { status.textContent = "Copy failed. Select the code manually."; }
    clearTimeout( timer ); timer = setTimeout( () => { copy.textContent = "Copy"; status.textContent = ""; }, 2200 );
  } );
  copy.setAttribute( "aria-label", "Copy code" );
  return [ status, copy ];
}
function eligible ( pre )
{
  return pre.querySelector( ":scope > code" ) && !pre.dataset.geiTools && !pre.querySelector( "button" ) && !pre.parentElement.querySelector( ":scope > .copy-button, :scope > .code-copy-button" );
}
// Upgrade the fallback toolbar once DocFX has initialized its screen tablist.
function unifyTabToolbar ( group )
{
  if ( group.dataset.geiTabs ) return true;
  const nav = group.querySelector( ":scope > ul[role='tablist'].d-print-none" );
  if ( !nav ) return false;
  const tabs = [ ...nav.querySelectorAll( "a[role='tab'][aria-controls]" ) ];
  if ( !tabs.length ) return false;
  const panels = tabs.map( tab => document.getElementById( tab.getAttribute( "aria-controls" ) ) );
  if ( !panels.every( panel => panel?.parentElement === group && panel.matches( "section[role='tabpanel']" ) ) ) return false;
  const blocks = panels.map( panel =>
  {
    const pres = panel.querySelectorAll( ":scope > pre" );
    return pres.length === 1 && pres[ 0 ].querySelector( ":scope > code" ) ? pres[ 0 ] : null;
  } );
  if ( blocks.some( pre => !pre ) ) return false;
  const current = () =>
  {
    const selected = nav.querySelector( "a[role='tab'][aria-selected='true']" );
    const panel = selected && document.getElementById( selected.getAttribute( "aria-controls" ) );
    return panel?.parentElement === group && !panel.hidden
      ? panel.querySelector( ":scope > pre > code" ) : null;
  };
  // Keep the controls outside the native ARIA tablist and its keyboard handler.
  const tools = element( "div", "gei-tab-tools d-print-none" );
  tools.append( ...copyControl( current ) );
  for ( const pre of blocks )
  {
    const oldBar = pre.previousElementSibling;
    if ( oldBar?.classList.contains( "gei-code-tools" ) ) oldBar.remove();
    pre.hidden = false;
    pre.dataset.geiTools = "tab";
  }
  group.dataset.geiTabs = "true";
  nav.after( tools );
  return true;
}

function codeTools ()
{
  for ( const pre of document.querySelectorAll( "article pre" ) )
  {
    if ( pre.closest( ".gei-api-signature" ) || !eligible( pre ) ) continue;
    const code = pre.querySelector( ":scope > code" );
    const lines = code.textContent.trimEnd().split( "\n" ).length;
    pre.dataset.geiTools = "true";
    if ( lines === 1 && !pre.closest( ".tabGroup" ) )
    {
      const wrap = element( "div", "gei-signature" );
      const actions = element( "div", "gei-signature-tools" );
      actions.append( ...copyControl( () => code ) );
      pre.before( wrap ); wrap.append( pre, actions );
      continue;
    }
    const bar = element( "div", "gei-code-tools" );
    const lang = [ ...code.classList ].find( c => /^(lang|language)-/.test( c ) )?.replace( /^(lang|language)-/, "" );
    bar.append( element( "span", "gei-code-language", ( { cs: "C#", csharp: "C#", gdscript: "GDScript", sh: "Shell", bash: "Bash", powershell: "PowerShell" } )[ lang ] || lang || "Code" ) );
    bar.append( ...copyControl( () => code ) );
    if ( lines > 30 )
    {
      const collapse = button( "Collapse", () => { pre.hidden = !pre.hidden; collapse.textContent = pre.hidden ? "Expand" : "Collapse"; collapse.setAttribute( "aria-expanded", String( !pre.hidden ) ); } );
      collapse.setAttribute( "aria-expanded", "true" ); bar.append( collapse );
    }
    pre.before( bar );
  }
  // DocFX may assign the navigation classes after our start hook runs.
  for ( const group of document.querySelectorAll( "article .tabGroup" ) )
  {
    if ( unifyTabToolbar( group ) ) continue;
    const observer = new MutationObserver( () =>
    {
      if ( unifyTabToolbar( group ) ) observer.disconnect();
    } );
    observer.observe( group, {
      childList: true, subtree: true, attributes: true,
      attributeFilter: [ "class", "role", "aria-controls", "aria-selected" ]
    } );
    // Keep fallback controls for unsupported tab layouts.
    setTimeout( () => { observer.disconnect(); unifyTabToolbar( group ); }, 5000 );
  }
}

// Preserve the original linked parameter types and descriptions by moving nodes.
function parameterTables ()
{
  for ( const dl of document.querySelectorAll( "article[data-uid] dl.parameters" ) )
  {
    const children = [ ...dl.children ];
    if ( !children.length || !children.every( n => n.matches( "dt,dd" ) ) || !children[ 0 ].matches( "dt" ) ) continue;
    const entries = [];
    for ( const node of children )
    {
      if ( node.matches( "dt" ) ) entries.push( { term: node, descriptions: [] } );
      else entries.at( -1 ).descriptions.push( node );
    }
    if ( !entries.every( e => e.term.querySelector( "code" ) ) ) continue;
    const table = element( "table", "gei-parameter-table" );
    const header = table.createTHead().insertRow();
    for ( const label of [ "Parameter", "Type", "Description" ] ) { const th = element( "th", "", label ); th.scope = "col"; header.append( th ); }
    const body = table.createTBody();
    for ( const entry of entries )
    {
      const row = body.insertRow(); const name = entry.term.querySelector( "code" );
      const nameCell = row.insertCell(); nameCell.append( name );
      const typeCell = row.insertCell(); typeCell.append( ...entry.term.childNodes );
      const desc = row.insertCell(); for ( const dd of entry.descriptions ) desc.append( ...dd.childNodes );
      if ( !desc.textContent.trim() && !desc.children.length ) desc.textContent = "—";
    }
    if ( dl.id ) table.id = dl.id;
    dl.replaceWith( table );
  }
}

export default {
  configureHljs ( hljs )
  {
    hljs.registerLanguage( "gdscript", gdscript );
    hljs.addPlugin( { "after:highlightElement": enhanceCSharp } );
  },
  start ()
  {
    versionNavigation().catch( error => console.warn( "Could not load documentation versions.", error ) );
    documentationNavigation().catch( error => console.warn( "Could not load the documentation side menu.", error ) );
    foldReferenceDetails();
    memberIndex();
    parameterTables();
    codeTools();
  },
};
