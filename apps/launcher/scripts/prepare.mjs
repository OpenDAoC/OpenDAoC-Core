import { execFileSync } from "node:child_process";
import { existsSync } from "node:fs";
import { resolve } from "node:path";
import { fileURLToPath } from "node:url";

const launcherRoot = resolve(fileURLToPath(new URL("..", import.meta.url)));
const repositoryRoot = resolve(launcherRoot, "../..");
const gitDirectory = resolve(repositoryRoot, ".git");
const huskyBinary = resolve(launcherRoot, "node_modules/husky/bin.js");

// Railway builds from the launcher subtree and has no repository-level .git
// directory. Git hooks are useful locally, but are not needed for deploys.
if (!existsSync(gitDirectory) || !existsSync(huskyBinary)) {
  process.exit(0);
}

execFileSync(process.execPath, [huskyBinary], {
  cwd: repositoryRoot,
  stdio: "inherit",
});
