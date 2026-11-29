import assert from "node:assert/strict";
import { EventEmitter } from "node:events";
import { mkdtemp, mkdir, readFile, stat, writeFile } from "node:fs/promises";
import os from "node:os";
import path from "node:path";
import { PassThrough } from "node:stream";
import test from "node:test";
import { GROUP_WINDOW_SIZE } from "../../src/btui/group/windowSize.ts";
import { SEQUENCES_WINDOW_SIZE } from "../../src/btui/macros/windowSize.ts";
import {
  createLauncherServiceContext,
  createLauncherServiceHandlers,
} from "../integration.ts";
import {
  buildCefHostCommand,
  buildCefNameplateCommand,
  buildCefProfileIniCommand,
  buildCefViewportCommand,
  BTUI_CEF_PROTOCOL_VERSION,
  BTUI_CEF_REGISTRY_VERSION,
  cefCacheRoot,
  cefRuntimeTarget,
  cefWindowCommandForRoute,
  createCefSessionPaths,
  validateCefRuntimeManifest,
} from "./cef-coordinator.ts";

import {
  ConfigStore,
  defaultLauncherConfig,
  normalizeLauncherConfig,
  resolveLauncherConfigPath,
} from "./config.ts";
import {
  buildDaocArguments,
  GameLauncher,
  redactDaocArguments,
  resolveWineServer,
} from "./game-launcher.ts";
import {
  downloadFile,
  extractZipSecurely,
  sha256Text,
  validateArchiveEntries,
} from "./files.ts";
import {
  checkLinuxWineSetup,
  getLinuxRuntimeStatus,
  resolveLinuxGameRunner,
} from "./platform-runtime.ts";
import {
  findDaocProcess,
  findGameProcesses,
  isCamelotRunning,
  processParsers,
  resolveWindowsPowerShellPath,
  resolveWindowsTasklistPath,
} from "./processes.ts";

test("launcher CEF contract matches the native protocol header", async () => {
  const header = await readFile(
    new URL(
      "../../native/btui-ingame/include/btui/protocol.h",
      import.meta.url,
    ),
    "utf8",
  );
  const constant = (name: string): number => {
    const match = header.match(
      new RegExp(`constexpr\\s+std::uint32_t\\s+${name}\\s*=\\s*(\\d+)\\s*;`),
    );
    assert.ok(match, `Missing native protocol constant ${name}`);
    return Number(match[1]);
  };
  assert.equal(BTUI_CEF_PROTOCOL_VERSION, constant("kVersion"));
  assert.equal(BTUI_CEF_REGISTRY_VERSION, constant("kRegistryVersion"));
});

test("Windows process inspection does not depend on PATH", () => {
  assert.equal(
    resolveWindowsTasklistPath({ SystemRoot: "C:\\Windows", PATH: "" }),
    "C:\\Windows\\System32\\tasklist.exe",
  );
  assert.equal(
    resolveWindowsTasklistPath({ windir: "D:\\Windows", PATH: "" }),
    "D:\\Windows\\System32\\tasklist.exe",
  );
});

test("Windows PowerShell resolution does not depend on PATH", () => {
  assert.equal(
    resolveWindowsPowerShellPath({ SystemRoot: "C:\\Windows", PATH: "" }),
    "C:\\Windows\\System32\\WindowsPowerShell\\v1.0\\powershell.exe",
  );
  assert.equal(
    resolveWindowsPowerShellPath({ windir: "D:\\Windows", PATH: "" }),
    "D:\\Windows\\System32\\WindowsPowerShell\\v1.0\\powershell.exe",
  );
});

test("Linux runtime reports display and selects runner in priority order", async () => {
  const available = new Set(["umu-run", "wine"]);
  const processes = {
    commandExists: async (command: string) => available.has(command),
  };
  const status = await getLinuxRuntimeStatus(processes, "linux", {
    DISPLAY: ":0",
    WAYLAND_DISPLAY: "wayland-0",
  });
  assert.deepEqual(status, {
    isLinux: true,
    displayServer: "wayland",
    x11Available: true,
    waylandDetected: true,
    wineAvailable: true,
    selectedGameRunner: "wine",
  });
  assert.equal(
    (await getLinuxRuntimeStatus(processes, "linux", {}, "/opt/wine/bin/wine"))
      .selectedGameRunner,
    "/opt/wine/bin/wine",
  );
  assert.equal(await resolveLinuxGameRunner(processes, {}), "wine");
  assert.equal(
    await resolveLinuxGameRunner(processes, {
      BT_LAUNCHER_WINE_BINARY: " custom-wine ",
    }),
    "custom-wine",
  );
});

