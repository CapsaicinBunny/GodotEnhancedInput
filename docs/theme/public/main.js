/** @format */

// DocFX loads this module and calls start() before it renders the navbar, the side menus,
// the outline and the search, so start() can rearrange the page chrome they render into.
//
//   scripts/core         DOM helpers, site paths, preferences, header measurement
//   scripts/navigation   header, version menu, sidebar and its tree, article outline
//   scripts/api          API page enhancements: folded details, member index, parameter tables
//   scripts/code         syntax highlighting and code block tools
//   scripts/search       the search page, on DocFX's search index and worker

import { enhanceCSharp, gdscript } from "./scripts/code/highlighting.js";
import { codeTools } from "./scripts/code/code-tools.js";
import { foldReferenceDetails } from "./scripts/api/reference-details.js";
import { memberIndex } from "./scripts/api/member-index.js";
import { parameterTables } from "./scripts/api/parameter-tables.js";
import { trackHeaderHeight } from "./scripts/core/layout.js";
import { currentSection } from "./scripts/core/site.js";
import { trackOutline } from "./scripts/navigation/article-outline.js";
import { bindSearchShortcut, buildHeader } from "./scripts/navigation/header.js";
import { applyDensity } from "./scripts/navigation/density.js";
import { createSidebar } from "./scripts/navigation/sidebar.js";
import { versionNavigation } from "./scripts/navigation/versions.js";
import { enableSearchPage } from "./scripts/search/search-page.js";

// Before DocFX renders anything, so the page appears at the reader's text density.
applyDensity();

export default {
  configureHljs ( hljs )
  {
    hljs.registerLanguage( "gdscript", gdscript );
    hljs.addPlugin( { "after:highlightElement": enhanceCSharp } );
  },
  start ()
  {
    const section = currentSection();
    const header = buildHeader( section );
    if ( header )
    {
      trackHeaderHeight( header.header );
      if ( header.search )
      {
        bindSearchShortcut( header.search, header.openSearch );
        enableSearchPage( { header: header.header, input: header.search } );
      }
    }
    versionNavigation( header?.versionSlots ).catch( error => console.warn( "Could not load documentation versions.", error ) );
    createSidebar( section, header?.toggles ?? [] ).catch( error => console.warn( "Could not load the documentation side menu.", error ) );
    trackOutline();
    foldReferenceDetails();
    memberIndex();
    parameterTables();
    codeTools();
  },
};
