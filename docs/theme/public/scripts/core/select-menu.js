/** @format */

import { element, icon } from "./dom.js";

// A styled single-choice menu in place of a native <select>, whose open list the browser draws
// itself and the theme cannot style. It uses Bootstrap's dropdown (opened by click, Enter, Space
// or the arrow keys; the arrow keys move between choices, Escape closes), like the header's menus.
//
//   const kind = selectMenu( { label: "Member type", options: [ { value, label } ], value, onChange } );
//   container.append( kind.element ); kind.value; kind.value = "All";
export function selectMenu ( { label, options, value, onChange, className } )
{
  const root = element( "div", `dropdown gei-select${ className ? " " + className : "" }` );
  const trigger = element( "button", "gei-select-trigger" );
  trigger.type = "button";
  trigger.dataset.bsToggle = "dropdown";
  trigger.setAttribute( "aria-expanded", "false" );
  const current = element( "span", "gei-select-value" );
  trigger.append( current, icon( "chevron-down", "gei-select-chevron" ) );
  const list = element( "ul", "dropdown-menu gei-select-menu" );
  root.append( trigger, list );

  let selected = value ?? options[ 0 ]?.value;
  let choices = [];

  function setOptions ( next )
  {
    choices = next.map( option =>
    {
      const row = element( "li" );
      const choice = element( "button", "dropdown-item gei-select-choice" );
      choice.type = "button";
      choice.append( icon( "check2", "gei-select-check" ), element( "span", "", option.label ) );
      choice.addEventListener( "click", () =>
      {
        const changed = option.value !== selected;
        select( option.value );
        trigger.focus();
        if ( changed ) onChange?.( option.value );
      } );
      row.append( choice );
      return { option, choice, row };
    } );
    list.replaceChildren( ...choices.map( entry => entry.row ) );
    select( choices.some( entry => entry.option.value === selected ) ? selected : choices[ 0 ]?.option.value );
  }

  function select ( next )
  {
    selected = next;
    for ( const { option, choice } of choices )
    {
      const active = option.value === next;
      choice.classList.toggle( "active", active );
      if ( active ) choice.setAttribute( "aria-current", "true" );
      else choice.removeAttribute( "aria-current" );
      if ( active )
      {
        current.textContent = option.label;
        trigger.setAttribute( "aria-label", `${ label }: ${ option.label }` );
      }
    }
  }

  setOptions( options );
  return {
    element: root,
    get value () { return selected; },
    set value ( next ) { select( next ); },
    setOptions,
  };
}
