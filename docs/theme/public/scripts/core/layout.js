/** @format */

// The width from which the sidebar sits beside the article; below it, it opens as a drawer.
export const desktop = matchMedia( "(min-width: 768px)" );

// The width below which the header compacts: search becomes an icon, the sections a dropdown
// beside a sidebar button, and the version menu moves to a row under the header.
export const compact = matchMedia( "(max-width: 991.98px)" );

// Publishes the header's measured height as --docs-header-height, which the sticky sidebar,
// outline and anchor offsets use, so they follow the header when it wraps or changes.
export function trackHeaderHeight ( header )
{
  const update = () =>
    document.documentElement.style.setProperty( "--docs-header-height", `${ Math.round( header.getBoundingClientRect().height ) }px` );
  update();
  new ResizeObserver( update ).observe( header );
}

export function headerHeight ()
{
  return parseFloat( getComputedStyle( document.documentElement ).getPropertyValue( "--docs-header-height" ) ) || 0;
}
