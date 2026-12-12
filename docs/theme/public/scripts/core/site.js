/** @format */

// The site root of this edition: a versioned edition lives under versions/<tag>/.
const root = document.querySelector( 'meta[name="docfx:rel"]' )?.content || "./";
export const site = new URL( root, location.href );

export function sitePage ( path )
{
  return new URL( path, site );
}

export const REPOSITORY = "https://github.com/CapsaicinBunny/GodotEnhancedInput";

// The top-level sections shown in the header. A section with a toc has a sidebar: the
// manual uses the "Manual" entry of the root toc, the API reference its own toc.
export const SECTIONS = [
  { id: "home", name: "Home", href: "index.html" },
  { id: "manual", name: "Manual", href: "manual.html", toc: "toc.json", tocEntry: "Manual" },
  { id: "api", name: "API reference", href: "api-guide.html", toc: "api/toc.json" },
];

// The section the current page belongs to, or null for pages outside them (the version archive).
export function currentSection ()
{
  const page = location.pathname;
  if ( page === site.pathname || page === sitePage( "index.html" ).pathname ) return "home";
  if ( page === sitePage( "versions.html" ).pathname ) return null;
  if ( page === sitePage( "api-guide.html" ).pathname || page.startsWith( sitePage( "api/" ).pathname ) ) return "api";
  return "manual";
}