test("Linux Wine preflight validates executable, prefix, runtime and game path", async () => {
  const root = await mkdtemp(path.join(os.tmpdir(), "bt-wine-check-"));
  const prefix = path.join(root, "prefix");
  const game = path.join(root, "game");
  await mkdir(prefix);
  await mkdir(game);
  await writeFile(
    path.join(prefix, "system.reg"),
    "WINE REGISTRY Version 2\n#arch=win32\n",
  );
  await writeFile(path.join(game, "camelot.exe"), "game");
  await Promise.all([
    writeFile(path.join(game, "game1127.dll"), "game"),
    writeFile(path.join(game, "libxml2.dll"), "xml"),
    writeFile(path.join(game, "mss32.dll"), "sound"),
  ]);
  const calls: Array<{
    command: string;
    args: readonly string[];
    env?: NodeJS.ProcessEnv;
  }> = [];
  const result = await checkLinuxWineSetup({
    platform: "linux",
    environment: { HOME: root, PATH: "/usr/bin" },
    wineExecutable: "/opt/wine/bin/wine",
    winePrefix: prefix,
    gamePath: game,
    processes: {
      commandExists: async (command) => command === "/opt/wine/bin/wine",
      run: async (command, args, options) => {
        calls.push({ command, args, env: options?.env });
        return args.includes("--version")
          ? { stdout: "wine-10.0\n", stderr: "", exitCode: 0 }
          : { stdout: "", stderr: "", exitCode: 0 };
      },
    },
  });
  assert.equal(result.ready, true);
  assert.equal(result.prefixArchitecture, "win32");
  assert.equal(
    result.checks.every((check) => check.status === "pass"),
    true,
  );
  assert.equal(calls.at(-1)?.env?.WINEPREFIX, prefix);
  assert.equal(calls.at(-1)?.env?.WINEDEBUG, "-all");
});

test("Linux Wine preflight reports missing Wine without attempting runtime", async () => {
  let runs = 0;
  const result = await checkLinuxWineSetup({
    platform: "linux",
    environment: { HOME: "/home/test" },
    processes: {
      commandExists: async () => false,
      run: async () => {
        runs++;
        return { stdout: "", stderr: "", exitCode: 1 };
      },
    },
  });
  assert.equal(result.ready, false);
  assert.equal(runs, 0);
  assert.equal(result.checks[0].status, "fail");
});

test("process parsers and matching handle launcher process names", () => {
  const linux = processParsers.parsePs(
    " 42 /wine/game1127.dll game1127.dll host 10300\n 77 camelot.bin camelot.bin",
  );
  assert.equal(findDaocProcess(linux)?.pid, 42);
  assert.equal(isCamelotRunning(linux), true);
  const windows = processParsers.parseTasklistCsv(
    '"camelot.exe","123","Console","1","10,000 K"',
  );
  assert.equal(windows[0].pid, 123);
  assert.equal(
    findDaocProcess(
      [
        { pid: 5, name: "umu-run", commandLine: "umu-run /game/game1127.dll" },
        { pid: 42, name: "wine-preloader", commandLine: "wine game1127.dll" },
      ],
      new Set([5]),
    )?.pid,
    42,
  );
  assert.deepEqual(
    findGameProcesses([
      { pid: 5, name: "umu-run", commandLine: "umu-run /game/game1127.dll" },
      { pid: 42, name: "game1127.dll" },
      { pid: 77, name: "camelot.bin" },
    ]).map((record) => record.pid),
    [42, 77],
  );
});

test("DAoC argument creation validates port and redacts only the secret", () => {
  const args = buildDaocArguments({
    gamePath: "/game/game1127.dll",
    ip: "127.0.0.1",
    port: 10300,
    account: "user",
    password: "secret",
  });
  assert.deepEqual(args.slice(0, 6), [
    "/game/game1127.dll",
    "127.0.0.1",
    "10300",
    "42",
    "user",
    "secret",
  ]);
  assert.equal(args.length, 6);
  assert.deepEqual(
    buildDaocArguments({
      gamePath: "/game/game1127.dll",
      ip: "127.0.0.1",
      port: 10300,
      account: "user",
      password: "secret",
      character: "Hero",
      realm: "Albion",
    }).slice(-2),
    ["Hero", "Albion"],
  );
  assert.equal(redactDaocArguments(args)[5], "<redacted:6 chars>");
  assert.throws(
    () =>
      buildDaocArguments({
        gamePath: "x",
        ip: "x",
        port: 0,
        account: "x",
        password: "x",
      }),
    /port/,
  );
});

test("Wine server resolution follows plain and configured Wine binaries", () => {
  assert.equal(resolveWineServer("wine"), "wineserver");
  assert.equal(
    resolveWineServer("/opt/wine/bin/wine64"),
    "/opt/wine/bin/wineserver",
  );
  assert.equal(resolveWineServer("umu-run"), undefined);
});

test("generic game launcher delegates Windows to the suspended native adapter", async () => {
  const child = Object.assign(new EventTarget(), {
    pid: 5,
    stdout: null,
    stderr: null,
    once() {},
  });
  const processes = {
    async list() {
      return [{ pid: 42, name: "game1127.dll" }];
    },
    async commandExists() {
      return true;
    },
    async run() {
      return { stdout: "", stderr: "", exitCode: 0 };
    },
    spawn() {
      return child as never;
    },
  };
  const launcher = new GameLauncher(processes, { platform: "win32" });
  await assert.rejects(
    () =>
      launcher.launch({
        gamePath: "C:/game/game1127.dll",
        ip: "1.2.3.4",
        port: 10300,
        account: "account",
        password: "secret",
        character: "Hero",
        realm: "Albion",
      }),
    /suspended-process native adapter/,
  );
});

