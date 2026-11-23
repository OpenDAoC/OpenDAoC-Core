import {
  normalizeGameKeyboard,
  readGameKeyboardFile,
  writeGameKeyboardFile,
  type GameKeyboard,
} from "./services/game-keyboard.ts";
import {
  handleLiveSpecSwap,
  type LiveSpecSwapRequest,
} from "./services/live-spec-swap.ts";
import type { ChildProcess } from "node:child_process";
import { watch } from "node:fs";
import { readFile } from "node:fs/promises";
import path from "node:path";
import { ClientMapImages } from "./services/client-map-images.ts";
import {
  cefWindowCommandForRoute,
  ConfigStore,
  createSystemProcessAdapter,
  findDaocProcess,
  GameLauncher,
  getLinuxRuntimeStatus,
  checkLinuxWineSetup,
  isCamelotRunning,
  resolveLauncherConfigPath,
  RuntimeState,
  type CefWindowManifest,
  type DaocLaunchRequest,
  type Environment,
  type LauncherConfig,
  type Logger,
  type HardwareInventory,
  type HwidHashes,
  type Platform,
  type ProcessAdapter,
  type ProcessRecord,
  ChatLogWatcher,
  ClientBootstrapInstaller,
  ClientOperations,
  LinuxGamePatcher,
  getClientVersion,
  PowerShellFileVersionAdapter,
  type ClientOperationProgress,
  type ClientUpdateMode,
  type LiveClientVerificationProgress,
  type CefLifecycle,
  deriveHwid,
  handleSpecSwapIni,
  atomicWrite,
  characterIniPath,
  copyIniSections,
  deletePanelSnapshot,
  listIniCharacters,
  listIniCopyBackups,
  listPanelSnapshots,
  mergeSections,
  readCopySections,
  resolveIniCopyBackupDirectory,
  undoIniCopy,
  type IniCopySource,
  IniSettingsWatcher,
  addIniGroup,
  decodeShareCode,
  encodeShareCode,
  listIniHistory,
  listSectionNames,
  loadIniGroups,
  readIniHistoryVersion,
  resolveIniGroupsFile,
  resolveIniHistoryDirectory,
  saveIniGroups,
  savePanelSnapshotSections,
  sectionFingerprints,
  getNewCharacterPanelDefaultStatus,
  renamePanelSnapshot,
  resolvePanelSnapshotDirectory,
  resolveSpecSwapDirectory,
  snapshotCharacterPanels,
  restoreNewCharacterPanelDefault,
  saveNewCharacterPanelDefault,
  buildNameplatePatchPlan,
  shouldApplyNameplateForClientState,
  ZoneBoundsCache,
} from "./services/index.ts";

export interface LauncherServiceContext {
  readonly config: ConfigStore;
  readonly state: RuntimeState;
  readonly processes: ProcessAdapter;
  readonly gameLauncher: GameLauncher;
  readonly linuxGamePatcher?: LinuxGamePatcher;
  readonly platform: Platform;
  readonly environment: Environment;
  readonly zones: ZoneBoundsCache;
  readonly chatLog: ChatLogWatcher;
  readonly clientBootstrap?: ClientBootstrapInstaller;
  readonly clientOperations?: ClientOperations;
}

export async function createLauncherServiceContext(options: {
  executableDirectory: string;
  platform?: Platform;
  environment?: Environment;
  processes?: ProcessAdapter;
  logger?: Logger;
  resourcesRoot?: string;
  realmwarXmlDirectory?: string;
  patchBaseUrl?: string;
  fetch?: typeof globalThis.fetch;
}): Promise<LauncherServiceContext> {
  const platform = options.platform ?? process.platform;
  const environment = options.environment ?? process.env;
  const processes =
    options.processes ?? createSystemProcessAdapter(platform, environment);
  const configFile = await resolveLauncherConfigPath({
    executableDirectory: options.executableDirectory,
    platform,
    environment,
  });
  const config = new ConfigStore(configFile);
  await config.ensureDirectory();
  const linuxGamePatcher =
    platform === "linux"
      ? new LinuxGamePatcher({ logger: options.logger })
      : undefined;
  const clientBootstrap = options.resourcesRoot
    ? new ClientBootstrapInstaller(options.resourcesRoot)
    : undefined;
  return {
    config,
    state: new RuntimeState(),
    processes,
    gameLauncher: new GameLauncher(processes, {
      platform,
      environment,
      logger: options.logger,
      linuxGamePatcher,
    }),
    linuxGamePatcher,
    platform,
    environment,
    zones: new ZoneBoundsCache(),
    chatLog: new ChatLogWatcher(),
    clientBootstrap,
    clientOperations: clientBootstrap
      ? new ClientOperations({
          config,
          bootstrap: clientBootstrap,
          processes,
          // Hash caches are launcher-owned metadata; keep them out of the
          // protected game directory so verification never needs elevation.
          cacheDirectory: path.join(
            options.executableDirectory,
            "client-cache",
          ),
          realmwarXmlDirectory: options.realmwarXmlDirectory,
          patchBaseUrl: options.patchBaseUrl,
          fetch: options.fetch,
          platform,
          environment,
        })
      : undefined,
  };
}

