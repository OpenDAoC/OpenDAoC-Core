import { build } from "esbuild";
import { rm } from "node:fs/promises";
import { esmRequireBanner } from "./esbuild-shared.mjs";

await rm("dist-electron", { recursive: true, force: true });

await Promise.all([
  build({
    entryPoints: ["electron/main.ts"],
    outfile: "dist-electron/main.js",
    bundle: true,
    platform: "node",
    target: "node22",
    format: "esm",
    banner: esmRequireBanner,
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