test("Linux game launch preserves custom-command env and patches the detected PID", async () => {
  let invocation:
    | {
        command: string;
        args: readonly string[];
        options: { env?: NodeJS.ProcessEnv };
      }
    | undefined;
  let patched:
    | {
        pid: number;
        charPatch?: readonly string[];
        buttonPatch?: readonly string[];
        monsterRange?: number;
      }
    | undefined;
  const child = Object.assign(new EventTarget(), {
    pid: 5,
    stdout: null,
    stderr: null,
    once() {},
  });
  const processes = {
    async list() {
      return [{ pid: 42, name: "game1127.dll" }];
    },
    async commandExists() {
      return true;
    },
    async run() {
      return { stdout: "", stderr: "", exitCode: 0 };
    },
    spawn(
      command: string,
      args: readonly string[],
      options: { env?: NodeJS.ProcessEnv },
    ) {
      invocation = { command, args, options };
      return child as never;
    },
  };
  const launcher = new GameLauncher(processes, {
    platform: "linux",
    linuxGamePatcher: {
      async patchGame(pid, patches) {
        patched = { pid, ...patches };
      },
    },
  });
  const result = await launcher.launch({
    gamePath: "/game/game1127.dll",
    ip: "1.2.3.4",
    port: 10300,
    account: "account",
    password: "secret",
    character: "Hero",
    realm: "Albion",
    customCommand: "exec wine custom-wrapper",
    winePrefix: "/prefixes/blackthorn",
    launcherConfigPath: "/config/blackthorn.json",
    clipboardPasteEnabled: false,
    statsPanelScaleEnabled: false,
    charPatch: ["0x10"],
    buttonPatch: ["0x20"],
    monsterRange: 2500,
  });

  assert.equal(invocation?.command, "sh");
  assert.deepEqual(invocation?.args, ["-lc", "exec wine custom-wrapper"]);
  assert.equal(invocation?.options.env?.BT_DAOC_PASSWORD, "secret");
  assert.equal(invocation?.options.env?.WINEPREFIX, "/prefixes/blackthorn");
  assert.equal(
    invocation?.options.env?.BTUI_LAUNCHER_CONFIG_PATH,
    "/config/blackthorn.json",
  );
  assert.equal(invocation?.options.env?.BTUI_CLIPBOARD_PASTE_ENABLED, "0");
  assert.equal((await result.game).pid, 42);
  assert.deepEqual(patched, {
    pid: 42,
    charPatch: ["0x10"],
    buttonPatch: ["0x20"],
    monsterRange: 2500,
  });
});

test("Linux game launch reports an early Wine exit with stderr", async () => {
  const commands: Array<{ command: string; args: readonly string[] }> = [];
  let launchEnvironment: NodeJS.ProcessEnv | undefined;
  const stderr = new PassThrough();
  const child = Object.assign(new EventEmitter(), {
    pid: 91,
    stdout: null,
    stderr,
    exitCode: null as number | null,
    killed: false,
    kill() {
      this.killed = true;
      return true;
    },
  });
  const processes = {
    async list() {
      return [];
    },
    async commandExists() {
      return true;
    },
    async run(command: string, args: readonly string[]) {
      commands.push({ command, args });
      return { stdout: "", stderr: "", exitCode: 0 };
    },
    spawn(
      _command: string,
      _args: readonly string[],
      options: { env?: NodeJS.ProcessEnv },
    ) {
      launchEnvironment = options.env;
      queueMicrotask(() => {
        stderr.write("wine: missing 32-bit runtime");
        child.exitCode = 53;
        child.emit("exit", 53, null);
      });
      return child as never;
    },
  };
  const launcher = new GameLauncher(processes, {
    platform: "linux",
    detectionTimeoutMs: 5_000,
  });
  const result = await launcher.launch({
    gamePath: "/game/game1127.dll",
    ip: "1.2.3.4",
    port: 10300,
    account: "account",
    password: "secret",
    linuxLauncherHelper: "/runtime/btui_game_launcher.exe",
    charPatch: ["0x10"],
    buttonPatch: ["0x20"],
    monsterRange: 2500,
    disableRuntimePatches: true,
  });
  await assert.rejects(result.game, /exit code 53.*missing 32-bit runtime/);
  assert.equal(launchEnvironment?.BT_LAUNCHER_DISABLE_RUNTIME_PATCHES, "1");
  assert.equal(launchEnvironment?.BT_LAUNCHER_MONSTER_RANGE, "2500");
  assert.equal(launchEnvironment?.BT_LAUNCHER_CHAR_PATCHES, "0x10");
  assert.equal(launchEnvironment?.BT_LAUNCHER_BUTTON_PATCHES, "0x20");
  assert.deepEqual(commands.slice(0, 2), [
    { command: "wineserver", args: ["-k"] },
    { command: "wineserver", args: ["-w"] },
  ]);
});