export interface CefHandlerOptions {
  runtime: string;
  manifest: CefWindowManifest;
}

/**
 * Shell-neutral handler surface. Electron owns IPC registration, sender
 * validation and process lifetime; this object owns launcher behavior only.
 */
// One bridge/profile writer serves all companion windows. Hold this queue for
// the entire file + native operation, not just individual bridge commands.
let profileIniTransaction: Promise<unknown> = Promise.resolve();
function serializeProfileOperation<Args extends unknown[], Result>(
  operation: (...args: Args) => Promise<Result>,
): (...args: Args) => Promise<Result> {
  return (...args) => {
    const result = profileIniTransaction
      .catch(() => {})
      .then(() => operation(...args));
    profileIniTransaction = result;
    return result;
  };
}

/**
 * Sections the native reload does not put into the live UI. The client keeps
 * its own copy of them and writes it back over the file when the character is
 * saved (logout, quit), so a copy to a logged-in character has to be written
 * again after each of those saves.
 */
const LIVE_RELOAD_KEEPS_OLD = new Set(["panels", "chat", "nameoptions"]);
const GUARD_POLL_MS = 15_000;
const GUARD_MAX_MS = 8 * 60 * 60 * 1000;
const copyGuards = new Map<
  string,
  { sections: Map<string, string>; stop: () => void }
>();

/**
 * Keeps copied sections in a logged-in character's INI until the game exits:
 * each time the client writes the file, sections it put back are copied again.
 * Writing only when a section differs keeps the guard's own writes quiet.
 */
function guardCopiedSections(job: {
  characterName: string;
  iniPath: string;
  sections: Map<string, string>;
  gameRunning: () => Promise<boolean>;
  logger?: Logger;
}): void {
  const key = job.characterName.toLowerCase();
  const previous = copyGuards.get(key);
  previous?.stop();
  // A second copy adds to the first: both were asked for.
  const sections = new Map(previous?.sections ?? []);
  for (const [name, text] of job.sections) sections.set(name, text);
  const file = path.basename(job.iniPath).toLowerCase();
  let stopped = false;
  let debounce: ReturnType<typeof setTimeout> | undefined;
  const check = serializeProfileOperation(async () => {
    if (stopped) return;
    const text = await readFile(job.iniPath, "utf8").catch(() => undefined);
    if (text === undefined) return;
    const updated = mergeSections(text, sections);
    if (updated === text) return;
    await atomicWrite(job.iniPath, updated);
    job.logger?.info("[INI copy] copied settings written again after a save", {
      characterName: job.characterName,
      sections: [...sections.keys()],
    });
  });
  const run = () =>
    void check().catch((error: unknown) =>
      job.logger?.error("[INI copy] guard write failed", {
        characterName: job.characterName,
        error: String(error),
      }),
    );
  // Watch the folder, not the file: the file is replaced on every write.
  const watcher = watch(
    path.dirname(job.iniPath),
    { persistent: false },
    (_event, name) => {
      if (stopped || (name && name.toString().toLowerCase() !== file)) return;
      if (debounce) clearTimeout(debounce);
      debounce = setTimeout(run, 800);
    },
  );
  watcher.on("error", () => stop());
  const startedAt = Date.now();
  const poll = setInterval(() => {
    void job
      .gameRunning()
      .catch(() => true)
      .then((running) => {
        if (!running || Date.now() - startedAt > GUARD_MAX_MS) {
          // The last write at quit may land just before the process is gone.
          run();
          stop();
        }
      });
  }, GUARD_POLL_MS);
  poll.unref?.();
  function stop() {
    if (stopped) return;
    stopped = true;
    if (debounce) clearTimeout(debounce);
    clearInterval(poll);
    watcher.close();
    if (copyGuards.get(key)?.stop === stop) copyGuards.delete(key);
  }
  copyGuards.set(key, { sections, stop });
  job.logger?.info("[INI copy] guarding copied settings until logout", {
    characterName: job.characterName,
    sections: [...sections.keys()],
  });
}

function stopCopyGuard(characterName: string): void {
  copyGuards.get(characterName.toLowerCase())?.stop();
}

