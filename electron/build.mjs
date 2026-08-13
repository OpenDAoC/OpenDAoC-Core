import { build } from "esbuild";
import { rm } from "node:fs/promises";

await rm("dist-electron", { recursive: true, force: true });

await Promise.all([
  build({
    entryPoints: ["electron/main.ts"],
    outfile: "dist-electron/main.cjs",
    bundle: true,
    platform: "node",
    // Electron 22 embeds Node 16. Windows 8.1 support requires this runtime
    // instead of the newer Electron releases, so do not emit newer Node
    // syntax into the main process bundle.
    target: "node16",
    format: "cjs",
    minify: true,
    legalComments: "none",
    loader: {
      ".dat": "text",
    },
    // unzipper's aggregate entry point exposes optional S3 adapters that
    // reference @aws-sdk/client-s3. Keep the production dependency external
    // so esbuild does not traverse adapters the launcher never calls.
    external: [
      "electron",
      "electron-updater",
      "koffi",
      "@xhayper/discord-rpc",
      "unzipper",
    ],
  }),
  build({
    entryPoints: ["electron/preload.ts"],
    outfile: "dist-electron/preload.cjs",
    bundle: true,
    platform: "node",
    target: "node16",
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
    target: "node16",
    format: "cjs",
    minify: true,
    legalComments: "none",
    external: ["koffi"],
  }),
]);
