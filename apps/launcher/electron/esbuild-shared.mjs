// Bundled CommonJS dependencies (ws, and anything it pulls in) still call
// `require` for Node builtins, which an ESM bundle has no binding for — esbuild
// leaves a `__require` shim that throws "Dynamic require of 'events' is not
// supported" the moment one is loaded. Giving the module a real `require` is
// what makes those calls resolve. Needed by every ESM output, so the dev watcher
// and the production build share one definition.
export const esmRequireBanner = {
  js: "import { createRequire as __createRequire } from 'node:module';\nconst require = __createRequire(import.meta.url);",
};