export function createLauncherServiceHandlers(
  context: LauncherServiceContext,
  options: {
    cef?: CefHandlerOptions;
    cefLifecycle?: CefLifecycle;
    logger?: Logger;
    hwid?: { hashes: HwidHashes; inventory: () => Promise<HardwareInventory> };
  } = {},
) {
  // Companion windows share these handlers. Derive once per launcher session
  // rather than launching the hardware inventory processes for every window.
  // A failed attempt is evicted so a subsequent request can recover.
  let hwidRequest: { key: string; result: Promise<string> } | undefined;
  const clientMapImages = new ClientMapImages();
  const activeDaocProcessId = async (): Promise<number> => {
    if (context.state.daocPid) return context.state.daocPid;
    const process = findDaocProcess(await context.processes.list());
    if (!process) throw new Error("DAoC process is not running.");
    context.state.daocPid = process.pid;
    context.state.daocActive = true;
    return process.pid;
  };
  // Saving or reloading a logged-in character's INI is asked of the game
  // bridge, which only listens when the game was launched with BTUI inside
  // DAoC. With the companion display (or a game the launcher did not start)
  // the INI on disk is whatever the client wrote at its last logout.
  const liveGameBridge = (action: string): CefLifecycle => {
    if (options.cefLifecycle?.started) return options.cefLifecycle;
    throw new Error(
      `${action} needs BTUI inside DAoC: set General Interface > BTUI location to "Inside DAoC", then relaunch the game from the launcher.`,
    );
  };

  // The character to treat as logged in: only while a game is running, and
  // only a name that could be a character.
  const liveIniCharacter = async (
    name: string | undefined,
  ): Promise<string | undefined> => {
    const value = typeof name === "string" ? name.trim() : "";
    if (!/^[A-Za-z][A-Za-z'-]{0,62}$/u.test(value)) return undefined;
    // Same test as every other live INI operation: the game the launcher
    // tracks, else one found running.
    const running = await activeDaocProcessId().then(
      () => true,
      () => false,
    );
    return running ? value : undefined;
  };

  let iniWatcher: IniSettingsWatcher | undefined;
  const iniPaths = async () => {
    const config = await context.config.load();
    return {
      iniDirectory: resolveSpecSwapDirectory({
        platform: context.platform,
        environment: context.environment,
        winePrefix: config.uiOptions.linuxWinePrefix,
      }),
      snapshotDirectory: resolvePanelSnapshotDirectory(context.config.file),
      historyDirectory: resolveIniHistoryDirectory(context.config.file),
      groupsFile: resolveIniGroupsFile(context.config.file),
      backupDirectory: resolveIniCopyBackupDirectory(context.config.file),
    };
  };

  const handlers = {
    getLinuxRuntimeStatus: async () => {
      const config = await context.config.load();
      return getLinuxRuntimeStatus(
        context.processes,
        context.platform,
        context.environment,
        config.uiOptions.linuxWineExecutable,
      );
    },
    checkLinuxWineSetup: async (overrides?: {
      wineExecutable?: string | null;
      winePrefix?: string | null;
      gamePath?: string | null;
      runWindowsRuntime?: boolean;
    }) => {
      const config = await context.config.load();
      return checkLinuxWineSetup({
        processes: context.processes,
        platform: context.platform,
        environment: context.environment,
        wineExecutable:
          overrides?.wineExecutable ?? config.uiOptions.linuxWineExecutable,
        winePrefix: overrides?.winePrefix ?? config.uiOptions.linuxWinePrefix,
        gamePath: overrides?.gamePath ?? config.gamePath,
        runWindowsRuntime: overrides?.runWindowsRuntime,
      });
    },
    getLauncherConfigPath: () => context.config.file,
    getConfig: () => context.config.load(),
    getClientMapImage: async (zoneId: number) => {
      const config = await context.config.load();
      if (!config.uiOptions.mapSettings?.useClientMapImages) return null;
      return clientMapImages.load(config.gamePath, zoneId);
    },
    setConfig: (value: LauncherConfig) => context.config.save(value),
    setIconVersion: async (version: "old" | "new") => {
      const config = await context.config.load();
      config.uiOptions.iconVersion = version;
      await context.config.save(config);
    },
    saveFloatingUiPosition: async (x: number, y: number) => {
      if (!Number.isFinite(x) || !Number.isFinite(y))
        throw new Error("Floating UI position must be finite.");
      const config = await context.config.load();
      config.uiOptions.floatingUiPosition = { x, y };
      await context.config.save(config);
      return { x, y };
    },
    resetFloatingUiPosition: async () => {
      const config = await context.config.load();
      config.uiOptions.floatingUiPosition = null;
      await context.config.save(config);
    },
    getToken: () => context.state.token,
    setToken: (value: string) => {
      context.state.token = value;
    },
    getDaocActive: () => context.state.daocActive,
    setDaocActive: (value: boolean) => {
      context.state.daocActive = value;
    },
    getBtuiActive: () => context.state.btuiActive,
    setBtuiActive: (value: boolean) => {
      context.state.btuiActive = value;
    },
    getDaocPid: () => context.state.daocPid,
    getActiveWindows: () => [...context.state.activeWindows],
    setActiveWindows: (value: string[]) => {
      context.state.activeWindows = [...new Set(value)];
    },
    isCamelotExeRunning: async () => {
      const processes = await context.processes.list();
      return Boolean(findDaocProcess(processes)) || isCamelotRunning(processes);
    },
    ensureClientBootstrap: async (targetPath: string, signal?: AbortSignal) => {
      if (!context.clientBootstrap)
        throw new Error("Launcher resources path is not configured.");
      const config = await context.config.load();
      return context.clientBootstrap.ensure(targetPath, signal, {
        disableMapPatching: config.uiOptions.disableMapPatching,
      });
    },
    getCamelotBootstrapCommand: (targetPath: string) => {
      if (!context.clientBootstrap)
        throw new Error("Launcher resources path is not configured.");
      return context.clientBootstrap.camelotLaunchCommand(targetPath);
    },
    getClientVersion: (gamePath: string) =>
      getClientVersion(gamePath, {
        platform: context.platform,
        windows: new PowerShellFileVersionAdapter(context.processes),
      }),
    installGame: (
      onProgress?: (progress: ClientOperationProgress) => void,
      signal?: AbortSignal,
    ) => {
      if (!context.clientOperations)
        throw new Error("Client operations are not configured.");
      return context.clientOperations.installGame({ onProgress, signal });
    },
    patchClient: (
      onProgress?: (progress: ClientOperationProgress) => void,
      signal?: AbortSignal,
    ) => {
      if (!context.clientOperations)
        throw new Error("Client operations are not configured.");
      return context.clientOperations.patchClient({ onProgress, signal });
    },
    clientUpdate: (
      onProgress?: (progress: ClientOperationProgress) => void,
      signal?: AbortSignal,
      mode?: ClientUpdateMode,
      preparedPlanKey?: string,
      requirePreparedPlanIntegrity?: boolean,
    ) => {
      if (!context.clientOperations)
        throw new Error("Client operations are not configured.");
      return context.clientOperations.clientUpdate({
        onProgress,
        signal,
        mode,
        preparedPlanKey,
        requirePreparedPlanIntegrity,
      });
    },
    checkLiveClient: (
      signal?: AbortSignal,
      onProgress?: (progress: LiveClientVerificationProgress) => void,
    ) => {
      if (!context.clientOperations)
        throw new Error("Client operations are not configured.");
      return context.clientOperations.checkLiveClient({
        signal,
        onProgress,
      });
    },
    launchDaoc: async (
      request: DaocLaunchRequest,
    ): Promise<{ runner: ChildProcess; game: Promise<ProcessRecord> }> => {
      const result = await context.gameLauncher.launch(request);
      result.game.then(
        (game) => {
          context.state.daocPid = game.pid;
          context.state.daocActive = true;
        },
        () => {
          context.state.daocPid = 0;
        },
      );
      result.runner.once("exit", () => {
        context.state.daocActive = false;
        context.state.daocPid = 0;
      });
      return { runner: result.runner, game: result.game };
    },
    patchLinuxGame: async (
      pid: number,
      patches: {
        charPatch?: readonly string[];
        buttonPatch?: readonly string[];
        monsterRange?: number;
      } = {},
    ) => {
      if (context.platform !== "linux" || !context.linuxGamePatcher)
        throw new Error("Linux runtime patching is only supported on Linux.");
      await context.linuxGamePatcher.patchGame(pid, patches);
      return { pid };
    },
    requestCefWindow: (routePath: string, forceShow: boolean) => {
      if (!options.cef) throw new Error("CEF runtime is not configured.");
      return cefWindowCommandForRoute({
        runtime: options.cef.runtime,
        manifest: options.cef.manifest,
        routePath,
        forceShow,
      });
    },
    startCefLifecycle: (token: string) => {
      if (!options.cefLifecycle)
        throw new Error("CEF lifecycle is not configured.");
      return options.cefLifecycle.start(token);
    },
    prepareCefRuntime: () => {
      if (!options.cefLifecycle)
        throw new Error("CEF lifecycle is not configured.");
      return options.cefLifecycle.prepareRuntime();
    },
    getCefLifecycleStatus: () => {
      if (!options.cefLifecycle)
        throw new Error("CEF lifecycle is not configured.");
      return options.cefLifecycle.status();
    },
    controlCefWindow: (
      windowKey: string,
      action: "show" | "hide" | "toggle",
    ) => {
      if (!options.cefLifecycle)
        throw new Error("CEF lifecycle is not configured.");
      return options.cefLifecycle.control(windowKey, action);
    },
    hideAllCefWindows: () => {
      if (!options.cefLifecycle)
        throw new Error("CEF lifecycle is not configured.");
      return options.cefLifecycle.hideAllWindows();
    },
    shutdownCefLifecycle: () => options.cefLifecycle?.shutdown(),
    loadZoneBoundsFile: (file: string) => context.zones.loadFile(file),
    getZoneBounds: (zoneId: number) => context.zones.get(zoneId),
    getAllZoneBounds: () => context.zones.all(),
    handleLiveSpecSwap: async (
      request: LiveSpecSwapRequest,
      phase: "prepare" | "reload" | "abort",
    ) => {
      if (!options.cefLifecycle)
        throw new Error(
          "Live spec swaps require the updated BTUI bridge with CEF enabled.",
        );
      const started = Date.now();
      const processId = await activeDaocProcessId();
      const config = await context.config.load();
      const timings: string[] = [];
      try {
        await handleLiveSpecSwap({
          ...request,
          phase,
          processId,
          directory: resolveSpecSwapDirectory({
            platform: context.platform,
            environment: context.environment,
            winePrefix: config.uiOptions.linuxWinePrefix,
          }),
          native: async (operation, character) => {
            const at = Date.now();
            await options.cefLifecycle!.requestProfileIni(operation, character);
            timings.push(`${operation} ${Date.now() - at} ms`);
          },
        });
      } finally {
        // Where a quickbar swap spends its time, for slow swaps reported live.
        options.logger?.info("[Live spec swap] phase done", {
          phase,
          slots: `${request.previousSpecSwapId}->${request.newSpecSwapId}`,
          ms: Date.now() - started,
          native: timings.join(", "),
        });
      }
    },
    handleSpecSwapIni: (
      characterName: string,
      previousSpecSwapId: number,
      newSpecSwapId: number,
      directory?: string,
      swapId?: string,
    ) => {
      const processId = context.state.daocPid;
      if (!processId) throw new Error("DAoC process is not running.");
      if (directory)
        return handleSpecSwapIni({
          directory,
          characterName,
          previousSpecSwapId,
          newSpecSwapId,
          processId,
          swapId,
        });

      return context.config.load().then((config) => {
        const root = resolveSpecSwapDirectory({
          platform: context.platform,
          environment: context.environment,
          winePrefix: config.uiOptions.linuxWinePrefix,
        });
        return handleSpecSwapIni({
          directory: root,
          characterName,
          previousSpecSwapId,
          newSpecSwapId,
          processId,
          swapId,
        });
      });
    },
    listPanelSnapshots: () =>
      listPanelSnapshots(resolvePanelSnapshotDirectory(context.config.file)),
    renamePanelSnapshot: (snapshotName: string, displayName: string) =>
      renamePanelSnapshot({
        snapshotDirectory: resolvePanelSnapshotDirectory(context.config.file),
        snapshotName,
        displayName,
      }),
    deletePanelSnapshot: (snapshotName: string) =>
      deletePanelSnapshot({
        snapshotDirectory: resolvePanelSnapshotDirectory(context.config.file),
        snapshotName,
      }),
    // Keybindings window. user.dat sits next to the character INIs. With the
    // game running, the bridge flushes the live bindings before a read and
    // reloads them after a write, so changes apply without a relog.
    readGameKeyboard: async (): Promise<GameKeyboard & { live: boolean }> => {
      const config = await context.config.load();
      const directory = resolveSpecSwapDirectory({
        platform: context.platform,
        environment: context.environment,
        winePrefix: config.uiOptions.linuxWinePrefix,
      });
      let live = false;
      if (options.cefLifecycle?.started) {
        try {
          await options.cefLifecycle.requestProfileIni(
            "save-keyboard",
            "keyboard",
          );
          live = true;
        } catch {
          // Not in game or older bridge: user.dat is still the saved layout.
        }
      }
      const keyboard = await readGameKeyboardFile(
        path.join(directory, "user.dat"),
      );
      return { ...keyboard, live };
    },
    writeGameKeyboard: async (value: unknown): Promise<{ live: boolean }> => {
      const keyboard = normalizeGameKeyboard(value);
      const config = await context.config.load();
      const directory = resolveSpecSwapDirectory({
        platform: context.platform,
        environment: context.environment,
        winePrefix: config.uiOptions.linuxWinePrefix,
      });
      await writeGameKeyboardFile(path.join(directory, "user.dat"), keyboard);
      if (options.cefLifecycle?.started) {
        try {
          await options.cefLifecycle.requestProfileIni(
            "load-keyboard",
            "keyboard",
          );
          return { live: true };
        } catch {
          // Applied on the next login instead.
        }
      }
      return { live: false };
    },
    /**
     * Everything the Copy settings panel shows. `liveCharacter` is the
     * character the launcher says is logged in; the game is asked to save it
     * first so its sections are current.
     */
    getIniCopyState: async (liveCharacter?: string) => {
      const config = await context.config.load();
      const iniDirectory = resolveSpecSwapDirectory({
        platform: context.platform,
        environment: context.environment,
        winePrefix: config.uiOptions.linuxWinePrefix,
      });
      const live = await liveIniCharacter(liveCharacter);
      if (live && options.cefLifecycle?.started) {
        try {
          await options.cefLifecycle.requestProfileIni("save", live);
        } catch {
          // Not in the world yet: the file is still usable.
        }
      }
      const paths = await iniPaths();
      const [characters, snapshots, backups, groups] = await Promise.all([
        listIniCharacters(iniDirectory),
        listPanelSnapshots(paths.snapshotDirectory),
        listIniCopyBackups(paths.backupDirectory),
        loadIniGroups(paths.groupsFile),
      ]);
      const snapshotFingerprints: Record<string, Record<string, string>> = {};
      for (const snapshot of snapshots)
        snapshotFingerprints[snapshot.name] = sectionFingerprints(
          await readFile(
            path.join(paths.snapshotDirectory, snapshot.name),
            "utf8",
          ).catch(() => ""),
        );
      return {
        characters,
        snapshots,
        snapshotFingerprints,
        backups,
        groups,
        liveCharacter: live ?? null,
        liveReload: Boolean(live && options.cefLifecycle?.started),
      };
    },
    copyIniSettings: async (request: {
      source: IniCopySource;
      sections: string[];
      targets: string[];
      liveCharacter?: string;
    }) => {
      const config = await context.config.load();
      const iniDirectory = resolveSpecSwapDirectory({
        platform: context.platform,
        environment: context.environment,
        winePrefix: config.uiOptions.linuxWinePrefix,
      });
      const snapshotDirectory = resolvePanelSnapshotDirectory(
        context.config.file,
      );
      const live = await liveIniCharacter(request.liveCharacter);
      const bridge = options.cefLifecycle?.started
        ? options.cefLifecycle
        : undefined;
      const sameName = (a: string, b: string) =>
        a.toLowerCase() === b.toLowerCase();
      const liveIsSource =
        live !== undefined &&
        request.source.kind === "character" &&
        sameName(request.source.name, live);
      // A character is never copied onto itself.
      const liveIsTarget =
        live !== undefined &&
        !liveIsSource &&
        request.targets.some((t) => sameName(t, live));
      let liveSaved = false;
      // Only the logged-in character may be saved by name: the game writes its
      // own UI into whichever file it is given, so saving any other name would
      // overwrite that character with this one.
      if (live && bridge && (liveIsSource || liveIsTarget)) {
        try {
          await bridge.requestProfileIni("save", live);
          liveSaved = true;
          // The order the old single-character apply used: a reload before
          // the write primes the client's chat layout cache, which the
          // reload after it applies from.
          if (liveIsTarget) await bridge.requestProfileIni("reload", live);
        } catch (error) {
          options.logger?.info("[INI copy] could not save the live character", {
            live,
            error: String(error),
          });
        }
      }
      options.logger?.info("[INI copy] copying settings", {
        source: request.source,
        sections: request.sections,
        targets: request.targets,
        live,
      });
      const result = await copyIniSections({
        iniDirectory,
        snapshotDirectory,
        historyDirectory: resolveIniHistoryDirectory(context.config.file),
        backupDirectory: resolveIniCopyBackupDirectory(context.config.file),
        source: request.source,
        sections: request.sections,
        targets: request.targets,
      });
      let liveApplied = false;
      let waitsForLogout: string[] = [];
      const copiedLive = live
        ? result.copied.find((entry) => sameName(entry.name, live))
        : undefined;
      if (live && copiedLive) {
        const { sections } = await readCopySections({
          iniDirectory,
          snapshotDirectory,
          historyDirectory: resolveIniHistoryDirectory(context.config.file),
          source: request.source,
          sections: copiedLive.sections,
        });
        let guarded = sections;
        if (bridge && liveSaved) {
          try {
            await bridge.requestProfileIni("reload", live);
            liveApplied = true;
            guarded = new Map(
              [...sections].filter(([name]) =>
                LIVE_RELOAD_KEEPS_OLD.has(name.toLowerCase()),
              ),
            );
          } catch (error) {
            options.logger?.info("[INI copy] live reload failed", {
              live,
              error: String(error),
            });
          }
        }
        if (guarded.size > 0) {
          guardCopiedSections({
            characterName: live,
            iniPath: characterIniPath(iniDirectory, live),
            sections: guarded,
            gameRunning: async () =>
              Boolean(findDaocProcess(await context.processes.list())),
            logger: options.logger,
          });
          waitsForLogout = [...guarded.keys()];
        }
      }
      options.logger?.info("[INI copy] copy finished", {
        backupId: result.backupId,
        copied: result.copied.map((entry) => entry.name),
        failed: result.failed,
        liveApplied,
        waitsForLogout,
      });
      return {
        ...result,
        liveCharacter: live ?? null,
        liveApplied,
        waitsForLogout,
        sourceFromLastLogout: liveIsSource && !liveSaved,
      };
    },
    /** Starts the settings history and shared settings watcher, once. */
    startIniSettingsWatcher: async () => {
      if (iniWatcher) return;
      const paths = await iniPaths();
      iniWatcher = new IniSettingsWatcher({
        iniDirectory: paths.iniDirectory,
        historyDirectory: paths.historyDirectory,
        groupsFile: paths.groupsFile,
        serialize: (work) => serializeProfileOperation(work)(),
        logger: options.logger,
      });
      await iniWatcher.start();
    },
    listIniHistory: async (character: string) => {
      const paths = await iniPaths();
      const current = await readFile(
        characterIniPath(paths.iniDirectory, character),
        "utf8",
      ).catch(() => "");
      const now = sectionFingerprints(current);
      const versions = await listIniHistory(paths.historyDirectory, character);
      return Promise.all(
        versions.map(async (version) => {
          const text = await readIniHistoryVersion(
            paths.historyDirectory,
            character,
            version.id,
          ).catch(() => "");
          const then = sectionFingerprints(text);
          const differs = Object.keys({ ...then, ...now }).filter(
            (key) => then[key] !== now[key] && then[key] !== undefined,
          );
          return {
            ...version,
            sections: listSectionNames(text),
            differs: listSectionNames(text).filter((s) =>
              differs.includes(s.toLowerCase()),
            ),
          };
        }),
      );
    },
    createIniGroup: async (request: {
      source: string;
      members: string[];
      sections: string[];
      includeNew: boolean;
      liveCharacter?: string;
    }) => {
      const paths = await iniPaths();
      const members = [request.source, ...request.members];
      const { groups, group } = addIniGroup(
        await loadIniGroups(paths.groupsFile),
        { members, sections: request.sections, includeNew: request.includeNew },
      );
      // Start everyone from the source's settings; undoable like any copy.
      const copy = await handlers.copyIniSettings({
        source: { kind: "character", name: request.source },
        sections: request.sections,
        targets: request.members,
        liveCharacter: request.liveCharacter,
      });
      await saveIniGroups(paths.groupsFile, groups);
      iniWatcher?.resetGroup(group.id);
      options.logger?.info("[INI sync] group saved", group);
      return { group, copy };
    },
    removeIniGroup: async (id: string) => {
      const paths = await iniPaths();
      const groups = await loadIniGroups(paths.groupsFile);
      await saveIniGroups(
        paths.groupsFile,
        groups.filter((g) => g.id !== id),
      );
      iniWatcher?.resetGroup(id);
      return { removed: groups.some((g) => g.id === id) };
    },
    setIniGroupIncludeNew: async (id: string, includeNew: boolean) => {
      const paths = await iniPaths();
      const groups = (await loadIniGroups(paths.groupsFile)).map((g) =>
        g.id === id
          ? { ...g, includeNew }
          : includeNew
            ? { ...g, includeNew: false }
            : g,
      );
      await saveIniGroups(paths.groupsFile, groups);
      return groups;
    },
    removeIniGroupMember: async (id: string, member: string) => {
      const paths = await iniPaths();
      const groups = (await loadIniGroups(paths.groupsFile))
        .map((g) =>
          g.id === id
            ? {
                ...g,
                members: g.members.filter(
                  (m) => m.toLowerCase() !== member.toLowerCase(),
                ),
              }
            : g,
        )
        .filter((g) => g.members.length >= 2);
      await saveIniGroups(paths.groupsFile, groups);
      iniWatcher?.resetGroup(id);
      return groups;
    },
    exportIniShareCode: async (request: {
      source: IniCopySource;
      sections: string[];
      liveCharacter?: string;
    }) => {
      const paths = await iniPaths();
      const live = await liveIniCharacter(request.liveCharacter);
      if (
        live &&
        request.source.kind === "character" &&
        request.source.name.toLowerCase() === live.toLowerCase() &&
        options.cefLifecycle?.started
      ) {
        try {
          await options.cefLifecycle.requestProfileIni("save", live);
        } catch {
          // Shared as saved at the last logout.
        }
      }
      const { sections } = await readCopySections({
        ...paths,
        source: request.source,
        sections: request.sections,
      });
      const from =
        request.source.kind === "snapshot" ? "preset" : request.source.name;
      return {
        code: encodeShareCode({ from, sections }),
        sections: [...sections.keys()],
      };
    },
    previewIniShareCode: async (code: string) => {
      const shared = decodeShareCode(code);
      const text = [...shared.sections.values()].join("\n");
      return {
        from: shared.from,
        sections: [...shared.sections.keys()],
        fingerprints: sectionFingerprints(text),
      };
    },
    importIniShareCode: async (code: string, displayName: string) => {
      const paths = await iniPaths();
      const shared = decodeShareCode(code);
      return savePanelSnapshotSections({
        snapshotDirectory: paths.snapshotDirectory,
        displayName:
          displayName.trim() ||
          (shared.from ? `From ${shared.from}` : "Shared settings"),
        sections: shared.sections,
      });
    },
    undoIniCopy: async (backupId: string, liveCharacter?: string) => {
      const config = await context.config.load();
      const iniDirectory = resolveSpecSwapDirectory({
        platform: context.platform,
        environment: context.environment,
        winePrefix: config.uiOptions.linuxWinePrefix,
      });
      const live = await liveIniCharacter(liveCharacter);
      const bridge = options.cefLifecycle?.started
        ? options.cefLifecycle
        : undefined;
      if (live) stopCopyGuard(live);
      let liveSaved = false;
      if (live && bridge) {
        try {
          await bridge.requestProfileIni("save", live);
          liveSaved = true;
        } catch {
          // Restore from the file as it is.
        }
      }
      const restored = await undoIniCopy({
        iniDirectory,
        backupDirectory: resolveIniCopyBackupDirectory(context.config.file),
        backupId,
      });
      let liveApplied = false;
      const restoredLive = live
        ? restored.some((name) => name.toLowerCase() === live.toLowerCase())
        : false;
      if (live && restoredLive && bridge && liveSaved) {
        try {
          await bridge.requestProfileIni("reload", live);
          liveApplied = true;
        } catch {
          // Applied at the next login.
        }
      }
      return { restored, liveCharacter: live ?? null, liveApplied };
    },
    snapshotCharacterPanels: async (
      characterName: string,
      sections?: string[],
      displayName?: string,
      liveCharacter?: string,
    ) => {
      const config = await context.config.load();
      const iniDirectory = resolveSpecSwapDirectory({
        platform: context.platform,
        environment: context.environment,
        winePrefix: config.uiOptions.linuxWinePrefix,
      });
      const snapshotDirectory = resolvePanelSnapshotDirectory(
        context.config.file,
      );
      let width: number | undefined;
      let height: number | undefined;
      const live = await liveIniCharacter(liveCharacter);
      const bridge = options.cefLifecycle;
      if (
        live &&
        bridge?.started &&
        live.toLowerCase() === characterName.trim().toLowerCase()
      ) {
        try {
          await bridge.requestProfileIni("save", live);
          const viewport = await bridge.getGameViewport();
          width = viewport.width;
          height = viewport.height;
        } catch {
          // Saved from the file as it is; the resolution is only a label.
        }
      }
      const entry = await snapshotCharacterPanels({
        iniDirectory,
        snapshotDirectory,
        characterName,
        sections,
        displayName,
        width,
        height,
      });
      options.logger?.info("[INI panels] preset saved", entry);
      return entry;
    },
    getNewCharacterPanelDefaultStatus: async () => {
      await activeDaocProcessId();
      const bridge = liveGameBridge(
        "Reading the panel default for this resolution",
      );
      const config = await context.config.load();
      const viewport = await bridge.getGameViewport();
      return getNewCharacterPanelDefaultStatus({
        gameDirectory: config.gamePath,
        ...viewport,
      });
    },
    saveNewCharacterPanelDefault: async (characterName: string) => {
      await activeDaocProcessId();
      const bridge = liveGameBridge("Saving panels as the default");
      const config = await context.config.load();
      const iniDirectory = resolveSpecSwapDirectory({
        platform: context.platform,
        environment: context.environment,
        winePrefix: config.uiOptions.linuxWinePrefix,
      });
      await bridge.requestProfileIni("save", characterName);
      const viewport = await bridge.getGameViewport();
      return saveNewCharacterPanelDefault({
        gameDirectory: config.gamePath,
        iniDirectory,
        characterName,
        ...viewport,
      });
    },
    restoreNewCharacterPanelDefault: async () => {
      await activeDaocProcessId();
      const bridge = liveGameBridge("Restoring the game default");
      const config = await context.config.load();
      const viewport = await bridge.getGameViewport();
      return restoreNewCharacterPanelDefault({
        gameDirectory: config.gamePath,
        ...viewport,
      });
    },
    watchChatLogForItem: (file: string, signal?: AbortSignal) =>
      context.chatLog.watch(file, { signal }),
    cancelChatLogWatch: () => context.chatLog.cancel(),
    getHwid: async (key: string) => {
      if (!options.hwid)
        throw new Error("HWID inventory and hash adapters are not configured.");
      if (context.platform !== "win32" && context.platform !== "linux")
        throw new Error(`HWID is not supported on '${context.platform}'.`);
      if (hwidRequest?.key === key) return hwidRequest.result;
      const adapter = options.hwid;
      const platform = context.platform;
      const request = {
        key,
        result: Promise.resolve().then(async () =>
          deriveHwid(key, await adapter.inventory(), adapter.hashes, platform),
        ),
      };
      hwidRequest = request;
      try {
        return await request.result;
      } catch (error) {
        if (hwidRequest === request) hwidRequest = undefined;
        throw error;
      }
    },
    getNameplatePatchPlan: (monsterRange?: number) =>
      buildNameplatePatchPlan(monsterRange),
    shouldApplyNameplateForClientState,
  };

  return {
    ...handlers,
    handleLiveSpecSwap: serializeProfileOperation(handlers.handleLiveSpecSwap),
    handleSpecSwapIni: serializeProfileOperation(handlers.handleSpecSwapIni),
    getIniCopyState: serializeProfileOperation(handlers.getIniCopyState),
    copyIniSettings: serializeProfileOperation(handlers.copyIniSettings),
    undoIniCopy: serializeProfileOperation(handlers.undoIniCopy),
    createIniGroup: serializeProfileOperation(handlers.createIniGroup),
    removeIniGroup: serializeProfileOperation(handlers.removeIniGroup),
    removeIniGroupMember: serializeProfileOperation(
      handlers.removeIniGroupMember,
    ),
    setIniGroupIncludeNew: serializeProfileOperation(
      handlers.setIniGroupIncludeNew,
    ),
    importIniShareCode: serializeProfileOperation(handlers.importIniShareCode),
    readGameKeyboard: serializeProfileOperation(handlers.readGameKeyboard),
    writeGameKeyboard: serializeProfileOperation(handlers.writeGameKeyboard),
    snapshotCharacterPanels: serializeProfileOperation(
      handlers.snapshotCharacterPanels,
    ),
    saveNewCharacterPanelDefault: serializeProfileOperation(
      handlers.saveNewCharacterPanelDefault,
    ),
  };
}

export type LauncherServiceHandlers = ReturnType<
  typeof createLauncherServiceHandlers
>;
