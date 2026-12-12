/** @format */

import { element } from "../core/dom.js";
import { codeLanguage, languages, onCodeLanguage, setCodeLanguage } from "../code/code-language.js";
import { gdscriptDeclaration, signalDeclaration } from "./gdscript-declaration.js";

// Each C# declaration on an API page becomes a "Declaration" disclosure with C# and GDScript tabs.
// The GDScript form is derived from the C# one (gdscript-declaration.js). The tabs follow the
// reader's code language (code-language.js), so choosing GDScript once shows it everywhere.

const labels = { csharp: "C#", gdscript: "GDScript" };
let highlighter = null;
let groups = 0;

// DocFX's highlight.js instance, for declarations completed after DocFX has highlighted the page.
export function useHighlighter ( hljs )
{
  highlighter = hljs;
}

export function declarationTabs ()
{
  const article = document.querySelector( "article[data-uid]" );
  if ( !article ) return;
  const wrappers = [ ...article.querySelectorAll( ":scope > .codewrapper" ) ];
  if ( !wrappers.length ) return;

  const typeCsharp = code( wrappers[ 0 ] );
  const enumMembers = enumFields( article );
  const typeDeclaration = gdscriptDeclaration( typeCsharp, { enumMembers } );
  const delegatePage = typeDeclaration && [ "signal", "callable" ].includes( typeDeclaration.kind );
  const inInterface = typeDeclaration?.kind === "interface";
  const panels = [];

  for ( const wrapper of wrappers )
  {
    let declaration = wrapper === wrappers[ 0 ] ? typeDeclaration : gdscriptDeclaration( code( wrapper ), { inInterface } );
    if ( delegatePage && wrapper !== wrappers[ 0 ] )
      declaration = { kind: "note", text: "# Part of the C# delegate. In GDScript, connect a Callable to the signal." };
    const gdscript = element( "code", "lang-gdscript", declaration?.text ?? "# No GDScript form." );
    if ( declaration?.kind === "event" ) completeSignal( wrapper, declaration, gdscript );
    panels.push( build( wrapper, gdscript ) );
  }

  const show = language =>
  {
    for ( const group of panels ) group.select( language );
  };
  show( codeLanguage() );
  onCodeLanguage( show );
}

function build ( wrapper, gdscriptCode )
{
  const id = `gei-declaration-${ ++groups }`;
  const details = element( "details", "gei-api-signature" );
  details.append( element( "summary", "", "Declaration" ) );
  const box = element( "div", "gei-declaration" );

  const bar = element( "div", "gei-declaration-bar" );
  const tablist = element( "div", "gei-declaration-tabs" );
  tablist.setAttribute( "role", "tablist" );
  tablist.setAttribute( "aria-label", "Declaration language" );
  const gdWrapper = element( "div", "codewrapper" );
  const pre = element( "pre" );
  pre.append( gdscriptCode );
  gdWrapper.append( pre );
  const content = { csharp: wrapper, gdscript: gdWrapper };
  const tabs = {}, sections = {};
  for ( const language of languages )
  {
    const tab = element( "button", "gei-declaration-tab", labels[ language ] );
    tab.type = "button";
    tab.id = `${ id }-${ language }`;
    tab.dataset.language = language;
    tab.setAttribute( "role", "tab" );
    tab.setAttribute( "aria-controls", `${ id }-${ language }-panel` );
    tab.addEventListener( "click", () => setCodeLanguage( language ) );
    tab.addEventListener( "keydown", event =>
    {
      if ( event.key !== "ArrowLeft" && event.key !== "ArrowRight" ) return;
      event.preventDefault();
      const next = languages[ ( languages.indexOf( language ) + 1 ) % languages.length ];
      setCodeLanguage( next );
      tabs[ next ].focus();
    } );
    tablist.append( tab );
    tabs[ language ] = tab;

    const section = element( "div", "gei-declaration-panel" );
    section.id = `${ id }-${ language }-panel`;
    section.setAttribute( "role", "tabpanel" );
    section.setAttribute( "aria-labelledby", tab.id );
    sections[ language ] = section;
  }

  const status = element( "span", "gei-code-status" );
  status.setAttribute( "role", "status" );
  const copy = element( "button", "gei-code-button", "Copy" );
  copy.type = "button";
  copy.setAttribute( "aria-label", "Copy the declaration" );
  let timer;
  copy.addEventListener( "click", async () =>
  {
    const shown = languages.find( language => !sections[ language ].hidden );
    try
    {
      await navigator.clipboard.writeText( content[ shown ].textContent.trim() );
      copy.textContent = "Copied";
      status.textContent = "Declaration copied.";
    }
    catch { status.textContent = "Copy failed. Select the code manually."; }
    clearTimeout( timer );
    timer = setTimeout( () => { copy.textContent = "Copy"; status.textContent = ""; }, 2200 );
  } );
  bar.append( tablist, status, copy );

  wrapper.replaceWith( details );
  sections.csharp.append( wrapper );
  sections.gdscript.append( gdWrapper );
  box.append( bar, sections.csharp, sections.gdscript );
  details.append( box );

  return {
    select ( language )
    {
      for ( const name of languages )
      {
        const active = name === language;
        tabs[ name ].setAttribute( "aria-selected", String( active ) );
        tabs[ name ].tabIndex = active ? 0 : -1;
        sections[ name ].hidden = !active;
      }
    },
  };
}

// An event's signal takes its parameters from its delegate, whose page the event links to.
async function completeSignal ( wrapper, declaration, gdscriptCode )
{
  let link = null;
  for ( let next = wrapper.nextElementSibling; next && !next.matches( "h2, h3, .codewrapper" ); next = next.nextElementSibling )
    link ??= [ ...next.querySelectorAll( "a.xref[href]" ) ].findLast( a => /EventHandler\.html/.test( a.getAttribute( "href" ) ) );
  if ( !link ) return;
  try
  {
    const html = await fetch( link.href ).then( response => response.text() );
    const page = new DOMParser().parseFromString( html, "text/html" );
    const delegate = page.querySelector( "article .codewrapper code" )?.textContent;
    if ( !delegate ) return;
    gdscriptCode.textContent = signalDeclaration( declaration, delegate );
    if ( highlighter )
    {
      delete gdscriptCode.dataset.highlighted;
      highlighter.highlightElement( gdscriptCode );
    }
  }
  catch { /* The signal keeps "(…)" for its parameters. */ }
}

function code ( wrapper )
{
  return wrapper.querySelector( "code" )?.textContent ?? "";
}

// An enum page's values, from its Fields list ("Axial = 0").
function enumFields ( article )
{
  const list = article.querySelector( ":scope > h2#fields + dl.parameters" );
  if ( !list ) return undefined;
  return [ ...list.querySelectorAll( ":scope > dt > code" ) ].map( field =>
  {
    const [ name, value ] = field.textContent.split( "=" ).map( part => part.trim() );
    return { name, value };
  } );
}
