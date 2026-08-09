import { spawn } from "node:child_process";
import { createRequire } from "node:module";
import process from "node:process";
import waitOn from "wait-on";
import { context } from "esbuild";
import { esmRequireBanner } from "../electron/esbuild-shared.mjs";

const require = createRequire(import.meta.url);

const developmentEnv = {
  ...process.env,
  ...(process.platform === "win32"
    ? {
        BTUI_CEF_MODE: process.env.BTUI_CEF_MODE ?? "1",
        VITE_BTUI_CEF_MODE: process.env.VITE_BTUI_CEF_MODE ?? "true",
      }
    : {}),
};

const children = new Set();
const terminate = () => {
  for (const child of children) child.kill();
};
process.once("SIGINT", terminate);
process.once("SIGTERM", terminate);
process.once("exit", terminate);

const shared = {
  bundle: true,
  platform: "node",
  target: "node22",
  sourcemap: true,
};
const main = await context({
  ...shared,
  entryPoints: ["electron/main.ts"],
  outfile: "dist-electron/main.js",
  format: "esm",
  banner: esmRequireBanner,
  external: [
    "electron",
    "electron-updater",
    "koffi",
    "@xhayper/discord-rpc",
    "unzipper",
  ],
});
const preload = await context({
  ...shared,
  entryPoints: ["electron/preload.ts"],
  outfile: "dist-electron/preload.cjs",
  format: "cjs",
  external: ["electron"],
});
// A watch context does not guarantee that an existing output file has been
// refreshed before Electron is spawned. Rebuild both entry points first so a
// stale dist-electron/main.js cannot silently run old launcher behavior.
await Promise.all([main.rebuild(), preload.rebuild()]);
await Promise.all([main.watch(), preload.watch()]);

const npmCli = process.env.npm_execpath;
const vite = npmCli
  ? spawn(process.execPath, [npmCli, "run", "dev", "--", "--host", "127.0.0.1"], {
      stdio: "inherit",
      env: developmentEnv,
    })
  : spawn(process.platform === "win32" ? "npm.cmd" : "npm", ["run", "dev", "--", "--host", "127.0.0.1"], {
      stdio: "inherit",
      shell: process.platform === "win32",
      env: developmentEnv,
    });
children.add(vite);
vite.once("error", (error) => {
  console.error("Failed to start the Vite renderer:", error);
  terminate();
});
await waitOn({ resources: ["http-get://127.0.0.1:1420"], timeout: 60_000 });

const electron = spawn(
  require("electron"),
  ["."],
  {
    stdio: "inherit",
    env: {
      ...developmentEnv,
      ELECTRON_RENDERER_URL: "http://127.0.0.1:1420/",
    },
  },
);
children.add(electron);
electron.once("error", (error) => {
  console.error("Failed to start Electron:", error);
  terminate();
});
electron.once("exit", async (code) => {
  terminate();
  await Promise.all([main.dispose(), preload.dispose()]);
  process.exitCode = code ?? 0;
});
