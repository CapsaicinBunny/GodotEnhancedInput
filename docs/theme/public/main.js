import baseGdscript from "./vendor/gdscript.js";

// Token distinctions follow the Godot documentation's Sphinx lexer.
// https://github.com/godotengine/godot-docs/blob/master/_extensions/gdscript.py
function gdscript(hljs) {
  const language = baseGdscript(hljs);
  const controlFlow = ["break", "continue", "elif", "else", "for", "if", "match", "pass", "return", "when", "while"];
  const { keyword, literal, built_in: builtIn, types } = language.keywords;
  const reserved = [...keyword, ...literal, ...builtIn, ...types].join("|");
  const call = new RegExp("\\b(?!(?:" + reserved + ")\\b)[A-Za-z_]\\w*(?=[ \\t]*\\()");

  return {
    ...language,
    keywords: {
      keyword: keyword.filter(word => !controlFlow.includes(word)),
      "control-flow": controlFlow,
      literal,
      built_in: builtIn,
      type: types,
    },
    contains: [
      {
        begin: [/\bfunc/, /[ \t]+/, /[A-Za-z_]\w*(?=[ \t]*\()/],
        beginScope: { 1: "keyword", 3: "function-declaration" },
      },
      { scope: "meta", match: /@[A-Za-z_]\w*/ },
      { scope: "node-reference", match: /[$%](?:"[^"\r\n]*"|'[^'\r\n]*'|[A-Za-z_][\w/]*)/ },
      { scope: "string", begin: /"""/, end: /"""/, contains: [hljs.BACKSLASH_ESCAPE] },
      { scope: "string", begin: /'''/, end: /'''/, contains: [hljs.BACKSLASH_ESCAPE] },
      hljs.APOS_STRING_MODE,
      ...language.contains,
      { scope: "function-call", match: call },
      { scope: "type", match: /\b[A-Z](?=[A-Za-z0-9]*[a-z])[A-Za-z0-9]*\b/ },
      { scope: "operator", match: /[-+*/%=!<>|&^~.:]/ },
    ],
  };
}

export default {
  configureHljs(hljs) {
    hljs.registerLanguage("gdscript", gdscript);
  },
};
