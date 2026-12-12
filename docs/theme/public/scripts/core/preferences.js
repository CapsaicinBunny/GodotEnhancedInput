/** @format */

// Reader preferences in localStorage, shared by every edition on the site. Storage can be
// unavailable (private modes, blocked cookies): reads then fall back and writes are skipped.
const prefix = "gei-docs:";

export function readPreference ( key, fallback )
{
  try
  {
    const value = localStorage.getItem( prefix + key );
    return value === null ? fallback : JSON.parse( value );
  }
  catch { return fallback; }
}

// Writing undefined removes the preference.
export function writePreference ( key, value )
{
  try
  {
    if ( value === undefined ) localStorage.removeItem( prefix + key );
    else localStorage.setItem( prefix + key, JSON.stringify( value ) );
  }
  catch { /* Preferences are optional. */ }
}
