/** @format */

import { headerHeight } from "../core/layout.js";

// DocFX renders the "In this article" outline into #affix after the page loads. This marks the
// entry of the section being read while the reader scrolls, and keeps it in view in a long outline.
export function trackOutline ()
{
  const affix = document.getElementById( "affix" );
  if ( !affix ) return;
  if ( start( affix ) ) return;
  const observer = new MutationObserver( () =>
  {
    if ( start( affix ) ) observer.disconnect();
  } );
  observer.observe( affix, { childList: true, subtree: true } );
}

function start ( affix )
{
  const entries = [];
  for ( const link of affix.querySelectorAll( 'a[href^="#"]' ) )
  {
    const heading = document.getElementById( decodeURIComponent( link.hash.slice( 1 ) ) );
    if ( heading ) entries.push( { heading, link } );
  }
  if ( !entries.length ) return false;

  const panel = affix.closest( ".affix" ) || affix;
  let current = null;
  let frame = 0;
  const update = () =>
  {
    frame = 0;
    if ( !panel.offsetParent ) return; // The outline is hidden at this width.
    const limit = headerHeight() + 24;
    let active = entries[ 0 ];
    for ( const entry of entries )
    {
      if ( entry.heading.getBoundingClientRect().top > limit ) break;
      active = entry;
    }
    if ( innerHeight + scrollY >= document.documentElement.scrollHeight - 2 ) active = entries.at( -1 );
    if ( active === current ) return;
    current?.link.classList.remove( "gei-outline-active" );
    current?.link.removeAttribute( "aria-current" );
    current = active;
    current.link.classList.add( "gei-outline-active" );
    current.link.setAttribute( "aria-current", "location" );
    const view = panel.getBoundingClientRect();
    const item = current.link.getBoundingClientRect();
    if ( item.top < view.top || item.bottom > view.bottom ) panel.scrollTop += item.top - view.top - panel.clientHeight / 3;
  };
  const schedule = () => { frame ||= requestAnimationFrame( update ); };
  addEventListener( "scroll", schedule, { passive: true } );
  addEventListener( "resize", schedule, { passive: true } );
  schedule();
  return true;
}
