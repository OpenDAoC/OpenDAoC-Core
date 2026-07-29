import { build } from "esbuild";
import { rm } from "node:fs/promises";

await rm("dist-electron", { recursive: true, force: true });

await Promise.all([
  build({
    entryPoints: ["electron/main.ts"],
    outfile: "dist-electron/main.js",
    bundle: true,
    platform: "node",
    target: "node22",
    format: "esm",
    minify: true,
    legalComments: "none",
    external: ["electron", "electron-updater", "koffi", "@xhayper/discord-rpc"],
  }),
  build({
    entryPoints: ["electron/preload.ts"],
    outfile: "dist-electron/preload.cjs",
    bundle: true,
    platform: "node",
    target: "node22",
    format: "cjs",
    minify: true,
    legalComments: "none",
    external: ["electron"],
  }),
  build({
    entryPoints: ["electron/anti-macro-helper.ts"],
    outfile: "dist-electron/anti-macro-helper.cjs",
    bundle: true,
    platform: "node",
    target: "node22",
    format: "cjs",
    minify: true,
    legalComments: "none",
    external: ["koffi"],
  }),
]);