test("config normalization supplies Rust-compatible defaults and saves atomically", async () => {
  assert.equal(defaultLauncherConfig.gamePath, "");
  const directory = await mkdtemp(path.join(os.tmpdir(), "bt-config-"));
  const store = new ConfigStore(path.join(directory, "nested", "config.json"));
  const config = normalizeLauncherConfig({
    gamePath: "C:/DAoC/game1127.dll",
    devOptions: {},
    loginOptions: {},
    keyBindings: { good: "F1", bad: 4 },
    uiOptions: { iconVersion: "new" },
  });
  assert.equal(config.uiOptions.iconVersion, "new");
  assert.equal(config.uiOptions.disableMapPatching, false);
  assert.equal(config.uiOptions.nameplateDistancePatch.playerRange, 1550);
  assert.equal(
    normalizeLauncherConfig({
      uiOptions: {
        nameplateDistancePatch: { playerRange: 1200, monsterRange: 1200 },
      },
    }).uiOptions.nameplateDistancePatch.playerRange,
    1550,
  );
  assert.equal(config.uiOptions.clipboardPasteEnabled, true);
  assert.equal(config.uiOptions.statsPanelScaleEnabled, true);
  assert.equal(config.uiOptions.legacyIconsEnabled, false);
  assert.equal(config.uiOptions.itemTooltipsEnabled, true);
  assert.deepEqual(config.uiOptions.btuiDisplayMode, { mode: "inGame" });
  assert.deepEqual(config.keyBindings, { good: "F1" });
  await store.save(config);
  assert.equal((await store.load()).gamePath, "C:/DAoC/game1127.dll");
  assert.match(await readFile(store.file, "utf8"), /"gamePath"/);
});

test("config initialization creates a missing clean-profile directory", async () => {
  const directory = await mkdtemp(path.join(os.tmpdir(), "bt-clean-config-"));
  const configDirectory = path.join(directory, ".config", "bt-launcher");
  const context = await createLauncherServiceContext({
    executableDirectory: path.join(directory, "appimage"),
    platform: "linux",
    environment: { XDG_CONFIG_HOME: path.join(directory, ".config") },
  });

  assert.equal((await stat(configDirectory)).isDirectory(), true);
  assert.equal(
    await readFile(context.config.file, "utf8").catch(() => "missing"),
    "missing",
  );
});

test("config migration copies legacy com.blackthorn config to bt-launcher", async () => {
  const directory = await mkdtemp(path.join(os.tmpdir(), "bt-migration-"));
  const xdgConfig = path.join(directory, ".config");
  const legacyDir = path.join(xdgConfig, "com.blackthorn");
  const newDir = path.join(xdgConfig, "bt-launcher");
  await mkdir(legacyDir, { recursive: true });
  await writeFile(
    path.join(legacyDir, "config.json"),
    '{"gamePath":"C:/DAoC/game.dll"}',
  );
  const context = await createLauncherServiceContext({
    executableDirectory: path.join(directory, "appimage"),
    platform: "linux",
    environment: { XDG_CONFIG_HOME: xdgConfig },
  });
  assert.equal(context.config.file, path.join(newDir, "config.json"));
  assert.match(await readFile(context.config.file, "utf8"), /"gamePath"/);
});

test("the deprecated companion settings fall back to in-game and are dropped", () => {
  const config = normalizeLauncherConfig({
    uiOptions: {
      btuiWindowMode: "companion",
      btuiPresentation: { mode: "companion" },
    },
  });
  assert.deepEqual(config.uiOptions.btuiDisplayMode, { mode: "inGame" });
  assert.equal(
    Object.hasOwn(config.uiOptions, "btuiWindowMode"),
    false,
    "the legacy window mode must not be written back",
  );
  assert.equal(
    Object.hasOwn(config.uiOptions, "btuiPresentation"),
    false,
    "the deprecated presentation key must not be written back",
  );
});

test("deprecated launcher weather sound settings are dropped", () => {
  const config = normalizeLauncherConfig({
    uiOptions: {
      weatherSound: {
        master: 0.1,
        rain: 0.2,
        roof: 0.3,
        wind: 0.4,
        thunder: 0.5,
      },
    },
  });
  assert.equal(
    Object.hasOwn(config.uiOptions, "weatherSound"),
    false,
    "the removed launcher sound settings must not be written back",
  );
});

test("companion mode is kept when it is set through the current key", () => {
  const config = normalizeLauncherConfig({
    uiOptions: {
      btuiWindowMode: "companion",
      btuiDisplayMode: { mode: "companion" },
    },
  });
  assert.deepEqual(config.uiOptions.btuiDisplayMode, { mode: "companion" });
});

test("config normalization keeps renderer-owned settings the launcher never reads", async () => {
  const directory = await mkdtemp(path.join(os.tmpdir(), "bt-config-ui-"));
  const store = new ConfigStore(path.join(directory, "config.json"));
  const statusEffectWindows = {
    positive: { orientation: "vertical", maxColumns: 4, scale: 1.25 },
  };
  await store.save(
    normalizeLauncherConfig({
      uiOptions: {
        iconVersion: "sideways",
        clipboardPasteEnabled: false,
        itemTooltipsEnabled: false,
        statusEffectWindows,
        btuiAutoOpenWindows: { map: false },
      },
      lastPatchVersion: "1.2.3",
    }),
  );

  const reloaded = await store.load();
  assert.deepEqual(reloaded.uiOptions.statusEffectWindows, statusEffectWindows);
  assert.deepEqual(reloaded.uiOptions.btuiAutoOpenWindows, { map: false });
  assert.equal(reloaded.lastPatchVersion, "1.2.3");
  assert.equal(reloaded.uiOptions.clipboardPasteEnabled, false);
  assert.equal(reloaded.uiOptions.itemTooltipsEnabled, false);
  // Fields the launcher does validate are still its own, however they arrived.
  assert.equal(reloaded.uiOptions.iconVersion, undefined);
});

