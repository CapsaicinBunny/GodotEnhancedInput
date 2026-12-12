/** @format */

// A bulleted list made only of links, such as the feature reference's index pages, reads as a long
// column of blue text. Lists of four or more items where each item is a single link to a page of
// this site are shown as a grid of tiles instead (styles/content.css, ul.gei-link-grid).
export function linkLists ()
{
  for ( const list of document.querySelectorAll( "article ul" ) )
  {
    const items = [ ...list.children ];
    if ( items.length < 4 || !items.every( onlyALink ) ) continue;
    list.classList.add( "gei-link-grid" );
  }
}

function onlyALink ( item )
{
  if ( item.tagName !== "LI" || item.children.length !== 1 ) return false;
  const link = item.firstElementChild;
  return link.tagName === "A" && link.host === location.host && item.textContent.trim() === link.textContent.trim();
}
