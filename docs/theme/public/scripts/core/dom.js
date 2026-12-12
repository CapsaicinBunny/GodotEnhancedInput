/** @format */

export function element ( tag, className, value )
{
  const node = document.createElement( tag );
  if ( className ) node.className = className;
  if ( value !== undefined ) node.textContent = value;
  return node;
}

// A Bootstrap Icons glyph (DocFX ships the icon font). Decorative: the control carries the label.
export function icon ( name, className )
{
  const glyph = element( "i", `bi bi-${ name }${ className ? " " + className : "" }` );
  glyph.setAttribute( "aria-hidden", "true" );
  return glyph;
}

export function iconButton ( name, label, className )
{
  const button = element( "button", `gei-icon-button${ className ? " " + className : "" }` );
  button.type = "button";
  button.title = label;
  button.setAttribute( "aria-label", label );
  button.append( icon( name ) );
  return button;
}

export function textButton ( label, className )
{
  const button = element( "button", `gei-text-button${ className ? " " + className : "" }`, label );
  button.type = "button";
  return button;
}

export function isEditable ( target )
{
  return target instanceof HTMLElement && ( target.isContentEditable || /^(INPUT|TEXTAREA|SELECT)$/.test( target.tagName ) );
}