test("config normalization persists a validated companion display preference", () => {
  const config = normalizeLauncherConfig({
    uiOptions: {
      btuiDisplayMode: {
        mode: "companion",
        display: {
          id: 42,
          label: "DELL U2720Q",
          bounds: { x: -2560, y: -240, width: 2560, height: 1440 },
        },
      },
    },
  });
  assert.deepEqual(config.uiOptions.btuiDisplayMode, {
    mode: "companion",
    display: {
      id: 42,
      label: "DELL U2720Q",
      bounds: { x: -2560, y: -240, width: 2560, height: 1440 },
    },
  });
});

test("Linux config path preserves existing portable config before migrating to XDG", async () => {
  const directory = await mkdtemp(path.join(os.tmpdir(), "bt-path-"));
  const executableDirectory = path.join(directory, "app");
  await mkdir(executableDirectory);
  await writeFile(path.join(executableDirectory, "config.json"), "{}");
  assert.equal(
    await resolveLauncherConfigPath({
      executableDirectory,
      platform: "linux",
      environment: { XDG_CONFIG_HOME: path.join(directory, "xdg") },
    }),
    path.join(executableDirectory, "config.json"),
  );
});

test("CEF cache paths use native per-user data directories", () => {
  assert.equal(
    cefCacheRoot({ LOCALAPPDATA: "C:/Users/test/AppData/Local" }, "win32"),
    path.join("C:/Users/test/AppData/Local", "Blackthorn", "btui-cef"),
  );
  assert.equal(
    cefCacheRoot({ XDG_DATA_HOME: "/data" }, "linux"),
    path.join("/data", "blackthorn", "btui-cef"),
  );
  assert.equal(
    cefCacheRoot({ HOME: "/home/test" }, "linux"),
    path.join("/home/test", ".local", "share", "blackthorn", "btui-cef"),
  );
  assert.throws(() => cefCacheRoot({}, "linux"), /XDG_DATA_HOME and HOME/);
});

test("CEF runtime selection uses isolated ephemeral session paths", () => {
  assert.equal(cefRuntimeTarget("win32", "x64"), "windows-x86");
  assert.equal(cefRuntimeTarget("linux", "x64"), "linux-x64");
  const windowsSession = createCefSessionPaths({
    platform: "win32",
    runtime: "C:\\runtime",
    sessionId: "12345678-abcd",
  });
  assert.equal(
    windowsSession.nativeRegistry,
    path.join("C:\\runtime", "sessions", "12345678-abcd", "btui-mvp.registry"),
  );
  assert.equal(windowsSession.bridgeRegistry, windowsSession.nativeRegistry);
  assert.equal(windowsSession.ephemeral, true);
  const session = createCefSessionPaths({
    platform: "linux",
    runtime: "/data/runtime",
    sessionId: "12345678-abcd",
    environment: { HOME: "/home/test" },
    winePrefix: "/prefixes/blackthorn",
  });
  assert.equal(
    session.nativeRegistry,
    path.join(
      "/prefixes/blackthorn/drive_c/users/Public/Blackthorn/btui",
      "12345678-abcd/btui-mvp.registry",
    ),
  );
  assert.equal(
    session.bridgeRegistry,
    "C:\\users\\Public\\Blackthorn\\btui\\12345678-abcd\\btui-mvp.registry",
  );
  assert.equal(session.ephemeral, true);
  const host = buildCefHostCommand({
    runtime: "/data/runtime",
    target: "linux-x64",
    session,
    token: "token",
    manifest: {
      version: 1,
      windows: [
        { key: "map", path: "/btui/map", width: 10, height: 10, x: 1, y: 2 },
      ],
    },
  });
  assert.equal(host.command, "/data/runtime/btui_cef_host");
  assert.ok(host.args.includes(`--registry=${session.nativeRegistry}`));
  assert.ok(host.args.includes(`--bridge-surface-root=${session.bridgeRoot}`));
  assert.deepEqual(
    buildCefNameplateCommand({
      runtime: "/data/runtime",
      target: "linux-x64",
      session,
      monsterRange: 2500,
    }).args,
    [session.nativeRegistry, "@nameplates", "2500"],
  );
  assert.deepEqual(
    buildCefProfileIniCommand({
      runtime: "/data/runtime",
      target: "linux-x64",
      session,
      operation: "reload",
      characterName: "Hero",
    }).args,
    [session.nativeRegistry, "@profile", "reload", "Hero"],
  );
  assert.deepEqual(
    buildCefViewportCommand({
      runtime: "/data/runtime",
      target: "linux-x64",
      session,
    }).args,
    [session.nativeRegistry, "@viewport", "get"],
  );
  assert.throws(
    () =>
      buildCefNameplateCommand({
        runtime: "/data/runtime",
        target: "linux-x64",
        session,
        monsterRange: 5000,
      }),
    /between 1200 and 4000/,
  );
});

