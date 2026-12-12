/** @format */

import { element, icon, isEditable } from "../core/dom.js";
import { SECTIONS, sitePage } from "../core/site.js";

// Rebuilds DocFX's single-row navbar as a two-row documentation header:
//   [menu] [logo · name] [version]                         [GitHub · theme]
//   Home  Manual  API reference                      [Search documentation  Ctrl K]
// It moves DocFX's own #navbar (icon links, theme picker) and #search form rather than copying
// them, so DocFX still renders into them and keeps its search behaviour. DocFX's section links,
// which it renders into #navbar as dropdowns, are hidden by CSS: the section row replaces them
// and the sidebar holds each section's pages.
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

  const toggle = element( "button", "gei-nav-toggle" );
  toggle.type = "button";
  toggle.hidden = true; // The sidebar shows it on pages that have one.
  toggle.append( icon( "list" ) );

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

  const versionSlot = element( "div", "gei-version-slot" );
  const tools = element( "div", "gei-header-tools" );
  if ( navbar ) tools.append( navbar );

  const sections = element( "nav", "gei-sections" );
  sections.setAttribute( "aria-label", "Documentation sections" );
  for ( const { id, name: label, href } of SECTIONS )
  {
    const link = element( "a", `gei-section-link gei-nav-link gei-section-${ id }`, label );
    link.href = sitePage( href ).href;
    if ( id === section ) link.setAttribute( "aria-current", location.pathname === new URL( link.href ).pathname ? "page" : "true" );
    sections.append( link );
  }

  const bottom = row( "gei-header-bottom", sections );
  let input = null;
  if ( search )
  {
    input = decorateSearch( search );
    bottom.firstChild.append( search );
  }
  header.className = "gei-header";
  legacy.replaceWith( row( "gei-header-top", toggle, brand, versionSlot, tools ), bottom );
  return { header, toggle, versionSlot, search: input };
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
  const mac = /Mac|iPhone|iPad/.test( navigator.userAgentData?.platform || navigator.platform || "" );
  input.placeholder = "Search documentation";
  input.setAttribute( "aria-keyshortcuts", mac ? "Meta+K /" : "Control+K /" );
  const hint = element( "kbd", "gei-search-key", mac ? "⌘ K" : "Ctrl K" );
  hint.setAttribute( "aria-hidden", "true" );
  form.append( hint );
  return input;
}

// Ctrl+K (⌘K on macOS) or "/" outside a text field focuses the search box. The box stays
// disabled until DocFX has loaded the search index; the shortcut does nothing until then.
export function bindSearchShortcut ( input )
{
  document.addEventListener( "keydown", event =>
  {
    const combo = event.key.toLowerCase() === "k" && ( event.ctrlKey || event.metaKey ) && !event.altKey && !event.shiftKey;
    const slash = event.key === "/" && !event.ctrlKey && !event.metaKey && !event.altKey && !isEditable( event.target );
    if ( ( !combo && !slash ) || input.disabled ) return;
    event.preventDefault();
    input.focus();
    input.select();
  } );
}
