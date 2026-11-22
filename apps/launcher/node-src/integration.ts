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
  applyPanelSnapshot,
  deletePanelSnapshot,
  listPanelSnapshots,
  listIniSections,
  listCharactersInIniDirectory,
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
const DEFERRED_SECTIONS = new Set(["Panels", "Chat", "NameOptions"]);
const _deferredWatchers = new Map<string, () => void>();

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

const applyDeferredPanelSnapshot =
  serializeProfileOperation(applyPanelSnapshot);

function scheduleDeferredApply(job: {
  characterName: string;
  snapshotName: string;
  sections: string[];
  iniDirectory: string;
  snapshotDirectory: string;
  logger?: {
    info: (message: string, details?: unknown) => void;
    error: (message: string, details?: unknown) => void;
  };
}): void {
  _deferredWatchers.get(job.characterName)?.();
  const iniPath = path.join(job.iniDirectory, `${job.characterName}-5.ini`);
  let cancelled = false;
  let debounce: ReturnType<typeof setTimeout> | null = null;
  const watcher = watch(iniPath, { persistent: false }, () => {
    if (cancelled) return;
    if (debounce) clearTimeout(debounce);
    debounce = setTimeout(() => {
      if (cancelled) return;
      void applyDeferredPanelSnapshot({
        iniDirectory: job.iniDirectory,
        snapshotDirectory: job.snapshotDirectory,
        characterName: job.characterName,
        snapshotName: job.snapshotName,
        sections: job.sections,
      })
        .then(() =>
          job.logger?.info("[INI panels] deferred apply done", {
            characterName: job.characterName,
          }),
        )
        .catch((err: unknown) =>
          job.logger?.error("[INI panels] deferred apply failed", {
            characterName: job.characterName,
            err: String(err),
          }),
        );
    }, 800);
  });
  _deferredWatchers.set(job.characterName, () => {
    cancelled = true;
    if (debounce) clearTimeout(debounce);
    watcher.close();
  });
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
    listCharacterIniSections: async (characterName: string) => {
      const config = await context.config.load();
      const iniDirectory = resolveSpecSwapDirectory({
        platform: context.platform,
        environment: context.environment,
        winePrefix: config.uiOptions.linuxWinePrefix,
      });
      if (options.cefLifecycle) {
        try {
          await options.cefLifecycle.requestProfileIni("save", characterName);
        } catch {
          // game not running or flush failed — read from disk as-is
        }
      }
      return listIniSections(path.join(iniDirectory, `${characterName}-5.ini`));
    },
    listCharactersInIniDirectory: async () => {
      const config = await context.config.load();
      const iniDirectory = resolveSpecSwapDirectory({
        platform: context.platform,
        environment: context.environment,
        winePrefix: config.uiOptions.linuxWinePrefix,
      });
      return listCharactersInIniDirectory(iniDirectory);
    },
    snapshotCharacterPanels: async (
      characterName: string,
      sections?: string[],
    ) => {
      const pid = await activeDaocProcessId();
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
      const bridge = options.cefLifecycle;
      if (bridge?.started) {
        options.logger?.info("[INI panels] saving active character profile", {
          characterName,
          pid,
          iniDirectory,
        });
        await bridge.requestProfileIni("save", characterName);
        try {
          const viewport = await bridge.getGameViewport();
          width = viewport.width;
          height = viewport.height;
        } catch {
          // viewport not critical — omit silently
        }
      } else {
        // Without the bridge the snapshot is the layout from the character's
        // last logout, which is still worth having.
        options.logger?.info(
          "[INI panels] game bridge not running; snapshotting the INI on disk",
          { characterName, pid, iniDirectory },
        );
      }
      options.logger?.info("[INI panels] writing panel snapshot", {
        characterName,
        snapshotDirectory,
        sections,
        width,
        height,
      });
      const entry = await snapshotCharacterPanels({
        iniDirectory,
        snapshotDirectory,
        characterName,
        sections,
        width,
        height,
      });
      options.logger?.info("[INI panels] panel snapshot written", entry);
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
    applyPanelSnapshot: async (
      characterName: string,
      snapshotName: string,
      sections?: string[],
    ) => {
      const pid = await activeDaocProcessId();
      const bridge = liveGameBridge("Applying a snapshot");
      const config = await context.config.load();
      const iniDirectory = resolveSpecSwapDirectory({
        platform: context.platform,
        environment: context.environment,
        winePrefix: config.uiOptions.linuxWinePrefix,
      });
      const snapshotDirectory = resolvePanelSnapshotDirectory(
        context.config.file,
      );
      options.logger?.info("[INI panels] load started", {
        characterName,
        snapshotName,
        pid,
        iniDirectory,
        snapshotDirectory,
      });
      options.logger?.info("[INI panels] saving target character profile", {
        characterName,
      });
      await bridge.requestProfileIni("save", characterName);
      options.logger?.info("[INI panels] replacing target INI sections", {
        characterName,
        snapshotName,
        sections,
      });
      const deferred = sections?.filter((s) => DEFERRED_SECTIONS.has(s)) ?? [];
      await bridge.requestProfileIni("reload", characterName);
      await applyPanelSnapshot({
        iniDirectory,
        snapshotDirectory,
        characterName,
        snapshotName,
        sections,
      });
      if (deferred.length > 0) {
        scheduleDeferredApply({
          characterName,
          snapshotName,
          sections: deferred,
          iniDirectory,
          snapshotDirectory,
          logger: options.logger,
        });
      }
      options.logger?.info("[INI panels] requesting live profile reload", {
        characterName,
      });
      await bridge.requestProfileIni("reload", characterName);
      options.logger?.info("[INI panels] load completed", {
        characterName,
        snapshotName,
      });
      return { deferred };
    },
    applyPanelSnapshotToAllCharacters: async (
      snapshotName: string,
      sections?: string[],
    ) => {
      await activeDaocProcessId();
      const bridge = liveGameBridge("Applying a snapshot");
      const config = await context.config.load();
      const iniDirectory = resolveSpecSwapDirectory({
        platform: context.platform,
        environment: context.environment,
        winePrefix: config.uiOptions.linuxWinePrefix,
      });
      const snapshotDirectory = resolvePanelSnapshotDirectory(
        context.config.file,
      );
      const characters = await listCharactersInIniDirectory(iniDirectory);
      options.logger?.info("[INI panels] applying snapshot to all characters", {
        snapshotName,
        sections,
        characters,
      });
      const activeWindows = context.state.activeWindows ?? [];
      const deferredFor: string[] = [];
      for (const characterName of characters) {
        const isActive = activeWindows.includes(characterName);
        const deferredSections = isActive
          ? (sections?.filter((s) => DEFERRED_SECTIONS.has(s)) ?? [])
          : [];
        await bridge.requestProfileIni("save", characterName);
        if (isActive) {
          await bridge.requestProfileIni("reload", characterName);
        }
        await applyPanelSnapshot({
          iniDirectory,
          snapshotDirectory,
          characterName,
          snapshotName,
          sections,
        });
        if (deferredSections.length > 0) {
          scheduleDeferredApply({
            characterName,
            snapshotName,
            sections: deferredSections,
            iniDirectory,
            snapshotDirectory,
            logger: options.logger,
          });
          deferredFor.push(characterName);
        }
      }
      options.logger?.info("[INI panels] apply-to-all completed", {
        snapshotName,
        characters,
      });
      return { deferredFor };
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
    listCharacterIniSections: serializeProfileOperation(
      handlers.listCharacterIniSections,
    ),
    readGameKeyboard: serializeProfileOperation(handlers.readGameKeyboard),
    writeGameKeyboard: serializeProfileOperation(handlers.writeGameKeyboard),
    snapshotCharacterPanels: serializeProfileOperation(
      handlers.snapshotCharacterPanels,
    ),
    saveNewCharacterPanelDefault: serializeProfileOperation(
      handlers.saveNewCharacterPanelDefault,
    ),
    applyPanelSnapshot: serializeProfileOperation(handlers.applyPanelSnapshot),
    applyPanelSnapshotToAllCharacters: serializeProfileOperation(
      handlers.applyPanelSnapshotToAllCharacters,
    ),
  };
}

export type LauncherServiceHandlers = ReturnType<
  typeof createLauncherServiceHandlers
>;