test("CEF manifests and command specs retain the native host protocol", () => {
  const manifest = {
    version: 1,
    windows: [
      { key: "map", path: "/btui/map", width: 976, height: 641, x: 20, y: 20 },
      {
        key: "inventory",
        path: "/btui/inventory",
        width: 600,
        height: 790,
        x: 40,
        y: 40,
      },
    ],
  };
  const host = buildCefHostCommand({
    runtime: "C:/runtime",
    token: "token",
    manifest,
    uiOrigin: "http://localhost:1420/",
    realtimeRelay: {
      url: "http://127.0.0.1:43123",
      commandUrl: "http://127.0.0.1:43124",
      token: "relay-token",
    },
  });
  const hostUrl = new URL(
    host.args.find((arg) => arg.startsWith("--window="))!.split("|")[1],
  );
  assert.equal(hostUrl.pathname, "/btui/map");
  assert.equal(hostUrl.searchParams.get("btuiHost"), "cef");
  assert.equal(hostUrl.searchParams.get("btuiController"), "launcher");
  assert.equal(
    hostUrl.searchParams.get("btuiRelayUrl"),
    "http://127.0.0.1:43123",
  );
  assert.equal(
    hostUrl.searchParams.get("btuiRelayCommandUrl"),
    "http://127.0.0.1:43124",
  );
  assert.equal(hostUrl.searchParams.get("btuiRelayToken"), "relay-token");
  assert.equal(hostUrl.searchParams.get("btuiSurfaceKey"), "map");
  const selectedHost = buildCefHostCommand({
    runtime: "C:/runtime",
    token: "token",
    manifest,
    preloadWindowKeys: ["inventory"],
  });
  assert.equal(
    selectedHost.args.filter((arg) => arg.startsWith("--window=")).length,
    1,
  );
  assert.match(
    selectedHost.args.find((arg) => arg.startsWith("--window="))!,
    /^--window=inventory\|/,
  );
  assert.equal(
    cefWindowCommandForRoute({
      runtime: "C:/runtime",
      manifest,
      routePath: "/btui/map",
      forceShow: true,
    }).args.at(-1),
    "show",
  );
  assert.throws(
    () =>
      validateCefRuntimeManifest({
        version: "../bad",
        archiveUrl: "http://bad",
        sha256: "x",
      }),
    /version/,
  );
  assert.throws(
    () =>
      validateCefRuntimeManifest(
        {
          version: "1.0.8",
          platform: "linux",
          architecture: "x64",
          protocolVersion: 4,
          registryVersion: 5,
          archiveUrl: "https://example.test/cef.zip",
          sha256: "a".repeat(64),
        },
        "linux-x64",
      ),
    /CEF runtime 1\.0\.8 \(linux\/x64\).*targets linux-x64.*requires protocol 4 and registry 7; received protocol 4 and registry 5/,
  );
});

test("archive entry validation blocks traversal and downloads verify SHA-256", async () => {
  assert.doesNotThrow(() =>
    validateArchiveEntries(["runtime/file.dll", "locales/en-US.pak"]),
  );
  assert.throws(() => validateArchiveEntries(["../escape.dll"]), /unsafe/);
  const directory = await mkdtemp(path.join(os.tmpdir(), "bt-download-"));
  const destination = path.join(directory, "payload.bin");
  const body = "blackthorn";
  await downloadFile({
    url: "https://example.test/payload.bin",
    destination,
    expectedSha256: sha256Text(body),
    fetch: async () =>
      new Response(body, {
        status: 200,
        headers: { "content-length": String(body.length) },
      }),
  });
  assert.equal(await readFile(destination, "utf8"), body);
});

test("ZIP extraction normalizes Windows separators on Linux", async () => {
  const directory = await mkdtemp(path.join(os.tmpdir(), "bt-win-zip-"));
  const archive = path.join(directory, "windows-paths.zip");
  const destination = path.join(directory, "extracted");
  await writeFile(
    archive,
    Buffer.from(
      "UEsDBBQAAAAIAI+N/lyMMSsjBgAAAAQAAAAvAAAARWxlY3Ryb25pYyBBcnRzXERhcmsgQWdlIG9mIENhbWVsb3RcY2FtZWxvdC5leGVLT8xNBQBQSwECFAAUAAAACACPjf5cjDErIwYAAAAEAAAALwAAAAAAAAAAAAAAAAAAAAAARWxlY3Ryb25pYyBBcnRzXERhcmsgQWdlIG9mIENhbWVsb3RcY2FtZWxvdC5leGVQSwUGAAAAAAEAAQBdAAAAUwAAAAAA",
      "base64",
    ),
  );
  await extractZipSecurely(archive, destination);
  assert.equal(
    await readFile(
      path.join(
        destination,
        "Electronic Arts",
        "Dark Age of Camelot",
        "camelot.exe",
      ),
      "utf8",
    ),
    "game",
  );
});

