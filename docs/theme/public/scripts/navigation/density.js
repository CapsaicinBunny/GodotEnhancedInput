/** @format */

import { element } from "../core/dom.js";
import { readPreference, writePreference } from "../core/preferences.js";

// Text density: Dense, Normal or Comfortable. It sets data-gei-density on the root element, which
// the density tokens in styles/tokens.css read, and is remembered across pages and editions.
const levels = [
  [ "dense", "Dense" ],
  [ "normal", "Normal" ],
  [ "comfortable", "Comfortable" ],
];

function current ()
{
  const value = readPreference( "density", "normal" );
  return levels.some( ( [ id ] ) => id === value ) ? value : "normal";
}

function apply ( value )
{
  if ( value === "normal" ) delete document.documentElement.dataset.geiDensity;
  else document.documentElement.dataset.geiDensity = value;
}

// Applies the saved density; called as soon as the theme script loads, before the page chrome is built.
export function applyDensity ()
{
  apply( current() );
}

// The header's text menu. It uses Bootstrap's dropdown, like DocFX's theme menu beside it.
export function densityMenu ()
{
  const menu = element( "div", "dropdown gei-density" );
  const button = element( "button", "btn border-0 gei-header-icon" );
  button.type = "button";
  button.title = "Text density";
  button.setAttribute( "aria-label", "Text density" );
  button.setAttribute( "aria-expanded", "false" );
  button.dataset.bsToggle = "dropdown";
  const glyph = element( "span", "gei-density-glyph", "Aa" );
  glyph.setAttribute( "aria-hidden", "true" );
  button.append( glyph );

  const list = element( "ul", "dropdown-menu dropdown-menu-end gei-density-menu" );
  const choices = levels.map( ( [ id, label ] ) =>
  {
    const item = element( "li" );
    const choice = element( "button", `dropdown-item gei-density-${ id }`, label );
    choice.type = "button";
    choice.dataset.density = id;
    choice.addEventListener( "click", () =>
    {
      apply( id );
      writePreference( "density", id === "normal" ? undefined : id );
      mark( id );
    } );
    item.append( choice );
    list.append( item );
    return choice;
  } );

  function mark ( selected )
  {
    for ( const choice of choices )
    {
      const active = choice.dataset.density === selected;
      choice.classList.toggle( "active", active );
      if ( active ) choice.setAttribute( "aria-current", "true" );
      else choice.removeAttribute( "aria-current" );
    }
  }

  mark( current() );
  menu.append( button, list );
  return menu;
}
