/** @format */

import { element } from "../core/dom.js";

// Folds an API page's inherited members into a disclosure. (Declarations get theirs, with C# and
// GDScript tabs, from declaration-tabs.js.)
export function foldReferenceDetails ()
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
}