test("ZIP extraction reports the failing entry and destination", async () => {
  const directory = await mkdtemp(path.join(os.tmpdir(), "bt-zip-error-"));
  const archive = path.join(directory, "windows-paths.zip");
  const destination = path.join(directory, "extracted");
  await writeFile(
    archive,
    Buffer.from(
      "UEsDBBQAAAAIAI+N/lyMMSsjBgAAAAQAAAAvAAAARWxlY3Ryb25pYyBBcnRzXERhcmsgQWdlIG9mIENhbWVsb3RcY2FtZWxvdC5leGVLT8xNBQBQSwECFAAUAAAACACPjf5cjDErIwYAAAAEAAAALwAAAAAAAAAAAAAAAAAAAAAARWxlY3Ryb25pYyBBcnRzXERhcmsgQWdlIG9mIENhbWVsb3RcY2FtZWxvdC5leGVQSwUGAAAAAAEAAQBdAAAAUwAAAAAA",
      "base64",
    ),
  );
  await mkdir(destination, { recursive: true });
  await writeFile(path.join(destination, "Electronic Arts"), "x");

  await assert.rejects(
    extractZipSecurely(archive, destination),
    (error: unknown) => {
      assert(error instanceof Error);
      assert.match(
        error.message,
        /Failed to extract ZIP archive entry 'Electronic Arts\/Dark Age of Camelot\/camelot\.exe'/,
      );
      assert.match(error.message, /extracted/);
      return true;
    },
  );
});

test("integration context exposes shell-neutral handlers", async () => {
  const directory = await mkdtemp(path.join(os.tmpdir(), "bt-context-"));
  const processes = {
    list: async () => [{ pid: 55, name: "camelot.exe" }],
    commandExists: async () => false,
    run: async () => ({ stdout: "", stderr: "", exitCode: 0 }),
    spawn: () => {
      throw new Error("not used");
    },
  };
  const context = await createLauncherServiceContext({
    executableDirectory: directory,
    platform: "win32",
    environment: {},
    processes,
  });
  const handlers = createLauncherServiceHandlers(context);
  handlers.setToken("secret");
  handlers.setActiveWindows(["Map", "Map", "Craft"]);
  assert.equal(handlers.getToken(), "secret");
  assert.deepEqual(handlers.getActiveWindows(), ["Map", "Craft"]);
  assert.equal(await handlers.isCamelotExeRunning(), true);
  assert.equal(
    handlers.getLauncherConfigPath(),
    path.join(directory, "config.json"),
  );
  await handlers.saveFloatingUiPosition(10, 20);
  assert.deepEqual((await handlers.getConfig()).uiOptions.floatingUiPosition, {
    x: 10,
    y: 20,
  });
  await handlers.resetFloatingUiPosition();
  assert.equal((await handlers.getConfig()).uiOptions.floatingUiPosition, null);
  await handlers.setIconVersion("new");
  assert.equal((await handlers.getConfig()).uiOptions.iconVersion, "new");
  context.zones.loadText(
    "[region1]\nzone0_number=7\nzone0_offsetx=1\nzone0_offsety=2\nzone0_width=3\nzone0_height=4",
  );
  assert.equal(handlers.getZoneBounds(7)?.width, 3);
  await assert.rejects(() => handlers.getHwid("x"), /not configured/);
});

test("panel snapshots recover the PID of an already-running DAoC client", async () => {
  const directory = await mkdtemp(path.join(os.tmpdir(), "bt-panels-context-"));
  const appData = path.join(directory, "appdata");
  const iniDirectory = path.join(
    appData,
    "Electronic Arts",
    "Dark Age of Camelot",
    "Blackthorn",
  );
  await mkdir(iniDirectory, { recursive: true });
  await writeFile(
    path.join(iniDirectory, "Hero-5.ini"),
    "[Panels]\nVersion=1\nQuickbar=10,20,1\n[Quickbar]\nHotkey_0=spell\n",
  );
  const context = await createLauncherServiceContext({
    executableDirectory: directory,
    platform: "win32",
    environment: { APPDATA: appData },
    processes: {
      list: async () => [{ pid: 77, name: "game1127.dll" }],
      commandExists: async () => false,
      run: async () => ({ stdout: "", stderr: "", exitCode: 0 }),
      spawn: () => {
        throw new Error("not used");
      },
    },
  });
  const profileRequests: string[] = [];
  const handlers = createLauncherServiceHandlers(context, {
    cefLifecycle: {
      started: true,
      async requestProfileIni(operation: string, characterName: string) {
        profileRequests.push(`${operation}:${characterName}`);
      },
    } as never,
  });
  assert.equal(context.state.daocPid, 0);
  const snapshot = await handlers.snapshotCharacterPanels(
    "Hero",
    undefined,
    undefined,
    "Hero",
  );
  assert.equal(context.state.daocPid, 77);
  assert.equal(snapshot.sourceCharacter, "Hero");
  assert.deepEqual(profileRequests, ["save:Hero"]);

  // The game writes its own UI into whatever name it is asked to save, so a
  // copy only ever saves and reloads the logged-in character.
  await writeFile(
    path.join(iniDirectory, "Scout-5.ini"),
    "[Panels]\nVersion=1\nQuickbar=1,2,1\n[Quickbar]\nHotkey_0=scout\n",
  );
  await writeFile(
    path.join(iniDirectory, "Mage-5.ini"),
    "[Panels]\nVersion=1\n[Quickbar]\nHotkey_0=mage\n",
  );
  profileRequests.length = 0;
  const toOthers = await handlers.copyIniSettings({
    source: { kind: "character", name: "Scout" },
    sections: ["Panels"],
    targets: ["Mage"],
    liveCharacter: "Hero",
  });
  assert.deepEqual(profileRequests, []);
  assert.equal(toOthers.liveApplied, false);
  assert.match(
    await readFile(path.join(iniDirectory, "Mage-5.ini"), "utf8"),
    /Quickbar=1,2,1\n\[Quickbar\]\nHotkey_0=mage/,
  );

  const fromLive = await handlers.copyIniSettings({
    source: { kind: "character", name: "Hero" },
    sections: ["Panels", "Quickbar"],
    targets: ["Scout", "Mage", "Hero"],
    liveCharacter: "Hero",
  });
  assert.deepEqual(profileRequests, ["save:Hero"]);
  assert.deepEqual(
    fromLive.copied.map((c) => c.name),
    ["Scout", "Mage"],
  );

  profileRequests.length = 0;
  await writeFile(
    path.join(iniDirectory, "Scout-5.ini"),
    "[Panels]\nVersion=1\nQuickbar=1,2,1\n[Quickbar]\nHotkey_0=scout\n",
  );
  const toLive = await handlers.copyIniSettings({
    source: { kind: "character", name: "Scout" },
    sections: ["Panels", "Quickbar"],
    targets: ["Hero"],
    liveCharacter: "Hero",
  });
  assert.deepEqual(profileRequests, [
    "save:Hero",
    "reload:Hero",
    "reload:Hero",
  ]);
  assert.equal(toLive.liveApplied, true);
  // Panels are reloaded live but the client writes its own chat window
  // places back at logout, so they stay guarded; quickbars do not.
  assert.deepEqual(toLive.waitsForLogout, ["Panels"]);
  const undone = await handlers.undoIniCopy(toLive.backupId, "Hero");
  assert.deepEqual(undone, {
    restored: ["Hero"],
    liveCharacter: "Hero",
    liveApplied: true,
  });
  assert.equal(
    await readFile(path.join(iniDirectory, "Hero-5.ini"), "utf8"),
    "[Panels]\nVersion=1\nQuickbar=10,20,1\n[Quickbar]\nHotkey_0=spell\n",
  );
});

