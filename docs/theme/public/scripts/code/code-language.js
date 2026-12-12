/** @format */

import { readPreference, writePreference } from "../core/preferences.js";

// The reader's code language, C# or GDScript, shared by the API declarations' tabs and the
// manual's C#/GDScript tab groups, and remembered across pages.
//
// DocFX keeps its tab groups' choice only in the page's ?tabs= query, which is lost on the next
// page: start() hands it the remembered language before DocFX reads the query, and a click on one
// of DocFX's language tabs is remembered here.
export const languages = [ "csharp", "gdscript" ];

export function codeLanguage ()
{
  const query = new URLSearchParams( location.search ).get( "tabs" )?.split( "," ) ?? [];
  return languages.find( language => query.includes( language ) ) ?? readPreference( "code-language", "csharp" );
}

export function setCodeLanguage ( language )
{
  if ( !languages.includes( language ) ) return;
  writePreference( "code-language", language === "csharp" ? undefined : language );
  document.dispatchEvent( new CustomEvent( "gei:code-language", { detail: language } ) );
}

export function onCodeLanguage ( listener )
{
  document.addEventListener( "gei:code-language", event => listener( event.detail ) );
}

// Before DocFX renders its tab groups: select the remembered language through its ?tabs= query,
// and remember the language of any DocFX tab the reader clicks.
export function syncDocfxTabs ()
{
  const language = codeLanguage();
  const url = new URL( location.href );
  if ( document.querySelector( "article .tabGroup" ) && !url.searchParams.has( "tabs" ) && language !== "csharp" )
  {
    url.searchParams.set( "tabs", language );
    history.replaceState( history.state, "", url );
  }
  document.addEventListener( "click", event =>
  {
    const tab = event.target.closest?.( ".tabGroup a[data-tab]" );
    if ( !tab || event.target.closest( ".gei-declaration" ) ) return;
    const chosen = tab.dataset.tab.split( " " ).find( name => languages.includes( name ) );
    if ( chosen ) setCodeLanguage( chosen );
  } );
  // A language chosen elsewhere on the page (an API declaration) selects it in DocFX's groups too.
  onCodeLanguage( chosen =>
  {
    const tab = document.querySelector( `article .tabGroup a[data-tab~="${ chosen }"]:not(.active)` );
    if ( tab && !tab.closest( "[hidden]" ) ) tab.click();
  } );
}
