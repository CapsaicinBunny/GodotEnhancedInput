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

function addPropertyIndex() {
  const properties = document.querySelector("article[data-uid] > h2#properties");
  if (!properties) return;

  const table = document.createElement("table");
  table.className = "property-index";
  table.setAttribute("aria-label", "Property index");
  const header = table.createTHead().insertRow();
  for (const label of ["Type", "Property", "Description"]) {
    const column = document.createElement("th");
    column.scope = "col";
    column.textContent = label;
    header.append(column);
  }

  const rows = table.createTBody();
  for (let member = properties.nextElementSibling; member && member.tagName !== "H2"; member = member.nextElementSibling) {
    const name = member.matches("h3[data-uid][id]") && member.querySelector(":scope > span");
    if (!name) continue;

    const link = document.createElement("a");
    link.href = "#" + encodeURIComponent(member.id);
    link.textContent = name.textContent.trim();
    const row = rows.insertRow();
    const typeCell = row.insertCell();
    row.insertCell().append(link);
    const descriptionCell = row.insertCell();

    for (let detail = member.nextElementSibling; detail && !detail.matches("h2, h3, a[data-overload]"); detail = detail.nextElementSibling) {
      if (detail.matches(".summary")) {
        const paragraph = detail.querySelector("p");
        descriptionCell.textContent = (paragraph ?? detail).textContent.trim();
      }
      if (detail.matches("dl.parameters")) {
        const terms = detail.querySelectorAll("dt");
        const type = terms.length === 1 ? terms[0] : terms[terms.length - 1];
        if (type) {
          typeCell.replaceChildren(...Array.from(type.childNodes, node => node.cloneNode(true)));
        }
      }
    }
  }

  if (rows.rows.length) properties.after(table);
}

export default {
  configureHljs(hljs) {
    hljs.registerLanguage("gdscript", gdscript);
  },
  start: addPropertyIndex,
};
