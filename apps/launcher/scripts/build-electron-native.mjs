import { copyFileSync, mkdirSync } from "node:fs";
import { execFileSync } from "node:child_process";
import path from "node:path";
import process from "node:process";
import { fileURLToPath } from "node:url";

if (process.platform !== "win32") process.exit(0);

const projectRoot = path.resolve(
  path.dirname(fileURLToPath(import.meta.url)),
  "..",
);
const buildRoot = path.join(
  projectRoot,
  "native",
  "btui-ingame",
  "build-electron-window-policy",
);
const output = path.join(projectRoot, "build", "electron-native");
const source = path.join(
  buildRoot,
  "bin",
  "Release",
  "btui_window_policy.dll",
);

execFileSync("cmake", [
  "-S",
  path.join(projectRoot, "native", "btui-ingame"),
  "-B",
  buildRoot,
  "-A",
  "x64",
  "-DBTUI_BUILD_BRIDGE=OFF",
  "-DBTUI_BUILD_CEF_HOST=OFF",
  "-DBUILD_TESTING=OFF",
], { stdio: "inherit" });
execFileSync("cmake", [
  "--build",
  buildRoot,
  "--config",
  "Release",
  "--target",
  "btui_window_policy",
  "--parallel",
], { stdio: "inherit" });

mkdirSync(output, { recursive: true });
copyFileSync(source, path.join(output, "btui_window_policy.dll"));
