/** @format */

import { sitePage } from "../core/site.js";

// Searches DocFX's full-text index (index.json) with DocFX's own search worker, which builds the
// lunr index and caches it in IndexedDB. The worker starts on the first search, so pages that are
// only read never download the index.
//
// Worker protocol: post { init } and wait for { e: "index-ready" }; post { q } with a lunr query
// and receive { e: "query-ready", d: hits }, answered in order.

// The words of a text as the index splits them (DocFX's search-words.ts).
const separator = /[\s\-.()‌]+/;
export function queryWords ( text )
{
  return text.split( separator ).filter( Boolean );
}

let provider = null;

export function searchProvider ()
{
  provider ??= create();
  return provider;
}

function create ()
{
  const worker = new Worker( sitePage( "public/search-worker.min.js" ), { type: "module" } );
  const waiting = [];
  let markReady;
  const ready = new Promise( resolve => { markReady = resolve; } );
  worker.onmessage = ( { data } ) =>
  {
    if ( data.e === "index-ready" ) markReady();
    else if ( data.e === "query-ready" ) waiting.shift()?.( data.d || [] );
  };
  worker.onerror = event => console.error( "The documentation search failed to start.", event.message );
  worker.postMessage( { init: {} } );

  function run ( query )
  {
    return new Promise( resolve =>
    {
      waiting.push( resolve );
      worker.postMessage( { q: query } );
    } );
  }

  return {
    ready,

    // Every word must match. The index stems words ("triggers" is found as "trigger"), so a word
    // still being typed ("trig") matches nothing; the last word is also searched as a prefix, and
    // those hits follow the exact ones.
    async search ( text )
    {
      const words = queryWords( text );
      if ( !words.length ) return [];
      await ready;
      const exact = await run( words.map( word => `+${ word }` ).join( " " ) );
      const last = words.at( -1 ).toLowerCase().replace( /[^\p{L}\p{N}_]/gu, "" );
      if ( last.length < 2 ) return exact;
      const prefix = await run( [ ...words.slice( 0, -1 ).map( word => `+${ word }` ), `+${ last }*` ].join( " " ) );
      const seen = new Set( exact.map( hit => hit.href ) );
      return [ ...exact, ...prefix.filter( hit => !seen.has( hit.href ) ) ];
    },
  };
}
