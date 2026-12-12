/** @format */

import { element } from "../core/dom.js";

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

export function codeTools ()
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
