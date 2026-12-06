import gdscript from "./vendor/gdscript.js";

export default {
  configureHljs(hljs) {
    hljs.registerLanguage("gdscript", gdscript);
  },
};
