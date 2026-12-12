/** @format */

import baseGdscript from "../../vendor/gdscript.js";

// Preserve the existing GDScript grammar extension.
export function gdscript ( hljs )
{
  const language = baseGdscript( hljs );
  const controlFlow = [ "break", "continue", "elif", "else", "for", "if", "match", "pass", "return", "when", "while" ];
  const { keyword, literal, built_in: builtIn, types } = language.keywords;
  const reserved = [ ...keyword, ...literal, ...builtIn, ...types ].join( "|" );
  const call = new RegExp( "\\b(?!(?:" + reserved + ")\\b)[A-Za-z_]\\w*(?=[ \\t]*\\()" );
  return {
    ...language,
    keywords: {
      keyword: keyword.filter( ( word ) => !controlFlow.includes( word ) ),
      "control-flow": controlFlow,
      literal,
      built_in: builtIn,
      type: types,
    },
    contains: [
      {
        begin: [ /\bfunc/, /[ \t]+/, /[A-Za-z_]\w*(?=[ \t]*\()/ ],
        beginScope: { 1: "keyword", 3: "function-declaration" },
      },
      { scope: "meta", match: /@[A-Za-z_]\w*/ },
      { scope: "node-reference", match: /[$%](?:"[^"\r\n]*"|'[^'\r\n]*'|[A-Za-z_][\w/]*)/ },
      { scope: "string", begin: /"""/, end: /"""/, contains: [ hljs.BACKSLASH_ESCAPE ] },
      { scope: "string", begin: /'''/, end: /'''/, contains: [ hljs.BACKSLASH_ESCAPE ] },
      hljs.APOS_STRING_MODE,
      ...language.contains,
      { scope: "function-call", match: call },
      { scope: "type", match: /\b[A-Z](?=[A-Za-z0-9]*[a-z])[A-Za-z0-9]*\b/ },
      { scope: "operator", match: /[-+*/%=!<>|&^~.:]/ },
    ],
  };
}

const flow = new Set(
  "if else switch case default for foreach while do break continue return throw try catch finally goto yield when".split(
    " ",
  ),
);
export function enhanceCSharp ( { el, result } )
{
  if (
    !el ||
    ( ![ "cs", "csharp", "c#" ].includes( result?.language?.toLowerCase() ) &&
      !el.matches( ".lang-cs,.lang-csharp,.language-cs,.language-csharp" ) )
  )
    return;
  for ( const span of el.querySelectorAll( ".hljs-keyword" ) )
  {
    if ( !span.closest( ".hljs-meta" ) && flow.has( span.textContent ) ) span.classList.add( "hljs-control-flow" );
  }
  // Supplement only unclassified, top-level text. Never rewrite strings/comments.
  // These are lexical hints, not semantic C# analysis.
  const pattern = /\b([A-Za-z_]\w*)(?=[ \t]*\()|(?:\+=|-=|\*=|\/=|=>|==|!=|&&|\|\||[+*/%=!<>-])/g;
  for ( const node of [ ...el.childNodes ] )
  {
    if ( node.nodeType !== Node.TEXT_NODE ) continue;
    const source = node.data;
    const fragment = document.createDocumentFragment();
    let end = 0;
    for ( const match of source.matchAll( pattern ) )
    {
      fragment.append( source.slice( end, match.index ) );
      const span = document.createElement( "span" );
      span.className = match[ 1 ] ? "hljs-function-call" : "hljs-operator";
      span.textContent = match[ 0 ];
      fragment.append( span );
      end = match.index + match[ 0 ].length;
    }
    if ( end )
    {
      fragment.append( source.slice( end ) );
      node.replaceWith( fragment );
    }
  }
}
