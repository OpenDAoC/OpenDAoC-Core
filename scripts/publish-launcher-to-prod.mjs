#!/usr/bin/env node

import { existsSync, readdirSync, statSync } from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";

const scriptDirectory = path.dirname(fileURLToPath(import.meta.url));
const repositoryRoot = path.resolve(scriptDirectory, "..");

const defaultOptions = {
  sshTarget: "ansible@blackthorn-prod-fileserver.bt.internal",
  remoteDirectory: "/var/www/patch.blackthorn-daoc.com/launcher/electron",
  artifactsRoot: path.join(repositoryRoot, "artifacts", "electron"),
  platform: process.platform === "linux" ? "linux" : "windows",
};

function printHelp() {
  console.log(`Usage: node ./scripts/publish-launcher-to-prod.mjs [options]

Publishes electron-builder artifacts to the Blackthorn generic update feed.
Payloads are installed first and latest*.yml is installed last, so clients
never observe metadata for an incomplete release.

Options:
  --ssh-target <target>          Default: ${defaultOptions.sshTarget}
  --remote-directory <path>     Default: ${defaultOptions.remoteDirectory}
  --artifacts-root <path>       Default: artifacts/electron
  --platform <windows|linux>    Default: ${defaultOptions.platform}
  --help
`);
}

function parseArgs(argv) {
  const options = { ...defaultOptions };
  for (let index = 0; index < argv.length; index += 1) {
    const arg = argv[index];
    if (arg === "--help" || arg === "-h") {
      printHelp();
      process.exit(0);
    }
    const value = argv[index + 1];
    if (!arg.startsWith("--") || !value || value.startsWith("--")) {
      throw new Error(`Invalid or incomplete argument: ${arg}`);
    }
    switch (arg.slice(2)) {
      case "ssh-target":
        options.sshTarget = value;
        break;
      case "remote-directory":
        options.remoteDirectory = value;
        break;
      case "artifacts-root":
        options.artifactsRoot = path.resolve(process.cwd(), value);
        break;
      case "platform":
        options.platform = value;
        break;
      default:
        throw new Error(`Unknown argument: ${arg}`);
    }
    index += 1;
  }
  if (!new Set(["windows", "linux"]).has(options.platform)) {
    throw new Error("--platform must be windows or linux");
  }
  return options;
}

async function runCommand(command, args, { capture = false } = {}) {
  const { spawnSync } = await import("node:child_process");
  const result = spawnSync(command, args, {
    encoding: "utf8",
    stdio: capture ? ["inherit", "pipe", "inherit"] : "inherit",
  });
  if (result.error) throw result.error;
  if (result.status !== 0) {
    throw new Error(`Command failed: ${command} ${args.join(" ")}`);
  }
  return capture ? String(result.stdout || "").trim() : "";
}

function shellQuote(value) {
  return `'${String(value).replaceAll("'", `'"'"'`)}'`;
}

function findReleaseDirectory(artifactsRoot) {
  if (!existsSync(artifactsRoot)) {
    throw new Error(`Artifact root does not exist: ${artifactsRoot}`);
  }
  const directories = readdirSync(artifactsRoot)
    .map((entry) => path.join(artifactsRoot, entry))
    .filter((entry) => statSync(entry).isDirectory())
    .sort((left, right) => statSync(right).mtimeMs - statSync(left).mtimeMs);
  if (directories.length === 0) {
    throw new Error(
      `No versioned release directories found under ${artifactsRoot}`,
    );
  }
  return directories[0];
}

function selectArtifacts(releaseDirectory, platform) {
  const names = readdirSync(releaseDirectory).filter((entry) =>
    statSync(path.join(releaseDirectory, entry)).isFile(),
  );
  const metadataName =
    platform === "windows" ? "latest.yml" : "latest-linux.yml";
  const payloadPattern =
    platform === "windows"
      ? /\.(exe|blockmap)$/i
      : /\.(AppImage|tar\.gz|deb|rpm|blockmap)$/i;
  const metadata = names.filter((name) => name === metadataName);
  const payloads = names.filter((name) => payloadPattern.test(name));
  if (metadata.length !== 1) {
    throw new Error(`Expected ${metadataName} in ${releaseDirectory}`);
  }
  if (payloads.length === 0) {
    throw new Error(
      `No ${platform} Electron payloads found in ${releaseDirectory}`,
    );
  }
  return { metadata: metadata[0], payloads };
}

async function main() {
  const options = parseArgs(process.argv.slice(2));
  const releaseDirectory = findReleaseDirectory(options.artifactsRoot);
  const { metadata, payloads } = selectArtifacts(
    releaseDirectory,
    options.platform,
  );
  const sshOptions = [
    "-o",
    "StrictHostKeyChecking=accept-new",
    "-o",
    "LogLevel=ERROR",
  ];
  const remoteHome = await runCommand(
    "ssh",
    [...sshOptions, options.sshTarget, 'printf %s "$HOME"'],
    { capture: true },
  );
  if (!remoteHome.startsWith("/"))
    throw new Error(`Unexpected remote home: ${remoteHome}`);

  const timestamp = Date.now().toString();
  const stageDirectory = `${remoteHome}/launcher-electron-${timestamp}`;
  const backupDirectory = `${remoteHome}/launcher-electron-backup-${timestamp}`;
  await runCommand("ssh", [
    ...sshOptions,
    options.sshTarget,
    `mkdir -p ${shellQuote(stageDirectory)} ${shellQuote(backupDirectory)}`,
  ]);

  try {
    for (const name of [...payloads, metadata]) {
      await runCommand("scp", [
        ...sshOptions,
        path.join(releaseDirectory, name),
        `${options.sshTarget}:${stageDirectory}/${name}`,
      ]);
    }

    const allNames = [...payloads, metadata];
    const backupCommands = allNames.map((name) => {
      const destination = path.posix.join(options.remoteDirectory, name);
      const backup = path.posix.join(backupDirectory, name);
      return `if [ -f ${shellQuote(destination)} ]; then cp ${shellQuote(destination)} ${shellQuote(backup)}; fi`;
    });
    const installCommands = [...payloads, metadata].map((name) => {
      const staged = path.posix.join(stageDirectory, name);
      const destination = path.posix.join(options.remoteDirectory, name);
      return `mv ${shellQuote(staged)} ${shellQuote(destination)} && chmod 0644 ${shellQuote(destination)}`;
    });
    const body = [
      "set -eu",
      `mkdir -p ${shellQuote(options.remoteDirectory)}`,
      ...backupCommands,
      ...installCommands,
    ].join("; ");
    await runCommand("ssh", [
      ...sshOptions,
      "-tt",
      options.sshTarget,
      `sudo sh -lc ${shellQuote(body)}`,
    ]);
  } finally {
    await runCommand("ssh", [
      ...sshOptions,
      options.sshTarget,
      `rm -rf -- ${shellQuote(stageDirectory)}`,
    ]).catch(() => {});
  }

  console.log(
    `Published ${options.platform} Electron release from ${releaseDirectory}`,
  );
  console.log(
    `Update feed: https://patch.blackthorn-daoc.com/launcher/electron/${metadata}`,
  );
}

main().catch((error) => {
  console.error(error instanceof Error ? error.message : String(error));
  process.exitCode = 1;
});
