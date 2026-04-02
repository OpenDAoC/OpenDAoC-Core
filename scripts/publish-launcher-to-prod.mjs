#!/usr/bin/env node

import { spawnSync } from 'node:child_process';
import { existsSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const __filename = fileURLToPath(import.meta.url);
const __dirname = path.dirname(__filename);

const defaultOptions = {
  sshTarget: 'ansible@blackthorn-prod-fileserver.bt.internal',
  remoteDirectory: '/var/www/patch.blackthorn-daoc.com',
  localExePath: path.resolve(__dirname, '../src-tauri/target/release/BlackthornLauncher.exe'),
  tauriConfigPath: path.resolve(__dirname, '../src-tauri/tauri.conf.json'),
};

function parseArgs(argv) {
  const options = { ...defaultOptions };

  for (let index = 0; index < argv.length; index += 1) {
    const arg = argv[index];

    if (arg === '--help' || arg === '-h') {
      printHelp();
      process.exit(0);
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
      case 'ssh-target':
        options.sshTarget = value;
        break;
      case 'remote-directory':
        options.remoteDirectory = value;
        break;
      case 'local-exe-path':
        options.localExePath = path.resolve(process.cwd(), value);
        break;
      case 'tauri-config-path':
        options.tauriConfigPath = path.resolve(process.cwd(), value);
        break;
      default:
        throw new Error(`Unknown argument: ${arg}`);
    }

    index += 1;
  }

  return options;
}

function printHelp() {
  console.log(`Usage: node ./scripts/publish-launcher-to-prod.mjs [options]

Options:
  --ssh-target <target>           SSH target. Default: ${defaultOptions.sshTarget}
  --remote-directory <path>       Remote patch directory. Default: ${defaultOptions.remoteDirectory}
  --local-exe-path <path>         Local launcher exe path.
  --tauri-config-path <path>      Tauri config path.
  --help                          Show this help text.
`);
}

function shellQuote(value) {
  return `'${String(value).replace(/'/g, `'"'"'`)}'`;
}

function runCommand(command, args, { captureStdout = false } = {}) {
  const result = spawnSync(command, args, {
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

function readJson(filePath) {
  return JSON.parse(readFileSync(filePath, 'utf8'));
}

function writeJson(filePath, value) {
  writeFileSync(filePath, `${JSON.stringify(value, null, 2)}\n`, 'utf8');
}

function setVersionProperty(value, version) {
  if (value === null || typeof value !== 'object' || Array.isArray(value)) {
    throw new Error('launcher.json must contain a JSON object at the root.');
  }

  return {
    ...value,
    version,
    newVersion: version
  };
}

function main() {
  const options = parseArgs(process.argv.slice(2));

  if (!existsSync(options.localExePath)) {
    throw new Error(`Launcher executable not found at '${options.localExePath}'. Build it first.`);
  }

  if (!existsSync(options.tauriConfigPath)) {
    throw new Error(`Tauri config not found at '${options.tauriConfigPath}'.`);
  }

  const tauriConfig = readJson(options.tauriConfigPath);
  const version = String(tauriConfig.version || '').trim();

  if (!version) {
    throw new Error(`No version field was found in '${options.tauriConfigPath}'.`);
  }

  const sshOptions = ['-o', 'StrictHostKeyChecking=accept-new', '-o', 'LogLevel=ERROR'];
  const sshTtyOptions = [...sshOptions, '-tt'];
  const remoteExePath = path.posix.join(options.remoteDirectory, 'BlackthornLauncher.exe');
  const remoteLauncherJsonPath = path.posix.join(options.remoteDirectory, 'launcher.json');

  console.log('Resolving remote home directory...');
  const remoteHome = runCommand('ssh', [...sshOptions, options.sshTarget, 'printf %s "$HOME"'], { captureStdout: true });

  if (!remoteHome.startsWith('/')) {
    throw new Error(`Unexpected remote home directory: ${remoteHome}`);
  }

  console.log('Resolving remote timestamp...');
  const timestamp = runCommand('ssh', [...sshOptions, options.sshTarget, 'date +%s'], { captureStdout: true });

  if (!/^\d+$/.test(timestamp)) {
    throw new Error(`Unexpected timestamp returned by remote host: ${timestamp}`);
  }

  const remoteExeBackupPath = `${remoteExePath}-${timestamp}`;
  const remoteLauncherJsonBackupPath = `${remoteLauncherJsonPath}-${timestamp}`;
  const remoteStagedExePath = path.posix.join(remoteHome, `BlackthornLauncher.exe-${timestamp}.upload`);
  const remoteStagedLauncherJsonPath = path.posix.join(remoteHome, `launcher.json-${timestamp}.upload`);

  const backupBody = `if [ -f ${shellQuote(remoteExePath)} ]; then mv ${shellQuote(remoteExePath)} ${shellQuote(remoteExeBackupPath)}; fi; if [ -f ${shellQuote(remoteLauncherJsonPath)} ]; then mv ${shellQuote(remoteLauncherJsonPath)} ${shellQuote(remoteLauncherJsonBackupPath)}; fi`;

  console.log('Backing up remote files...');
  runCommand('ssh', [...sshTtyOptions, options.sshTarget, `sudo sh -lc ${shellQuote(backupBody)}`]);

  const launcherJsonExistsBody = `if [ -f ${shellQuote(remoteLauncherJsonBackupPath)} ]; then printf yes; else printf no; fi`;
  const launcherJsonBackupExists = runCommand('ssh', [...sshTtyOptions, options.sshTarget, `sudo sh -lc ${shellQuote(launcherJsonExistsBody)}`], { captureStdout: true });

  let launcherJsonObject;
  if (launcherJsonBackupExists === 'yes') {
    console.log('Reading existing launcher.json backup...');
    const remoteLauncherJsonContent = runCommand('ssh', [...sshTtyOptions, options.sshTarget, `sudo cat ${shellQuote(remoteLauncherJsonBackupPath)}`], { captureStdout: true });
    launcherJsonObject = setVersionProperty(JSON.parse(remoteLauncherJsonContent), version);
  } else {
    launcherJsonObject = { version };
  }

  const tempLauncherJsonPath = path.join(os.tmpdir(), `launcher-${process.pid}-${Date.now()}.json`);

  try {
    writeJson(tempLauncherJsonPath, launcherJsonObject);

    console.log('Uploading staged files...');
    runCommand('scp', [...sshOptions, options.localExePath, `${options.sshTarget}:${remoteStagedExePath}`]);
    runCommand('scp', [...sshOptions, tempLauncherJsonPath, `${options.sshTarget}:${remoteStagedLauncherJsonPath}`]);

    const installBody = `mv ${shellQuote(remoteStagedExePath)} ${shellQuote(remoteExePath)} && chmod 0644 ${shellQuote(remoteExePath)} && mv ${shellQuote(remoteStagedLauncherJsonPath)} ${shellQuote(remoteLauncherJsonPath)} && chmod 0644 ${shellQuote(remoteLauncherJsonPath)}`;

    console.log('Installing files into the patch directory...');
    runCommand('ssh', [...sshTtyOptions, options.sshTarget, `sudo sh -lc ${shellQuote(installBody)}`]);
  } finally {
    rmSync(tempLauncherJsonPath, { force: true });
  }

  console.log(`Deployed launcher version ${version} to ${options.sshTarget}.`);
  console.log(`Executable path: ${remoteExePath}`);
  console.log(`Executable backup: ${remoteExeBackupPath}`);

  if (launcherJsonBackupExists === 'yes') {
    console.log(`launcher.json backup: ${remoteLauncherJsonBackupPath}`);
  } else {
    console.log(`launcher.json did not exist remotely; created a new file with version ${version}.`);
  }
}

try {
  main();
} catch (error) {
  console.error(error instanceof Error ? error.message : String(error));
  process.exitCode = 1;
}
