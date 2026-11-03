#!/usr/bin/env node

import { existsSync, readFileSync, readdirSync, statSync } from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";

const scriptDirectory = path.dirname(fileURLToPath(import.meta.url));
const repositoryRoot = path.resolve(scriptDirectory, "..");
const reportOnly = process.argv.includes("--report");

const ignoredDirectories = new Set([
  ".git",
  "artifacts",
  "bin",
  "build",
  "dist",
  "node_modules",
  "obj",
  "target",
]);

function ignoredDirectory(name) {
  return (
    ignoredDirectories.has(name) ||
    /^build[-_]/.test(name) ||
    /^target[-_]/.test(name)
  );
}

function walk(directory) {
  const results = [];
  for (const entry of readdirSync(directory)) {
    if (ignoredDirectory(entry)) continue;
    const absolutePath = path.join(directory, entry);
    const stats = statSync(absolutePath);
    if (stats.isDirectory()) {
      results.push(...walk(absolutePath));
    } else {
      results.push(absolutePath);
    }
  }
  return results;
}

const packageJson = JSON.parse(
  readFileSync(path.join(repositoryRoot, "package.json"), "utf8"),
);
const packageDependencies = {
  ...packageJson.dependencies,
  ...packageJson.devDependencies,
  ...packageJson.optionalDependencies,
};

const tauriPackages = Object.keys(packageDependencies)
  .filter(
    (name) => name.startsWith("@tauri-apps/") || name.startsWith("tauri-"),
  )
  .sort();

const sourceFiles = walk(path.join(repositoryRoot, "src")).filter((file) =>
  /\.[cm]?[jt]sx?$/.test(file),
);
const tauriImports = [];
for (const file of sourceFiles) {
  const contents = readFileSync(file, "utf8");
  if (
    contents.includes("@tauri-apps/") ||
    contents.includes("__TAURI_INTERNALS__")
  ) {
    tauriImports.push(path.relative(repositoryRoot, file));
  }
}

const rustSources = walk(repositoryRoot)
  .filter((file) => file.endsWith(".rs"))
  .map((file) => path.relative(repositoryRoot, file));
const cargoFiles = ["Cargo.toml", "Cargo.lock"]
  .flatMap((name) =>
    walk(repositoryRoot)
      .filter((file) => path.basename(file) === name)
      .map((file) => path.relative(repositoryRoot, file)),
  )
  .sort();

// This documented Kiki seed runs inside the game server to profile chat. It
// does not implement a launcher host; keep every other C# source audited.
const gameServerProfilingSeed = path.join(
  repositoryRoot,
  "docs/profiling/chat-heavy-profile.cs",
);
const dotnetSources = walk(repositoryRoot)
  .filter((file) => file.endsWith(".cs") && file !== gameServerProfilingSeed)
  .map((file) => path.relative(repositoryRoot, file));
const dotnetManifests = walk(repositoryRoot)
  .filter((file) => file.endsWith(".csproj"))
  .map((file) => path.relative(repositoryRoot, file))
  .sort();

const legacyPaths = ["src-tauri", "src-dotnet"].filter((entry) =>
  existsSync(path.join(repositoryRoot, entry)),
);

const sections = [
  ["Tauri npm packages", tauriPackages],
  ["Renderer files coupled to Tauri", tauriImports],
  ["Rust source files", rustSources],
  ["Cargo manifests", cargoFiles],
  ["Legacy .NET source files", dotnetSources],
  ["Legacy .NET manifests", dotnetManifests],
  ["Legacy host directories", legacyPaths],
];

let issueCount = 0;
for (const [label, entries] of sections) {
  issueCount += entries.length;
  console.log(`${label}: ${entries.length}`);
  for (const entry of entries) console.log(`  ${entry}`);
}

if (issueCount === 0) {
  console.log("Electron migration audit passed: no Tauri or Rust remains.");
  process.exit(0);
}

console.log(`Electron migration audit found ${issueCount} remaining item(s).`);
if (!reportOnly) process.exitCode = 1;
