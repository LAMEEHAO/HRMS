// Standalone script fixtures run without the shared Razor <head>. Supply its
// English window.t() contract so fixtures model the real page environment.
const vm = require('node:vm');
const english = (key, ...args) => String(key).replace(/\{(\d+)\}/g, (match, index) => args[index] === undefined ? match : String(args[index]));
module.exports = {
  ...vm,
  createContext(context = {}, options) {
    if (!context.t) context.t = english;
    if (context.window && !context.window.t) context.window.t = context.t;
    return vm.createContext(context, options);
  },
  runInNewContext(code, context = {}, options) {
    if (!context.t) context.t = english;
    if (context.window && !context.window.t) context.window.t = context.t;
    return vm.runInNewContext(code, context, options);
  }
};