test("new-character panel defaults use the live viewport and saved character profile", async () => {
  const directory = await mkdtemp(
    path.join(os.tmpdir(), "bt-panel-default-context-"),
  );
  const appData = path.join(directory, "appdata");
  const gameDirectory = path.join(directory, "game");
  const iniDirectory = path.join(
    appData,
    "Electronic Arts",
    "Dark Age of Camelot",
    "Blackthorn",
  );
  await mkdir(gameDirectory, { recursive: true });
  await mkdir(iniDirectory, { recursive: true });
  await writeFile(
    path.join(gameDirectory, "default.ini"),
    "[Panels-1920x1080]\nVersion=1\nStats=old\n[Quickbar]\nValue=1\n",
  );
  await writeFile(
    path.join(iniDirectory, "Hero-5.ini"),
    "[Panels]\nVersion=1\nStats=new\n[Quickbar]\nValue=2\n",
  );
  const context = await createLauncherServiceContext({
    executableDirectory: directory,
    platform: "win32",
    environment: { APPDATA: appData },
    processes: {
      list: async () => [{ pid: 77, name: "game1127.dll" }],
      commandExists: async () => false,
      run: async () => ({ stdout: "", stderr: "", exitCode: 0 }),
      spawn: () => {
        throw new Error("not used");
      },
    },
  });
  await context.config.save({
    ...defaultLauncherConfig,
    gamePath: gameDirectory,
  });
  const calls: string[] = [];
  const handlers = createLauncherServiceHandlers(context, {
    cefLifecycle: {
      started: true,
      async requestProfileIni(operation: string, characterName: string) {
        calls.push(`${operation}:${characterName}`);
      },
      async getGameViewport() {
        return { width: 1920, height: 1080 };
      },
    } as never,
  });

  const saved = await handlers.saveNewCharacterPanelDefault("Hero");
  assert.equal(saved.customized, true);
  assert.deepEqual(calls, ["save:Hero"]);
  assert.match(
    await readFile(path.join(gameDirectory, "default.ini"), "utf8"),
    /\[Panels-1920x1080\]\nVersion=1\nStats=new/u,
  );
  const restored = await handlers.restoreNewCharacterPanelDefault();
  assert.equal(restored.customized, false);
});

test("CEF fixed surfaces match their pages' dimensions", async () => {
  const manifest = JSON.parse(
    await readFile(
      path.join(
        process.cwd(),
        "src",
        "btui",
        "runtime",
        "cefWindowManifest.json",
      ),
      "utf8",
    ),
  ) as {
    windows: Array<{ key: string; width: number; height: number }>;
  };
  const group = manifest.windows.find((window) => window.key === "group");
  const sequences = manifest.windows.find(
    (window) => window.key === "sequences",
  );

  assert.deepEqual(
    group && { width: group.width, height: group.height },
    GROUP_WINDOW_SIZE,
  );
  assert.deepEqual(
    sequences && { width: sequences.width, height: sequences.height },
    SEQUENCES_WINDOW_SIZE,
  );
});
