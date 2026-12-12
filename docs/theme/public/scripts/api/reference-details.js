/** @format */

import { element } from "../core/dom.js";

// Folds inherited members and the C# declaration of API pages into disclosures.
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
  for ( const signature of article.querySelectorAll( ":scope > .codewrapper" ) )
  {
    const details = element( "details", "gei-api-signature" );
    details.append( element( "summary", "", "C# declaration" ) );
    signature.replaceWith( details );
    details.append( signature );
  }
}
