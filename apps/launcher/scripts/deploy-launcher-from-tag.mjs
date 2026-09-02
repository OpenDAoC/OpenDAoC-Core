#!/usr/bin/env node

import { spawnSync } from "node:child_process";
import { readFileSync, writeFileSync } from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";

const repositoryRoot = path.resolve(
  path.dirname(fileURLToPath(import.meta.url)),
  "..",
);

function parseArgs(argv) {
  const options = { level: "patch", remote: "origin", dryRun: false };
  for (let index = 0; index < argv.length; index += 1) {
    const value = argv[index];
    if (value === "--help" || value === "-h") {
      console.log(`Usage: npm run deploy:launcher -- [--level patch|minor|major] [--remote origin] [--dry-run]

Bumps package.json/package-lock.json, commits the release, and pushes a
launcher-v-prefixed tag. The Electron Launcher Release workflow builds the
Windows and Linux update artifacts automatically from that tag.`);
      process.exit(0);
    }
    if (value === "--dry-run") {
      options.dryRun = true;
      continue;
    }
    if (value === "--level" || value === "--remote") {
      const argument = argv[++index];
      if (!argument) throw new Error(`Missing value for ${value}`);
      options[value.slice(2)] = argument;
      continue;
    }
    throw new Error(`Unknown argument: ${value}`);
  }
  if (!new Set(["patch", "minor", "major"]).has(options.level))
    throw new Error("--level must be patch, minor, or major");
  return options;
}

function git(args, capture = false) {
  const result = spawnSync("git", args, {
    cwd: repositoryRoot,
    encoding: "utf8",
    stdio: capture ? ["ignore", "pipe", "inherit"] : "inherit",
  });
  if (result.error) throw result.error;
  if (result.status !== 0) throw new Error(`git ${args.join(" ")} failed`);
  return String(result.stdout ?? "").trim();
}

function parseVersion(value) {
  const match = /^(?:launcher-v)?(\d+)\.(\d+)\.(\d+)$/.exec(
    String(value).trim(),
  );
  return match ? match.slice(1).map(Number) : null;
}

function compare(left, right) {
  return left[0] - right[0] || left[1] - right[1] || left[2] - right[2];
}

function bump(version, level) {
  if (level === "major") return [version[0] + 1, 0, 0];
  if (level === "minor") return [version[0], version[1] + 1, 0];
  return [version[0], version[1], version[2] + 1];
}

const options = parseArgs(process.argv.slice(2));
if (git(["status", "--short"], true))
  throw new Error("Working tree is not clean. Commit or stash changes first.");
git(["fetch", "--tags", options.remote]);

const packageFile = path.join(repositoryRoot, "package.json");
const lockFile = path.join(repositoryRoot, "package-lock.json");
const manifest = JSON.parse(readFileSync(packageFile, "utf8"));
const current = parseVersion(manifest.version);
if (!current)
  throw new Error(`Unsupported package version '${manifest.version}'`);
// Server and upstream OpenDAoC tags share this repository. Only launcher tags
// participate in launcher version selection; the package version seeds the
// first monorepo release after the legacy v-prefixed tag series.
const tags = git(["tag", "--list", "launcher-v*"], true)
  .split(/\r?\n/)
  .map(parseVersion)
  .filter(Boolean);
const highest = tags.reduce(
  (candidate, version) =>
    compare(version, candidate) > 0 ? version : candidate,
  current,
);
const next = bump(highest, options.level).join(".");
const tag = `launcher-v${next}`;
if (git(["tag", "--list", tag], true) === tag)
  throw new Error(`Tag '${tag}' already exists.`);

console.log(`Release: ${manifest.version} -> ${next} (${tag})`);
if (options.dryRun) process.exit(0);

manifest.version = next;
writeFileSync(packageFile, `${JSON.stringify(manifest, null, 2)}\n`);
const lock = JSON.parse(readFileSync(lockFile, "utf8"));
lock.version = next;
lock.packages[""].version = next;
writeFileSync(lockFile, `${JSON.stringify(lock, null, 2)}\n`);

git(["add", "--", "package.json", "package-lock.json"]);
git(["commit", "-m", `chore: release ${tag}`]);
git(["tag", tag]);
git(["push", options.remote, "HEAD"]);
git(["push", options.remote, tag]);
console.log(`Pushed ${tag}; the Electron release workflow is now building it.`);
