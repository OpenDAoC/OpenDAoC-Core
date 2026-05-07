#!/usr/bin/env node

import { spawnSync } from 'node:child_process';
import { readFileSync, writeFileSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const __filename = fileURLToPath(import.meta.url);
const __dirname = path.dirname(__filename);

const defaultOptions = {
  level: 'patch',
  remote: 'origin',
  pipelinesOwner: 'daoc-blackthorn',
  pipelinesRepo: 'pipelines',
  workflowFile: 'stop-deploy-start.yaml',
  workflowRef: 'main',
  tauriConfigPath: path.resolve(__dirname, '../src-tauri/tauri.conf.json'),
  githubApiBaseUrl: 'https://api.github.com',
  token: process.env.GITHUB_TOKEN || process.env.GH_TOKEN || '',
  dryRun: false,
};

function printHelp() {
  console.log(`Usage: node ./scripts/deploy-launcher-from-tag.mjs [options]

Creates the next launcher release tag, pushes it, and dispatches the pipelines
deployment workflow with that tag.

Options:
  --level <patch|minor|major>    Semver component to increment. Default: ${defaultOptions.level}
  --remote <name>                Git remote to push to. Default: ${defaultOptions.remote}
  --pipelines-owner <owner>      Pipelines repo owner. Default: ${defaultOptions.pipelinesOwner}
  --pipelines-repo <repo>        Pipelines repo name. Default: ${defaultOptions.pipelinesRepo}
  --workflow-file <file>         Workflow file to dispatch. Default: ${defaultOptions.workflowFile}
  --workflow-ref <ref>           Ref used to dispatch the workflow. Default: ${defaultOptions.workflowRef}
  --tauri-config-path <path>     Path to tauri.conf.json
  --github-api-base-url <url>    Base GitHub API URL. Default: ${defaultOptions.githubApiBaseUrl}
  --token <token>                GitHub token. Defaults to GITHUB_TOKEN or GH_TOKEN
  --dry-run                      Print planned actions without changing git or calling GitHub
  --help                         Show this help text
`);
}

function parseArgs(argv) {
  const options = { ...defaultOptions };

  for (let index = 0; index < argv.length; index += 1) {
    const arg = argv[index];

    if (arg === '--help' || arg === '-h') {
      printHelp();
      process.exit(0);
    }

    if (arg === '--dry-run') {
      options.dryRun = true;
      continue;
    }

    if (!arg.startsWith('--')) {
      throw new Error(`Unexpected argument: ${arg}`);
    }

    const key = arg.slice(2);
    const value = argv[index + 1];

    if (!value || value.startsWith('--')) {
      throw new Error(`Missing value for argument: ${arg}`);
    }

    switch (key) {
      case 'level':
        options.level = value;
        break;
      case 'remote':
        options.remote = value;
        break;
      case 'pipelines-owner':
        options.pipelinesOwner = value;
        break;
      case 'pipelines-repo':
        options.pipelinesRepo = value;
        break;
      case 'workflow-file':
        options.workflowFile = value;
        break;
      case 'workflow-ref':
        options.workflowRef = value;
        break;
      case 'tauri-config-path':
        options.tauriConfigPath = path.resolve(process.cwd(), value);
        break;
      case 'github-api-base-url':
        options.githubApiBaseUrl = value.replace(/\/+$/, '');
        break;
      case 'token':
        options.token = value;
        break;
      default:
        throw new Error(`Unknown argument: ${arg}`);
    }

    index += 1;
  }

  if (!['patch', 'minor', 'major'].includes(options.level)) {
    throw new Error(`Unsupported --level '${options.level}'. Use patch, minor, or major.`);
  }

  return options;
}

function runCommand(command, args, { captureStdout = false } = {}) {
  const result = spawnSync(command, args, {
    cwd: path.resolve(__dirname, '..'),
    encoding: 'utf8',
    stdio: captureStdout ? ['inherit', 'pipe', 'inherit'] : 'inherit',
  });

  if (result.error) {
    throw result.error;
  }

  if (result.status !== 0) {
    throw new Error(`Command failed: ${command} ${args.join(' ')}`);
  }

  return captureStdout ? (result.stdout || '').trim() : '';
}

function runGit(args, options = {}) {
  return runCommand('git', args, options);
}

function parseSemver(input) {
  const match = String(input).trim().match(/^v?(\d+)\.(\d+)\.(\d+)$/);
  if (!match) {
    return null;
  }

  return {
    major: Number.parseInt(match[1], 10),
    minor: Number.parseInt(match[2], 10),
    patch: Number.parseInt(match[3], 10),
  };
}

function compareSemver(left, right) {
  if (left.major !== right.major) return left.major - right.major;
  if (left.minor !== right.minor) return left.minor - right.minor;
  return left.patch - right.patch;
}

function formatSemver(version) {
  return `${version.major}.${version.minor}.${version.patch}`;
}

function bumpSemver(version, level) {
  if (level === 'major') {
    return { major: version.major + 1, minor: 0, patch: 0 };
  }

  if (level === 'minor') {
    return { major: version.major, minor: version.minor + 1, patch: 0 };
  }

  return { major: version.major, minor: version.minor, patch: version.patch + 1 };
}

function readJson(filePath) {
  return JSON.parse(readFileSync(filePath, 'utf8'));
}

function writeJson(filePath, value) {
  writeFileSync(filePath, `${JSON.stringify(value, null, 2)}\n`, 'utf8');
}

function getHighestKnownVersion(tauriVersion, tagVersions) {
  const versions = [tauriVersion, ...tagVersions].filter(Boolean);

  if (versions.length === 0) {
    throw new Error('Could not determine a starting version from tauri.conf.json or git tags.');
  }

  return versions.reduce((highest, current) => {
    if (!highest) {
      return current;
    }

    return compareSemver(current, highest) > 0 ? current : highest;
  }, null);
}

function getLatestSemverTags() {
  const output = runGit(['tag', '--list', 'v*'], { captureStdout: true });

  return output
    .split(/\r?\n/)
    .map((line) => line.trim())
    .filter(Boolean)
    .map((tag) => ({ tag, version: parseSemver(tag) }))
    .filter((entry) => entry.version !== null);
}

function ensureCleanWorktree() {
  const status = runGit(['status', '--short'], { captureStdout: true });

  if (status) {
    throw new Error(
      'Working tree is not clean. Commit or stash your changes before creating a deploy tag.'
    );
  }
}

function ensureTagDoesNotExist(tagName) {
  const output = runGit(['tag', '--list', tagName], { captureStdout: true });

  if (output.trim() === tagName) {
    throw new Error(`Tag '${tagName}' already exists.`);
  }
}

function fetchRemoteTags(remote) {
  console.log(`Fetching latest tags from ${remote}...`);
  runGit(['fetch', '--tags', remote]);
}

async function dispatchWorkflow(options, tagName) {
  const workflowPath = `/repos/${options.pipelinesOwner}/${options.pipelinesRepo}/actions/workflows/${options.workflowFile}/dispatches`;
  const url = new URL(workflowPath, `${options.githubApiBaseUrl}/`);
  const response = await fetch(url, {
    method: 'POST',
    headers: {
      Accept: 'application/vnd.github+json',
      'X-GitHub-Api-Version': '2022-11-28',
      Authorization: `Bearer ${options.token}`,
      'Content-Type': 'application/json',
    },
    body: JSON.stringify({
      ref: options.workflowRef,
      inputs: {
        tag: tagName,
      },
    }),
  });

  if (response.ok) {
    return;
  }

  const errorText = await response.text();
  throw new Error(
    `GitHub workflow dispatch failed (${response.status} ${response.statusText}): ${errorText}`
  );
}

async function main() {
  const options = parseArgs(process.argv.slice(2));

  if (!options.token) {
    throw new Error('A GitHub token is required. Set GITHUB_TOKEN or GH_TOKEN, or pass --token.');
  }

  ensureCleanWorktree();
  fetchRemoteTags(options.remote);

  const tauriConfig = readJson(options.tauriConfigPath);
  const tauriVersion = parseSemver(tauriConfig.version);

  if (!tauriVersion) {
    throw new Error(`Unsupported Tauri version '${tauriConfig.version}'. Expected semver like 0.13.6.`);
  }

  const semverTags = getLatestSemverTags();
  const highestVersion = getHighestKnownVersion(
    tauriVersion,
    semverTags.map((entry) => entry.version)
  );
  const nextVersion = bumpSemver(highestVersion, options.level);
  const nextVersionString = formatSemver(nextVersion);
  const nextTagName = `v${nextVersionString}`;

  ensureTagDoesNotExist(nextTagName);

  console.log(`Highest known version: ${formatSemver(highestVersion)}`);
  console.log(`Next version: ${nextVersionString}`);
  console.log(`Tag to create: ${nextTagName}`);

  if (options.dryRun) {
    console.log('Dry run enabled. No files, commits, tags, pushes, or workflow dispatches were performed.');
    return;
  }

  tauriConfig.version = nextVersionString;
  writeJson(options.tauriConfigPath, tauriConfig);

  runGit(['add', options.tauriConfigPath]);
  runGit(['commit', '-m', `chore: release ${nextTagName}`]);
  runGit(['tag', nextTagName]);
  runGit(['push', options.remote, 'HEAD']);
  runGit(['push', options.remote, nextTagName]);

  await dispatchWorkflow(options, nextTagName);

  console.log(
    `Dispatched ${options.pipelinesOwner}/${options.pipelinesRepo}/${options.workflowFile} for ${nextTagName}.`
  );
}

try {
  await main();
} catch (error) {
  console.error(error instanceof Error ? error.message : String(error));
  process.exitCode = 1;
}
