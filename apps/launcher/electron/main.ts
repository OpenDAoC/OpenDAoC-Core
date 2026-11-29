import { runHashSmokeFixture } from "./hash-smoke.js";
import {
  app,
  BrowserWindow,
  dialog,
  ipcMain,
  Menu,
  protocol,
  screen,
  session,
  shell,
  Tray,
} from "electron";
import path from "node:path";
import { randomBytes } from "node:crypto";
import { access, copyFile, mkdir, readFile, writeFile } from "node:fs/promises";
import {
  IPC,
  type UpdaterAction,
  type WindowAction,
  type WindowEventName,
} from "./contracts.js";
import { invokeCommand, registerCommand } from "./command-registry.js";
import {
  createInitialWindows,
  getAllWindows,
  getWindow,
  getWindowLabel,
  sendRuntimeEvent,
  setWindowSizeProgrammatically,
} from "./window-manager.js";
import {
  getGameActivity,
  onGameActivityChanged,
  setGameActivity,
} from "./game-activity.js";
import { createDiscordPresenceService } from "./discord-presence.js";
import {
  createSystemProcessAdapter,
  applyWindowsGameCompatibility,
  findDaocProcess,
  findGameProcesses,
  getLinuxHardwareInventory,
  getWindowsHardwareInventory,
  isCamelotRunning,
  CefLifecycle,
  CefRealtimeRelay,
  CefRuntimeInstaller,
  CefUiServer,
  FigureAssetRouter,
  cefCacheRoot,
  cefRuntimeTarget,
  DEFAULT_CEF_MANIFEST_URLS,
  validateCefWindowManifest,
  resolveLauncherConfigPath,
  resolveStatsPanelDll,
  statsPanelStartExports,
  writeWeatherSettings,
  type CefWindowManifest,
  type ClientOperationProgress,
  type LiveClientVerificationProgress,
  type IniCopySource,
} from "../node-src/services/index.ts";
import {
  createLauncherServiceContext,
  createLauncherServiceHandlers,
} from "../node-src/integration.ts";
import { blake3Text, keyedBlake3Text } from "./hashing.js";
import {
  registerRuntimeCommands,
  setLauncherConfigFile,
} from "./runtime-commands.js";
import { CUSTOM_WEATHER_TREE_EFFECTS_ENABLED } from "../src/models/developer-flags.ts";
import {
  dispatchProgressChannel,
  closeCompanionWindowsForGameExit,
  prewarmCompanionWindows,
  closeCompanionWindow,
  destroyCompanionWindow,
  getVisibleCompanionWindowLabels,
  hideCompanionWindow,
  positionTooltipOverlay,
  registerCompatibilityCommands,
  finishCompanionWindowResize,
  queueCompanionWindowSizeDuringGesture,
  setCompanionWindowGeometry,
  showCompanionWindowInactive,
} from "./compat-commands.js";
import { createLauncherVisibilityController } from "./launcher-visibility.js";
import { readLauncherAutomation } from "./automation.js";
import {
  applyNameplatePatch,
  createKoffiWin32Api,
  PowerShellWmiQuery,
  WindowsWindowControl,
  WindowsChatInput,
  type PlayerPosition,
  type ChatTextEncoding,
  type Win32Api,
  launchWindowsGameSuspended,
} from "../node-src/native/index.ts";
import { legacyFetch } from "./legacy-fetch.ts";
import {
  checkForUpdates,
  downloadUpdate,
  getUpdaterState,
  initializeUpdater,
  installUpdate,
  isUpdateQuitRequested,
  subscribeToUpdater,
} from "./updater.js";
import { getLogFilePath, initializeLogging } from "./logging.js";
import {
  elevatedClientWorkerJobPath,
  ElevatedClientWorkerStatus,
  readElevatedClientWorkerRequest,
  runElevatedClientOperation,
  type ElevatedClientOperation,
} from "./elevated-client-operation.js";
import {
  isForcedElevationRequested,
  relaunchUnelevatedIfNeeded,
} from "./windows-elevation.js";
import { btStore, subscribeBTStoreUpdates } from "./bt-store.js";
import embeddedRegionsDat from "../src/data/regions.dat";
import {
  startPlayerPositionMonitor,
  type PlayerPositionMonitor,
} from "./player-position.js";
import { CEF_NATIVE_COMMANDS } from "./cef-native-commands.js";
import { recordGameExit } from "./game-crash-diagnostics.js";
import {
  getBtuiPresentationMode,
  flushCompanionWindowStates,
  installCompanionDisplayListeners,
  setBtuiPresentation,
} from "./btui-presentation.js";

initializeLogging();

if (relaunchUnelevatedIfNeeded()) app.exit(0);

// Chromium cannot create its restricted renderer child from an elevated
// browser process, so the opt-in administrator mode has to run without the
// sandbox. This is a development-only path; packaged launchers de-elevate.
if (process.platform === "win32" && isForcedElevationRequested()) {
  app.commandLine.appendSwitch("no-sandbox");
  app.commandLine.appendSwitch("disable-gpu-sandbox");
}

const elevatedClientWorkerPath = elevatedClientWorkerJobPath();
const isElevatedClientWorker = Boolean(elevatedClientWorkerPath);

let companionPrewarmTimer: NodeJS.Timeout | undefined;

function hideCompanionWindowsSafely(): void {
  for (const window of getAllWindows()) {
    const label = getWindowLabel(window);
    if (label === "launcher" || label === "splashscreen") continue;
    hideCompanionWindow(window);
  }
}

async function materializeEmbeddedGameIcon(): Promise<string> {
  const bundledIconPath = path.join(
    app.getAppPath(),
    app.isPackaged ? "dist" : "public",
    "icon_game.ico",
  );
  const temporaryIconPath = path.join(
    app.getPath("temp"),
    `blackthorn-game-icon-${process.pid}.ico`,
  );
  await writeFile(temporaryIconPath, await readFile(bundledIconPath));
  return temporaryIconPath;
}

async function materializeEmbeddedLauncherIcon(): Promise<string> {
  const iconName = process.platform === "win32" ? "icon.ico" : "icon.png";
  const bundledIconPath = path.join(
    app.getAppPath(),
    "build",
    "icons",
    iconName,
  );
  const temporaryIconPath = path.join(
    app.getPath("temp"),
    `blackthorn-launcher-icon-${process.pid}.${process.platform === "win32" ? "ico" : "png"}`,
  );
  await writeFile(temporaryIconPath, await readFile(bundledIconPath));
  return temporaryIconPath;
}

async function installDevelopmentBridgeOverride(
  gamePath: string,
): Promise<void> {
  const sourceSetting = process.env.BTUI_CEF_DEV_BRIDGE?.trim();
  if (
    !sourceSetting ||
    (process.platform !== "win32" && process.platform !== "linux")
  )
    return;

  const source = path.resolve(sourceSetting);
  const destination = path.join(
    path.dirname(path.resolve(gamePath)),
    "btui_game_bridge.dll",
  );
  if (path.resolve(source).toLowerCase() === destination.toLowerCase()) return;

  await access(source).catch(() => {
    throw new Error(`BTUI_CEF_DEV_BRIDGE was not found: ${source}`);
  });
  const backup = path.join(
    path.dirname(destination),
    "btui_game_bridge.dll.pre-local-cef.bak",
  );
  const destinationExists = await access(destination).then(
    () => true,
    () => false,
  );
  if (destinationExists) {
    const [sourceBytes, installedBytes] = await Promise.all([
      readFile(source),
      readFile(destination),
    ]);
    // Another test client can hold the DLL open. Identical bytes need no write;
    // a different build still fails clearly until that client is closed.
    if (sourceBytes.equals(installedBytes)) {
      console.info("[CEF dev] Reusing matching bridge override", {
        source,
        destination,
      });
      return;
    }
  }
  const backupExists = await access(backup).then(
    () => true,
    () => false,
  );
  if (destinationExists && !backupExists) await copyFile(destination, backup);
  await copyFile(source, destination);
  console.info("[CEF dev] Installed bridge override", { source, destination });
}

// Prefer the desktop portal for Linux file choosers, including older portal
// implementations. Falling back to GTK can make an X11-hosted launcher abort
// with BadShmSeg while GTK paints the directory chooser. Portal v1 implements
// the open-directory flow used by the launcher; newer portal versions add
// optional features such as honoring defaultPath.
if (process.platform === "linux")
  app.commandLine.appendSwitch("xdg-portal-required-version", "1");

// Some portable Linux/container runtimes expose X11 without a usable GLX/EGL
// implementation. The launcher UI does not require GPU acceleration, so use
// Chromium's software rendering path there unless explicitly overridden.
if (process.platform === "linux" && process.env.BT_LAUNCHER_ENABLE_GPU !== "1")
  app.disableHardwareAcceleration();

// Keep Windows taskbar/application grouping tied to the packaged Blackthorn
// identity instead of the generic Electron application identity.
if (process.platform === "win32")
  app.setAppUserModelId("com.blackthorn.daoc.launcher");

protocol.registerSchemesAsPrivileged([
  {
    scheme: "blackthorn",
    privileges: {
      standard: true,
      secure: true,
      supportFetchAPI: true,
      corsEnabled: true,
    },
  },
]);

const gotLock =
  isElevatedClientWorker ||
  process.env.BLACKTHORN_SMOKE_TEST === "1" ||
  app.requestSingleInstanceLock();
if (!gotLock) {
  // Do not let the normal graceful-shutdown handler turn this rejected second
  // process into another tray instance. It has no windows or owned resources
  // to flush, so exit before the rest of the launcher is registered.
  app.exit(0);
}

let cefLifecycle: CefLifecycle | undefined;
let cefRealtimeRelay: CefRealtimeRelay | undefined;
let cefUiServer: CefUiServer | undefined;
let stopCefRecoveryListener: (() => void) | undefined;
let stopNameplatePatchListener: (() => void) | undefined;
let shutdownComplete = false;
let shutdownPromise: Promise<void> | undefined;
const gracefulShutdownTimeoutMs = 5_000;
const livePreflightControllers = new Map<number, AbortController>();
const clientOperationControllers = new Set<AbortController>();
const discordPresence = createDiscordPresenceService();
let playerPositionMonitor: PlayerPositionMonitor | undefined;
subscribeBTStoreUpdates((update) => {
  sendRuntimeEvent("bt-store-update", update);
  cefRealtimeRelay?.publish(update);
});

function trustedSender(
  event: Electron.IpcMainInvokeEvent | Electron.IpcMainEvent,
): BrowserWindow {
  const window = BrowserWindow.fromWebContents(event.sender);
  if (
    !window ||
    event.senderFrame !== event.sender.mainFrame ||
    !getAllWindows().includes(window)
  ) {
    throw new Error("Rejected IPC from an untrusted sender");
  }
  return window;
}

function finite(value: unknown, name: string): number {
  if (typeof value !== "number" || !Number.isFinite(value))
    throw new TypeError(`${name} must be finite`);
  return value;
}

// Spell renames for a live quickbar swap: plain string pairs only, from the renderer.
function readSpellRenames(value: unknown): Record<string, string> | undefined {
  if (!value || typeof value !== "object" || Array.isArray(value))
    return undefined;
  const renames: Record<string, string> = {};
  for (const [from, to] of Object.entries(value as Record<string, unknown>)) {
    if (typeof to === "string" && from.length <= 100 && to.length <= 100)
      renames[from] = to;
  }
  return renames;
}

async function withLauncherStage<T>(
  stage: string,
  operation: () => Promise<T>,
): Promise<T> {
  try {
    return await operation();
  } catch (error) {
    const detail = error instanceof Error ? error.message : String(error);
    throw new Error(
      `${stage} failed: ${detail}`,
      error instanceof Error ? { cause: error } : undefined,
    );
  }
}

function installIpc(): void {
  ipcMain.on(IPC.windowLabel, (event) => {
    event.returnValue = getWindowLabel(trustedSender(event));
  });
  ipcMain.on(IPC.windowResizeDuringGesture, (event, request: unknown) => {
    const window = trustedSender(event);
    if (!request || typeof request !== "object")
      throw new TypeError("Resize request must be an object");
    const value = request as { width?: unknown; height?: unknown };
    const width = finite(value.width, "width");
    const height = finite(value.height, "height");
    if (!queueCompanionWindowSizeDuringGesture(window, width, height)) {
      const [x, y] = window.getPosition();
      if (!setCompanionWindowGeometry(window, { x, y, width, height }))
        setWindowSizeProgrammatically(window, width, height);
    }
  });
  ipcMain.handle(IPC.invoke, (event, name, args) =>
    invokeCommand(name, args, trustedSender(event).webContents.id),
  );
  ipcMain.handle(IPC.eventEmit, (event, name: unknown, payload: unknown) => {
    trustedSender(event);
    if (typeof name !== "string" || !/^[a-zA-Z0-9:_-]{1,128}$/.test(name))
      throw new TypeError("Invalid event name");
    if (name === "bt-tooltip-show") {
      // Rehoming the overlay is best-effort: it must never abort the dispatch
      // below, or the tooltip is lost and the renderer sees a rejected emit on
      // every hover.
      try {
        positionTooltipOverlay(
          payload && typeof payload === "object"
            ? (payload as { anchor?: unknown }).anchor
            : undefined,
        );
      } catch (error) {
        console.warn("[BTUI] Could not position the tooltip overlay", error);
      }
    }
    if (name === "cef-realtime-server-message") {
      cefRealtimeRelay?.publish(payload);
    }
    for (const window of getAllWindows())
      window.webContents.send(IPC.eventDispatch, name, payload);
  });
  ipcMain.handle(IPC.windowSubscribe, (event, name: WindowEventName) => {
    const window = trustedSender(event);
    if (
      !["close-requested", "moved", "resized", "focus-changed"].includes(name)
    )
      throw new TypeError("Invalid window event");
    const subscriptions = ((
      window as BrowserWindow & {
        __blackthornSubscriptions?: Set<WindowEventName>;
      }
    ).__blackthornSubscriptions ??= new Set());
    subscriptions.add(name);
  });
  ipcMain.handle(IPC.windowAction, (event, request: WindowAction) => {
    const window = trustedSender(event);
    switch (request.action) {
      case "close":
        if (getWindowLabel(window) === "launcher" && hasActiveClientOperation())
          app.quit();
        else if (
          getWindowLabel(window) === "launcher" &&
          shouldKeepLauncherInTray()
        )
          minimizeLauncherToTray();
        else setTimeout(() => closeCompanionWindow(window), 50);
        break;
      case "destroy":
        setTimeout(() => destroyCompanionWindow(window), 50);
        break;
      case "minimize":
        if (
          getWindowLabel(window) === "launcher" &&
          getGameActivity() === "running"
        )
          hideLauncherForGame();
        else window.minimize();
        break;
      case "maximize":
        window.maximize();
        break;
      case "unmaximize":
        window.unmaximize();
        break;
      case "toggleMaximize":
        window.isMaximized() ? window.unmaximize() : window.maximize();
        break;
      // Electron implements frameless dragging through CSS
      // `-webkit-app-region: drag`; the compatibility call is intentionally a no-op.
      case "startDragging":
        break;
      case "show":
        if (
          (process.platform === "win32" || process.platform === "linux") &&
          getBtuiPresentationMode() === "companion" &&
          getWindowLabel(window) !== "launcher"
        )
          showCompanionWindowInactive(window);
        else window.show();
        break;
      case "hide":
        if (getWindowLabel(window) !== "launcher") hideCompanionWindow(window);
        else window.hide();
        break;
      case "focus":
        window.focus();
        break;
      case "isFocused":
        return window.isFocused();
      case "scaleFactor":
        return screen.getDisplayMatching(window.getBounds()).scaleFactor;
      case "outerPosition": {
        const [x, y] = window.getPosition();
        return { x, y };
      }
      case "outerSize": {
        const [width, height] = window.getSize();
        return { width, height };
      }
      case "setSize": {
        const width = finite(request.width, "width");
        const height = finite(request.height, "height");
        finishCompanionWindowResize(window);
        const [x, y] = window.getPosition();
        if (!setCompanionWindowGeometry(window, { x, y, width, height }))
          setWindowSizeProgrammatically(window, width, height);
        break;
      }
      case "setPosition": {
        const x = finite(request.x, "x");
        const y = finite(request.y, "y");
        const [width, height] = window.getSize();
        if (!setCompanionWindowGeometry(window, { x, y, width, height }))
          window.setPosition(x, y);
        break;
      }
      case "setIgnoreCursorEvents":
        window.setIgnoreMouseEvents(request.ignore, { forward: true });
        break;
      default:
        throw new Error("Unsupported window action");
    }
  });
  ipcMain.handle(IPC.appVersion, (event) => {
    trustedSender(event);
    return app.getVersion();
  });
  ipcMain.handle(IPC.shellOpenExternal, async (event, value: unknown) => {
    trustedSender(event);
    if (typeof value !== "string") throw new TypeError("URL must be a string");
    const url = new URL(value);
    if (url.protocol !== "https:" && url.protocol !== "http:")
      throw new Error("Only HTTP(S) links may be opened");
    await shell.openExternal(url.toString());
  });
  ipcMain.handle(IPC.updaterAction, async (event, action: UpdaterAction) => {
    trustedSender(event);
    console.info("[Updater] renderer action received", {
      action,
      webContentsId: event.sender.id,
      currentPhase: getUpdaterState().phase,
    });
    subscribeToUpdater(event.sender);
    if (action === "check") return checkForUpdates();
    if (action === "download") return downloadUpdate();
    if (action === "install") return installUpdate();
    if (action === "getState") return getUpdaterState();
    throw new Error("Unsupported updater action");
  });
}

function registerCoreCommands(): void {
  registerCommand(
    "get_player_position",
    () => playerPositionMonitor?.getCurrent() ?? null,
  );
  registerCommand("close_splashscreen", () => {
    const splash = getWindow("splashscreen");
    if (splash) setTimeout(() => splash.close(), 50);
    if (!launcherAutomation.headless) getWindow("launcher")?.show();
  });
  registerCommand("get_launcher_automation", () => launcherAutomation);
  registerCommand("focus_launcher_window", () => {
    if (launcherAutomation.headless) return;
    const launcher = getWindow("launcher");
    launcher?.show();
    launcher?.focus();
  });
  registerCommand("is_daoc_active", async () => {
    const all = await createSystemProcessAdapter().list();
    const processes = launcherAutomation.allowOtherClients
      ? all.filter((record) => record.pid === automationGamePid)
      : all;
    return Boolean(findDaocProcess(processes)) || isCamelotRunning(processes);
  });
  registerCommand("hash_text", (args) =>
    blake3Text(
      typeof args.text === "string" ? args.text : String(args.val ?? ""),
    ),
  );
}

function launcherResourceRoot(): string {
  return app.isPackaged
    ? path.join(process.resourcesPath, "resources")
    : path.join(app.getAppPath(), "resources");
}

function launcherRealmwarXmlDirectory(): string {
  return path.join(
    app.getAppPath(),
    app.isPackaged ? "dist" : "public",
    "realmwar_xml",
  );
}

function isAccessDenied(error: unknown): boolean {
  const seen = new Set<unknown>();
  let current: unknown = error;
  while (current && !seen.has(current)) {
    seen.add(current);
    if (typeof current === "object") {
      const code = String(
        (current as { code?: unknown }).code ?? "",
      ).toUpperCase();
      if (code === "EACCES" || code === "EPERM") return true;
    }
    if (
      current instanceof Error &&
      /access denied|permission denied/i.test(current.message)
    )
      return true;
    current =
      current instanceof Error
        ? (current as Error & { cause?: unknown }).cause
        : undefined;
  }
  return false;
}

async function runElevatedClientWorker(jobPath: string): Promise<void> {
  const root = path.resolve(
    process.env.BLACKTHORN_CLIENT_ROOT ?? app.getPath("userData"),
  );
  const candidate = path.resolve(jobPath);
  const rootPrefix = root.endsWith(path.sep) ? root : `${root}${path.sep}`;
  if (
    path.basename(candidate) !== "request.json" ||
    !candidate.toLowerCase().startsWith(rootPrefix.toLowerCase())
  ) {
    console.error("Rejected elevated client operation location", { jobPath });
    app.exit(1);
    return;
  }

  const status = new ElevatedClientWorkerStatus(candidate);
  try {
    await status.start();
    const request = await readElevatedClientWorkerRequest(candidate);

    const context = await createLauncherServiceContext({
      executableDirectory: root,
      resourcesRoot: launcherResourceRoot(),
      realmwarXmlDirectory: launcherRealmwarXmlDirectory(),
      logger: console,
      fetch: legacyFetch,
    });
    if (!context.clientOperations)
      throw new Error("Client operations are not configured.");
    const onProgress = (progress: ClientOperationProgress) =>
      status.update(progress);
    const preparedPlanKey =
      process.env.BLACKTHORN_PREPARED_PLAN_KEY?.trim() || undefined;
    let result: unknown;
    if (request.operation.kind === "install_game")
      result = await context.clientOperations.installGame({ onProgress });
    else if (request.operation.kind === "patch_client")
      result = await context.clientOperations.patchClient({ onProgress });
    else
      result = await context.clientOperations.clientUpdate({
        onProgress,
        mode: request.operation.mode,
        preparedPlanKey,
        requirePreparedPlanIntegrity: Boolean(preparedPlanKey),
      });
    await status.complete(result);
  } catch (error) {
    console.error("Elevated client operation failed", error);
    await status
      .fail(error)
      .catch((statusError) =>
        console.error("Could not write elevated client failure", statusError),
      );
  } finally {
    app.exit(0);
  }
}

async function registerServiceCommands(): Promise<void> {
  const electronFetch: typeof globalThis.fetch = legacyFetch;
  // regions.dat is embedded into the Electron main bundle at build time. The
  // BobsUI realm-war XML is shipped with the renderer assets, while
  // resourceRoot still contains writable/bootstrap assets.
  const resourceRoot = launcherResourceRoot();
  const context = await createLauncherServiceContext({
    executableDirectory: app.getPath("userData"),
    resourcesRoot: resourceRoot,
    realmwarXmlDirectory: launcherRealmwarXmlDirectory(),
    logger: console,
    fetch: electronFetch,
  });
  const runClientOperationWithElevation = async <T>(options: {
    normal: () => Promise<T>;
    elevated: ElevatedClientOperation;
    signal?: AbortSignal;
    onProgress?: (progress: ClientOperationProgress) => void;
    onElevatedRetry?: () => void;
    preparedPlanKey?: string;
  }): Promise<T> => {
    try {
      return await options.normal();
    } catch (error) {
      if (
        context.platform !== "win32" ||
        !isAccessDenied(error) ||
        options.signal?.aborted
      )
        throw error;
      console.warn(
        "Windows denied the game-folder operation; retrying with one UAC prompt",
        { operation: options.elevated.kind },
      );
      options.onElevatedRetry?.();
      return (await runElevatedClientOperation({
        executable: process.execPath,
        userData: app.getPath("userData"),
        operation: options.elevated,
        onProgress: options.onProgress,
        signal: options.signal,
        preparedPlanKey: options.preparedPlanKey,
      })) as T;
    }
  };
  // The service context is authoritative for config.json. In particular,
  // Linux may resolve it to XDG_CONFIG_HOME rather than Electron's userData
  // directory, so make renderer filesystem calls use that exact file too.
  setLauncherConfigFile(context.config.file);
  await context.zones.loadText(embeddedRegionsDat);
  // CEF is the production BTUI runtime on Windows and under the selected Wine
  // runner on Linux. Packaged apps cannot rely on shell configuration.
  const cefAvailable =
    (context.platform === "win32" || context.platform === "linux") &&
    process.env.BTUI_CEF_MODE !== "0";
  const initialConfig = await context.config.load();
  setBtuiPresentation(initialConfig.uiOptions.btuiDisplayMode);
  const cefActive = () =>
    cefAvailable && getBtuiPresentationMode() === "inGame";
  console.info(
    `[CEF] ${cefAvailable ? "available" : "disabled"}; renderer=${getBtuiPresentationMode()} (platform=${context.platform}, BTUI_CEF_MODE=${process.env.BTUI_CEF_MODE ?? "unset"})`,
  );
  const disableCefGpu =
    context.platform === "win32" && process.env.BTUI_CEF_DISABLE_GPU === "1";
  if (disableCefGpu)
    console.info(
      "[CEF] hardware acceleration disabled by BTUI_CEF_DISABLE_GPU=1",
    );
  let linuxWineCommand = process.env.BT_LAUNCHER_WINE_BINARY?.trim() || "wine";
  let linuxWineEnvironment: NodeJS.ProcessEnv = { ...process.env };
  if (cefAvailable) {
    const cefTarget = cefRuntimeTarget(context.platform, process.arch);
    const manifestPath = path.join(
      app.getAppPath(),
      "src",
      "btui",
      "runtime",
      "cefWindowManifest.json",
    );
    const cefWindows = validateCefWindowManifest(
      JSON.parse(await readFile(manifestPath, "utf8")) as CefWindowManifest,
    );
    const packagedCefRoot = path.join(process.resourcesPath, "cef-runtime");
    const embeddedCefRoot =
      app.isPackaged &&
      process.env.BTUI_CEF_RUNTIME_MANIFEST_URL === undefined &&
      (await access(path.join(packagedCefRoot, "manifest.json")).then(
        () => true,
        () => false,
      ))
        ? packagedCefRoot
        : undefined;
    const installer = CefRuntimeInstaller.withSystemAdapters({
      cacheRoot: cefCacheRoot(process.env, context.platform),
      target: cefTarget,
      manifestUrl:
        process.env.BTUI_CEF_RUNTIME_MANIFEST_URL ??
        DEFAULT_CEF_MANIFEST_URLS[cefTarget],
      processes: context.processes,
      fetch: electronFetch,
      logger: console,
      onProgress: (progress) => {
        console.info("[CEF installer] progress", progress);
        sendRuntimeEvent("cef-runtime-install-progress", progress, "launcher");
      },
      embeddedRoot: embeddedCefRoot,
      developmentRuntime: app.isPackaged
        ? undefined
        : process.env.BTUI_CEF_DEV_RUNTIME,
    });
    cefRealtimeRelay = new CefRealtimeRelay(
      async (command) => {
        if (command.command === "InvokeNative") {
          const payload = command.payload;
          if (!payload || typeof payload !== "object" || Array.isArray(payload))
            throw new Error("Invalid native command payload.");
          const nativeCommand = (payload as { command?: unknown }).command;
          const args = (payload as { args?: unknown }).args;
          if (
            typeof nativeCommand !== "string" ||
            !CEF_NATIVE_COMMANDS.has(nativeCommand)
          )
            throw new Error(
              `Native command '${String(nativeCommand)}' is not available to CEF windows.`,
            );
          const startedAt = Date.now();
          console.info("[CEF native command] started", {
            nativeCommand,
            args,
          });
          let value: unknown;
          try {
            value = await invokeCommand(
              nativeCommand,
              args,
              getWindow("launcher")?.webContents.id ?? 0,
            );
            console.info("[CEF native command] completed", {
              nativeCommand,
              durationMs: Date.now() - startedAt,
            });
          } catch (error) {
            console.error("[CEF native command] failed", {
              nativeCommand,
              args,
              durationMs: Date.now() - startedAt,
              error,
            });
            throw error;
          }
          return { nativeCommand, value: value ?? null };
        }
        getWindow("launcher")?.webContents.send(
          IPC.eventDispatch,
          "cef-realtime-command",
          command,
        );
        return undefined;
      },
      console,
      cefWindows,
    );
    const realtimeRelay = await cefRealtimeRelay.start();
    console.info("[CEF relay] listening", {
      url: realtimeRelay.url,
      commandUrl: realtimeRelay.commandUrl,
    });
    let cefUiOrigin =
      process.env.BTUI_CEF_UI_ORIGIN ?? process.env.ELECTRON_RENDERER_URL;
    if (!cefUiOrigin) {
      cefUiServer = new CefUiServer(
        path.join(app.getAppPath(), "dist"),
        console,
        // The paper doll's 3D figure reads the game's own files (figure-assets/router.ts).
        new FigureAssetRouter(
          async () => (await handlers.getConfig()).gamePath,
        ),
      );
      cefUiOrigin = await cefUiServer.start();
    }
    cefLifecycle = new CefLifecycle({
      installer,
      processes: context.processes,
      windows: cefWindows,
      uiOrigin: cefUiOrigin,
      realtimeRelay,
      logger: console,
      target: cefTarget,
      disableGpu: disableCefGpu,
      platform: context.platform,
      environment: process.env,
      winePrefix: initialConfig.uiOptions.linuxWinePrefix,
      reuseRunningSession: !launcherAutomation.allowOtherClients,
      nativeChatOnly: () => getBtuiPresentationMode() === "companion",
      async terminate(pid) {
        try {
          process.kill(pid);
        } catch (error) {
          // it exited between being listed and being stopped
          if ((error as NodeJS.ErrnoException).code !== "ESRCH") throw error;
        }
      },
    });
  }
  const handlers = createLauncherServiceHandlers(context, {
    cefLifecycle,
    logger: console,
    hwid: {
      inventory: async () => {
        if (context.platform === "linux") return getLinuxHardwareInventory();
        if (context.platform !== "win32")
          throw new Error(
            `HWID inventory is unavailable on ${context.platform}`,
          );
        return getWindowsHardwareInventory(new PowerShellWmiQuery());
      },
      hashes: { hashText: blake3Text, keyedHashText: keyedBlake3Text },
    },
  });
  // Settings history and shared settings run for as long as the launcher
  // does, so a UI the game reset can be put back even if nobody was looking.
  void handlers
    .startIniSettingsWatcher()
    .catch((error: unknown) =>
      console.error("[INI sync] watcher did not start", error),
    );
  let cefRecovery: Promise<void> | undefined;
  let cefShutdown: Promise<void> | undefined;
  const recoverCefForRunningGame = (): Promise<void> => {
    if (!cefAvailable || !handlers.getToken()) return Promise.resolve();
    if (cefRecovery) return cefRecovery;

    const shutdown = cefShutdown;
    cefRecovery = (shutdown ?? Promise.resolve())
      .then(() => handlers.getCefLifecycleStatus())
      .then((status) => {
        if (status.running || getGameActivity() !== "running") return;
        return handlers.startCefLifecycle(handlers.getToken());
      })
      .then((status) => {
        if (status)
          console.info("[CEF] lifecycle recovered for running game", status);
      })
      .catch((error) => {
        console.warn(
          "[CEF] failed to recover lifecycle for running game",
          error,
        );
      })
      .finally(() => {
        cefRecovery = undefined;
      });
    return cefRecovery;
  };
  const shutdownCefForStoppedGame = (): Promise<void> => {
    if (!cefLifecycle) return Promise.resolve();
    if (cefShutdown) return cefShutdown;

    const recovery = cefRecovery;
    cefShutdown = (recovery ?? Promise.resolve())
      .then(() => {
        if (getGameActivity() !== "stopped") return;
        return handlers.shutdownCefLifecycle();
      })
      .then(() => {
        if (getGameActivity() === "stopped")
          console.info("[CEF] lifecycle stopped after game exit");
      })
      .catch((error) => {
        console.warn("[CEF] failed to stop lifecycle after game exit", error);
      })
      .finally(() => {
        cefShutdown = undefined;
      });
    return cefShutdown;
  };
  let previousGameActivity = getGameActivity();
  stopCefRecoveryListener = onGameActivityChanged((activity) => {
    const previous = previousGameActivity;
    previousGameActivity = activity;
    if (activity === "running") void recoverCefForRunningGame();
    // Only a game that was running can have exited. The first process scan
    // (unknown -> stopped) can land while Enter the Realm is starting the
    // in-game UI, which an unattended launcher does right after logging in.
    if (activity === "stopped" && previous === "running")
      void shutdownCefForStoppedGame();
  });
  const nativeApi: Win32Api | undefined =
    context.platform === "win32" ? createKoffiWin32Api() : undefined;
  const nativeChat = nativeApi ? new WindowsChatInput(nativeApi) : undefined;
  const requireWindowsNative = (): Win32Api => {
    if (!nativeApi)
      throw new Error("This native operation is only supported on Windows.");
    return nativeApi;
  };
  const currentDaocPid = async (): Promise<number> => {
    // Automation runs beside other clients: act on the game this launcher started.
    if (launcherAutomation.allowOtherClients && automationGamePid !== undefined)
      return automationGamePid;
    const running = findDaocProcess(await context.processes.list());
    if (running) return running.pid;
    const remembered = handlers.getDaocPid();
    if (remembered > 0) return remembered;
    throw new Error("Could not find a running DAoC process.");
  };
  const processIdentityQuery =
    context.platform === "win32" ? new PowerShellWmiQuery() : undefined;
  const escapeRegExp = (value: string): string =>
    value.replace(/[.*+?^${}()|[\]\\]/g, "\\$&");
  const commandLineHasToken = (commandLine: string, token: string): boolean =>
    new RegExp(`(?:^|\\s)"?${escapeRegExp(token)}"?(?=\\s|$)`, "iu").test(
      commandLine,
    );
  const findServerMatchedDaocPid = async (
    serverHost: string,
    port: number,
  ): Promise<number | undefined> => {
    if (!processIdentityQuery) return undefined;
    const expectedHost = serverHost.toLowerCase().includes("localhost")
      ? "127.0.0.1"
      : serverHost.trim();
    const rows = await processIdentityQuery.query(
      "SELECT ProcessId, Name, CommandLine FROM Win32_Process WHERE Name = 'game1127.dll'",
    );
    const candidates = rows.filter((row) => {
      const processId = Number(row.ProcessId);
      const name = String(row.Name ?? "").toLowerCase();
      const commandLine = String(row.CommandLine ?? "");
      return (
        Number.isInteger(processId) &&
        processId > 0 &&
        name === "game1127.dll" &&
        commandLineHasToken(commandLine, expectedHost) &&
        commandLineHasToken(commandLine, String(port))
      );
    });
    if (candidates.length > 1)
      throw new Error(
        `Multiple game1127.dll processes match ${expectedHost}:${port}; refusing to patch an ambiguous process.`,
      );
    return candidates.length === 1
      ? Number(candidates[0].ProcessId)
      : undefined;
  };
  // Wait for the selected serverâ€™s launch settings before patching a running client.
  let runtimePatchesAllowed = false;
  let launcherOwnedDaocPid: number | undefined;
  const launcherOwnedNameplatePid = async (): Promise<number> => {
    if (launcherOwnedDaocPid === undefined)
      throw new Error(
        "No launcher-owned game process is available for nameplate patching.",
      );
    const processes = await context.processes.list();
    const owned = processes.find(
      (record) =>
        record.pid === launcherOwnedDaocPid &&
        Boolean(findDaocProcess([record])),
    );
    if (!owned) {
      throw new Error(
        `Launcher-owned game process ${launcherOwnedDaocPid} is no longer running.`,
      );
    }
    return launcherOwnedDaocPid;
  };
  let nameplatePatchQueue: Promise<void> = Promise.resolve();
  const queueNameplatePatch = <T>(
    operation: () => T | PromiseLike<T>,
  ): Promise<T> => {
    const result = nameplatePatchQueue.then(operation, operation);
    nameplatePatchQueue = result.then(
      () => undefined,
      () => undefined,
    );
    return result;
  };
  const applyConfiguredNameplatePatch = async (reason: string) => {
    if (!runtimePatchesAllowed || context.platform !== "win32") return;
    try {
      const config = await handlers.getConfig();
      const options = config.uiOptions.nameplateDistancePatch;
      if (!options.enabled) return;
      if (launcherOwnedDaocPid === undefined) {
        console.info(
          "[Nameplate] skipped automatic patch; the running game was not launched by this launcher instance",
          { reason },
        );
        return;
      }

      // A matching executable name is not enough: another DAoC instance may
      // be connected to another server. Only patch a PID created by this
      // launcher instance.
      const processId = await launcherOwnedNameplatePid();
      const result = await queueNameplatePatch(() =>
        applyNameplatePatch(
          requireWindowsNative(),
          processId,
          options.monsterRange,
        ),
      );
      console.info("[Nameplate] configured patch applied", {
        reason,
        processId,
        monsterRange: result.monsterRange,
        refreshedMonsterEntries: result.refreshedMonsterEntries,
        status: result.status,
      });
    } catch (error) {
      console.warn("[Nameplate] configured patch could not be applied", {
        reason,
        error,
      });
    }
  };
  type LinuxRuntimePatchRequest = {
    charPatch?: readonly string[];
    buttonPatch?: readonly string[];
    monsterRange?: number;
  };
  let pendingLinuxRuntimePatch: LinuxRuntimePatchRequest | undefined;
  let linuxRuntimePatchQueue: Promise<void> = Promise.resolve();
  const queueLinuxRuntimePatch = (
    pid: number,
    request: LinuxRuntimePatchRequest,
  ): Promise<void> => {
    const apply = async () => {
      if (runtimePatchesAllowed) await handlers.patchLinuxGame(pid, request);
    };
    const operation = linuxRuntimePatchQueue.then(apply, apply);
    linuxRuntimePatchQueue = operation.then(
      () => undefined,
      () => undefined,
    );
    return operation;
  };
  const patchLinuxGameForActivity = async (
    reason: string,
    request: LinuxRuntimePatchRequest = pendingLinuxRuntimePatch ?? {},
  ): Promise<void> => {
    if (!runtimePatchesAllowed || context.platform !== "linux") return;
    const process = findDaocProcess(await context.processes.list());
    if (!process) {
      console.info("[LinuxPatch] no game1127.dll process found", { reason });
      return;
    }
    await queueLinuxRuntimePatch(process.pid, request);
    console.info("[LinuxPatch] runtime patch set applied", {
      reason,
      pid: process.pid,
    });
    if (pendingLinuxRuntimePatch === request)
      pendingLinuxRuntimePatch = undefined;
  };
  stopLinuxRuntimePatchListener = onGameActivityChanged((activity) => {
    if (
      activity === "running" &&
      context.platform === "linux" &&
      !launcherManagedGame
    )
      void patchLinuxGameForActivity("external or manual Linux game").catch(
        (error) => console.warn("[LinuxPatch] runtime patching failed", error),
      );
  });
  stopNameplatePatchListener = onGameActivityChanged((activity) => {
    if (activity === "stopped") runtimePatchesAllowed = false;
    if (activity === "running")
      void applyConfiguredNameplatePatch("game activity became running");
  });
  registerCommand("get_linux_runtime_status", () =>
    handlers.getLinuxRuntimeStatus(),
  );
  registerCommand("check_linux_wine_setup", (args) =>
    handlers.checkLinuxWineSetup({
      wineExecutable:
        typeof args.wineExecutable === "string" ? args.wineExecutable : null,
      winePrefix: typeof args.winePrefix === "string" ? args.winePrefix : null,
      gamePath: typeof args.gamePath === "string" ? args.gamePath : null,
      runWindowsRuntime: true,
    }),
  );
  registerCommand("get_launcher_log_path", () => getLogFilePath());
  registerCommand("open_launcher_log", () => shell.openPath(getLogFilePath()));
  registerCommand("get_launcher_config_path", () =>
    handlers.getLauncherConfigPath(),
  );
  registerCommand("get_config", () => handlers.getConfig());
  registerCommand("get_client_map_image", (args) =>
    handlers.getClientMapImage(Number(args.zoneId)),
  );
  registerCommand("bt_store_get", () => btStore.getSnapshot());
  registerCommand("bt_store_apply", (args) => btStore.apply(args.patches));
  registerCommand("set_config", async (args) => {
    const result = await handlers.setConfig(args.val as never);
    const activeConfig = await handlers.getConfig();
    // btmod reads btmod-weather.txt again when it changes, so a running game
    // picks up the weather quality setting within a couple of seconds. Sound
    // volume comes from the game's Ambient Sounds option in-game.
    if (CUSTOM_WEATHER_TREE_EFFECTS_ENABLED) {
      await writeWeatherSettings(activeConfig.gamePath, {
        quality: activeConfig.uiOptions.weatherEffectsLowCost ? "low" : "high",
        snow: activeConfig.uiOptions.snowEnabled !== false,
      }).catch((error) =>
        console.warn("[Weather] could not write the weather settings", error),
      );
    }
    if (activeConfig.uiOptions.mapSettings) {
      btStore.apply([
        {
          op: "add",
          path: ["mapSettings"],
          value: activeConfig.uiOptions.mapSettings,
        },
      ]);
    }
    sendRuntimeEvent(
      "btui-config-changed",
      args.val && typeof args.val === "object" && !Array.isArray(args.val)
        ? ((args.val as { uiOptions?: unknown }).uiOptions ?? {})
        : {},
    );
    if (getGameActivity() !== "running") {
      // Read the normalized config back, so a renderer that writes only the
      // deprecated presentation keys still lands on the in-game default.
      const active = setBtuiPresentation(
        activeConfig.uiOptions.btuiDisplayMode,
      );
      if (active.mode === "inGame") hideCompanionWindowsSafely();
      sendRuntimeEvent("btui-presentation-active", active, "launcher");
    }
    return result;
  });
  registerCommand("set_icon_version", (args) => {
    if (args.version !== "old" && args.version !== "new")
      throw new Error("Icon version must be 'old' or 'new'.");
    return handlers.setIconVersion(args.version);
  });
  registerCommand("save_floating_ui_position", (args) =>
    handlers.saveFloatingUiPosition(Number(args.x), Number(args.y)),
  );
  registerCommand("reset_floating_ui_position", () =>
    handlers.resetFloatingUiPosition(),
  );
  registerCommand("get_token", () => handlers.getToken());
  registerCommand("set_token", (args) => {
    handlers.setToken(typeof args.val === "string" ? args.val : "");
    // On launcher restart the process monitor and renderer token hydration can
    // complete in either order. Recover here as well as on the activity edge so
    // an already-running client is always rebound to this launcher's relay.
    if (getGameActivity() === "running") void recoverCefForRunningGame();
  });
  registerCommand("get_daoc_pid", () => handlers.getDaocPid());
  registerCommand("get_active_windows", () => handlers.getActiveWindows());
  registerCommand("set_active_windows", (args) =>
    handlers.setActiveWindows(
      Array.isArray(args.val)
        ? args.val.filter((value): value is string => typeof value === "string")
        : [],
    ),
  );
  registerCommand("is_camelot_exe_running", () =>
    handlers.isCamelotExeRunning(),
  );
  registerCommand("get_zone_bounds", (args) =>
    handlers.getZoneBounds(Number(args.zoneId)),
  );
  registerCommand("get_all_zone_bounds", () => handlers.getAllZoneBounds());
  registerCommand("handle_live_spec_swap", (args) =>
    handlers.handleLiveSpecSwap(
      {
        characterName: String(args.characterName),
        previousSpecSwapId: Number(args.previousSpecSwapId),
        newSpecSwapId: Number(args.newSpecSwapId),
        swapId: String(args.swapId),
        spellRenames: readSpellRenames(args.spellRenames),
      },
      args.phase as "prepare" | "reload" | "abort",
    ),
  );
  registerCommand("handle_spec_swap_ini", (args) =>
    handlers.handleSpecSwapIni(
      typeof args.characterName === "string" ? args.characterName : "",
      Number(args.previousSpecSwapId),
      Number(args.newSpecSwapId),
      typeof args.directory === "string" ? args.directory : undefined,
      typeof args.swapId === "string" ? args.swapId : undefined,
    ),
  );
  registerCommand("list_panel_snapshots", () => handlers.listPanelSnapshots());
  registerCommand("rename_panel_snapshot", (args) =>
    handlers.renamePanelSnapshot(
      typeof args.snapshotName === "string" ? args.snapshotName : "",
      typeof args.displayName === "string" ? args.displayName : "",
    ),
  );
  registerCommand("delete_panel_snapshot", (args) =>
    handlers.deletePanelSnapshot(
      typeof args.snapshotName === "string" ? args.snapshotName : "",
    ),
  );
  registerCommand("get_game_keyboard", () => handlers.readGameKeyboard());
  registerCommand("set_game_keyboard", (args) =>
    handlers.writeGameKeyboard(args.keyboard),
  );
  registerCommand("snapshot_character_panels", (args) =>
    handlers.snapshotCharacterPanels(
      typeof args.characterName === "string" ? args.characterName : "",
      Array.isArray(args.sections)
        ? args.sections.filter((s): s is string => typeof s === "string")
        : undefined,
      typeof args.displayName === "string" ? args.displayName : undefined,
      typeof args.liveCharacter === "string" ? args.liveCharacter : undefined,
    ),
  );
  registerCommand("get_ini_copy_state", (args) =>
    handlers.getIniCopyState(
      typeof args.liveCharacter === "string" ? args.liveCharacter : undefined,
    ),
  );
  registerCommand("copy_ini_settings", (args) => {
    const source = args.source as {
      kind?: unknown;
      name?: unknown;
      version?: unknown;
    } | null;
    if (
      !source ||
      (source.kind !== "character" &&
        source.kind !== "snapshot" &&
        source.kind !== "history") ||
      typeof source.name !== "string" ||
      (source.kind === "history" && typeof source.version !== "string")
    )
      throw new Error("Choose what to copy from.");
    const strings = (value: unknown) =>
      Array.isArray(value)
        ? value.filter((s): s is string => typeof s === "string")
        : [];
    return handlers.copyIniSettings({
      source:
        source.kind === "history"
          ? {
              kind: "history",
              name: source.name,
              version: String(source.version),
            }
          : { kind: source.kind, name: source.name },
      sections: strings(args.sections),
      targets: strings(args.targets),
      liveCharacter:
        typeof args.liveCharacter === "string" ? args.liveCharacter : undefined,
    });
  });
  registerCommand("undo_ini_copy", (args) =>
    handlers.undoIniCopy(
      typeof args.backupId === "string" ? args.backupId : "",
      typeof args.liveCharacter === "string" ? args.liveCharacter : undefined,
    ),
  );
  registerCommand("list_ini_history", (args) =>
    handlers.listIniHistory(
      typeof args.character === "string" ? args.character : "",
    ),
  );
  registerCommand("create_ini_group", (args) => {
    const strings = (value: unknown) =>
      Array.isArray(value)
        ? value.filter((s): s is string => typeof s === "string")
        : [];
    return handlers.createIniGroup({
      source: typeof args.source === "string" ? args.source : "",
      members: strings(args.members),
      sections: strings(args.sections),
      includeNew: args.includeNew === true,
      liveCharacter:
        typeof args.liveCharacter === "string" ? args.liveCharacter : undefined,
    });
  });
  registerCommand("remove_ini_group", (args) =>
    handlers.removeIniGroup(typeof args.id === "string" ? args.id : ""),
  );
  registerCommand("remove_ini_group_member", (args) =>
    handlers.removeIniGroupMember(
      typeof args.id === "string" ? args.id : "",
      typeof args.member === "string" ? args.member : "",
    ),
  );
  registerCommand("set_ini_group_include_new", (args) =>
    handlers.setIniGroupIncludeNew(
      typeof args.id === "string" ? args.id : "",
      args.includeNew === true,
    ),
  );
  registerCommand("export_ini_share_code", (args) => {
    const source = args.source as {
      kind?: unknown;
      name?: unknown;
      version?: unknown;
    } | null;
    if (!source || typeof source.name !== "string")
      throw new Error("Choose what to share.");
    const parsed: IniCopySource | null =
      source.kind === "character" || source.kind === "snapshot"
        ? { kind: source.kind, name: source.name }
        : source.kind === "history" && typeof source.version === "string"
          ? {
              kind: "history" as const,
              name: source.name,
              version: source.version,
            }
          : null;
    if (!parsed) throw new Error("Choose what to share.");
    return handlers.exportIniShareCode({
      source: parsed,
      sections: Array.isArray(args.sections)
        ? args.sections.filter((s): s is string => typeof s === "string")
        : [],
      liveCharacter:
        typeof args.liveCharacter === "string" ? args.liveCharacter : undefined,
    });
  });
  registerCommand("preview_ini_share_code", (args) =>
    handlers.previewIniShareCode(
      typeof args.code === "string" ? args.code : "",
    ),
  );
  registerCommand("import_ini_share_code", (args) =>
    handlers.importIniShareCode(
      typeof args.code === "string" ? args.code : "",
      typeof args.displayName === "string" ? args.displayName : "",
    ),
  );
  registerCommand("get_new_character_panel_default_status", () =>
    handlers.getNewCharacterPanelDefaultStatus(),
  );
  registerCommand("save_new_character_panel_default", (args) =>
    handlers.saveNewCharacterPanelDefault(
      typeof args.characterName === "string" ? args.characterName : "",
    ),
  );
  registerCommand("restore_new_character_panel_default", () =>
    handlers.restoreNewCharacterPanelDefault(),
  );
  registerCommand("cancel_chat_log_watch", () => handlers.cancelChatLogWatch());
  registerCommand("watch_chat_log_for_item", (args) => {
    if (typeof args.file !== "string")
      throw new Error("Chat log path is required by the Node runtime");
    return handlers.watchChatLogForItem(args.file);
  });
  registerCommand("get_hwid", (args) =>
    handlers.getHwid(typeof args.key === "string" ? args.key : ""),
  );
  registerCommand("get_client_version", (args) => {
    if (typeof args.gamePath !== "string")
      throw new TypeError("gamePath must be a string");
    return handlers.getClientVersion(args.gamePath);
  });
  registerCommand("install_game", async () => {
    const onProgress = (progress: ClientOperationProgress) => {
      console.info("[Client install] progress", progress);
      if (progress.event === "install-status")
        sendRuntimeEvent("install-game-status", progress.status, "launcher");
    };
    const controller = new AbortController();
    clientOperationControllers.add(controller);
    try {
      return await runClientOperationWithElevation({
        normal: () => handlers.installGame(onProgress, controller.signal),
        elevated: { kind: "install_game" },
        signal: controller.signal,
        onProgress,
      });
    } finally {
      clientOperationControllers.delete(controller);
    }
  });
  registerCommand("patch_client", async () => {
    const controller = new AbortController();
    clientOperationControllers.add(controller);
    try {
      return await runClientOperationWithElevation({
        normal: () => handlers.patchClient(undefined, controller.signal),
        elevated: { kind: "patch_client" },
        signal: controller.signal,
      });
    } finally {
      clientOperationControllers.delete(controller);
    }
  });
  registerCommand("check_live_client", async (_args, sender) => {
    const senderWindow = senderWindowByWebContents(sender.senderId);
    if (!senderWindow)
      throw new Error("Live client check sender is unavailable");
    livePreflightControllers
      .get(sender.senderId)
      ?.abort(new Error("Live client preflight superseded"));
    const controller = new AbortController();
    livePreflightControllers.set(sender.senderId, controller);
    const abort = () =>
      controller.abort(new Error("Live client check window closed"));
    senderWindow.webContents.once("destroyed", abort);
    const startedAt = Date.now();
    let lastProgressSentAt = 0;
    let lastProgressPercent = -1;
    console.info("[Client preflight] started");
    const onProgress = (progress: LiveClientVerificationProgress) => {
      if (livePreflightControllers.get(sender.senderId) !== controller) return;
      const now = Date.now();
      const terminal =
        progress.phase === "verifying" &&
        progress.checkedFiles >= progress.totalFiles;
      const percent =
        progress.phase === "verifying" && progress.totalFiles > 0
          ? Math.floor((progress.checkedFiles / progress.totalFiles) * 100)
          : -1;
      const crossedMilestone =
        percent >= 0 && percent >= lastProgressPercent + 5;
      const enteredVerification =
        progress.phase === "verifying" && lastProgressPercent < 0;
      if (
        terminal ||
        enteredVerification ||
        crossedMilestone ||
        now - lastProgressSentAt >= 250
      ) {
        lastProgressSentAt = now;
        if (percent >= 0) lastProgressPercent = percent;
        sendRuntimeEvent("client-preflight-progress", progress, "launcher");
      }
    };
    try {
      const result = await handlers.checkLiveClient(
        controller.signal,
        onProgress,
      );
      console.info("[Client preflight] completed", {
        ...result,
        durationMs: Date.now() - startedAt,
      });
      return result;
    } catch (error) {
      console.error("[Client preflight] failed", {
        durationMs: Date.now() - startedAt,
        error,
      });
      throw error;
    } finally {
      senderWindow.webContents.removeListener("destroyed", abort);
      if (livePreflightControllers.get(sender.senderId) === controller)
        livePreflightControllers.delete(sender.senderId);
    }
  });
  registerCommand("client_update", async (args, sender) => {
    if (typeof args.channelId !== "string")
      throw new TypeError("channelId must be a string");
    const mode =
      args.mode === "installing" ||
      args.mode === "repairing" ||
      args.mode === "entering-realm"
        ? args.mode
        : "installing";
    const controller = new AbortController();
    const senderWindow = senderWindowByWebContents(sender.senderId);
    if (!senderWindow) throw new Error("Client update sender is unavailable");
    clientOperationControllers.add(controller);
    const abort = () =>
      controller.abort(new Error("Client update window closed"));
    senderWindow.webContents.once("destroyed", abort);
    // The elevated worker may consume the prepared plan from launcher-owned
    // metadata. Keep its integrity key in memory/environment only; never put
    // it in the writable job file.
    const preparedPlanKey = randomBytes(32).toString("hex");
    let lastVerificationProgressSentAt = 0;
    let lastVerificationProgressPercent = -1;
    const onProgress = (progress: ClientOperationProgress) => {
      if (progress.event === "stage") {
        // An access-denied retry starts the client operation in the elevated
        // worker from the beginning. Do not let verification throttling from
        // the failed normal attempt suppress the worker's initial progress.
        lastVerificationProgressSentAt = 0;
        lastVerificationProgressPercent = -1;
        dispatchProgressChannel(args.channelId as string, {
          event: "stage",
          data: { stage: progress.stage },
        });
      } else if (progress.event === "verification") {
        const now = Date.now();
        const terminal =
          progress.phase === "verifying" &&
          progress.checkedFiles >= progress.totalFiles;
        const percent =
          progress.phase === "verifying" && progress.totalFiles > 0
            ? Math.floor((progress.checkedFiles / progress.totalFiles) * 100)
            : -1;
        const crossedMilestone =
          percent >= 0 && percent >= lastVerificationProgressPercent + 5;
        const enteredVerification =
          progress.phase === "verifying" && lastVerificationProgressPercent < 0;
        if (
          !terminal &&
          !enteredVerification &&
          !crossedMilestone &&
          now - lastVerificationProgressSentAt < 250
        )
          return;
        lastVerificationProgressSentAt = now;
        if (percent >= 0) lastVerificationProgressPercent = percent;
        dispatchProgressChannel(args.channelId as string, {
          event: "verification",
          data: {
            phase: progress.phase,
            checkedFiles: progress.checkedFiles,
            totalFiles: progress.totalFiles,
            currentFile: progress.currentFile,
          },
        });
      } else if (progress.event === "scanning") {
        dispatchProgressChannel(args.channelId as string, {
          event: "scanning",
          data: {
            file: progress.file,
            fileNumber: progress.fileNumber,
            total: progress.total,
          },
        });
      } else if (progress.event === "download-plan") {
        dispatchProgressChannel(args.channelId as string, {
          event: "download-plan",
          data: {
            files: progress.files,
            totalBytes: progress.totalBytes,
          },
        });
      } else if (progress.event === "started") {
        dispatchProgressChannel(args.channelId as string, {
          event: "started",
          data: {
            file: progress.file,
            fileNumber: progress.fileNumber,
            total: progress.total,
            contentLength: progress.contentLength,
            stage: progress.stage,
          },
        });
      } else if (progress.event === "progress") {
        dispatchProgressChannel(args.channelId as string, {
          event: "progress",
          data: {
            file: progress.file,
            downloaded: progress.downloaded,
            contentLength: progress.contentLength,
          },
        });
      } else if (progress.event === "finished") {
        dispatchProgressChannel(args.channelId as string, {
          event: "finished",
          data: {
            file: progress.file,
            fileNumber: progress.fileNumber,
            total: progress.total,
            contentLength: progress.contentLength,
            success: progress.success,
          },
        });
      }
    };
    try {
      return await runClientOperationWithElevation({
        normal: () =>
          handlers.clientUpdate(
            onProgress,
            controller.signal,
            mode,
            preparedPlanKey,
            false,
          ),
        elevated: { kind: "client_update", mode },
        signal: controller.signal,
        onProgress,
        preparedPlanKey,
        onElevatedRetry: () =>
          onProgress({ event: "stage", stage: "Installing" }),
      });
    } finally {
      dispatchProgressChannel(args.channelId as string, { event: "complete" });
      senderWindow.webContents.removeListener("destroyed", abort);
      clientOperationControllers.delete(controller);
    }
  });
  registerCommand("apply_nameplate_distance_patch", async (args) => {
    if (!runtimePatchesAllowed) return null;
    const monsterRange =
      typeof args.monsterRange === "number" ? args.monsterRange : 1200;
    if (context.platform === "linux") {
      await queueLinuxRuntimePatch(await currentDaocPid(), { monsterRange });
      return { status: "patched through Linux process memory", monsterRange };
    }
    return queueNameplatePatch(async () =>
      applyNameplatePatch(
        requireWindowsNative(),
        await launcherOwnedNameplatePid(),
        monsterRange,
      ),
    );
  });
  registerCommand(
    "apply_nameplate_distance_patch_for_client_state",
    async (args) => {
      if (!runtimePatchesAllowed) return null;
      const clientState = Number(args.clientState);
      if (!handlers.shouldApplyNameplateForClientState(clientState))
        return null;
      const config = await handlers.getConfig();
      const monsterRange = config.uiOptions.nameplateDistancePatch.monsterRange;
      if (context.platform === "linux") {
        await queueLinuxRuntimePatch(await currentDaocPid(), { monsterRange });
        return { status: "patched through Linux process memory", monsterRange };
      }
      return queueNameplatePatch(async () =>
        applyNameplatePatch(
          requireWindowsNative(),
          await launcherOwnedNameplatePid(),
          monsterRange,
        ),
      );
    },
  );
  registerCommand("get_chat_input_top_y", async () =>
    nativeChat ? nativeChat.getTopY(await currentDaocPid()) : null,
  );
  registerCommand("find_chat_input_text_address", async (args) => {
    if (!nativeChat) return null;
    if (typeof args.probe !== "string" || !args.probe.trim()) return null;
    return nativeChat.findTextAddress(
      await currentDaocPid(),
      args.probe.trim(),
    );
  });
  registerCommand("get_chat_input_text_address", async () =>
    nativeChat ? nativeChat.getTextAddress(await currentDaocPid()) : null,
  );
  registerCommand("read_chat_input_text", async (args) => {
    if (!nativeChat) return "";
    const address = Number(args.address);
    const encoding = args.encoding;
    if (!Number.isSafeInteger(address) || address <= 0)
      throw new TypeError("address must be a positive safe integer");
    if (encoding !== "latin1" && encoding !== "utf16")
      throw new TypeError("encoding must be latin1 or utf16");
    const maxChars = args.maxChars === undefined ? 256 : Number(args.maxChars);
    return nativeChat.readText(
      await currentDaocPid(),
      BigInt(address),
      encoding,
      maxChars,
    );
  });
  registerCommand("write_chat_input_text", async (args) => {
    if (!nativeChat)
      throw new Error(
        "Chat input memory writing is only supported on Windows.",
      );
    const address = Number(args.address);
    const encoding = args.encoding as ChatTextEncoding;
    const text = args.text;
    const capacityChars = Number(args.capacityChars);
    if (!Number.isSafeInteger(address) || address <= 0)
      throw new TypeError("address must be a positive safe integer");
    if (encoding !== "latin1" && encoding !== "utf16")
      throw new TypeError("encoding must be latin1 or utf16");
    if (typeof text !== "string") throw new TypeError("text must be a string");
    nativeChat.writeText(
      await currentDaocPid(),
      BigInt(address),
      text,
      encoding,
      capacityChars,
    );
  });
  registerCommand("run_command", async (args) => {
    const values = Array.isArray(args.args)
      ? args.args.filter((value): value is string => typeof value === "string")
      : [];
    if (values.length < 4) throw new Error("Invalid DAoC launch arguments");
    // Automation runs beside clients it did not start, other accounts on the
    // same server included: it only ever attaches to the game it started.
    const gameAlreadyRunning =
      context.platform === "win32"
        ? launcherAutomation.allowOtherClients
          ? automationGamePid !== undefined &&
            (await context.processes.list()).some(
              (record) =>
                record.pid === automationGamePid &&
                Boolean(findDaocProcess([record])),
            )
          : Boolean(findDaocProcess(await context.processes.list()))
        : await handlers.isCamelotExeRunning();
    const config = await handlers.getConfig();
    // Off when the server says so, or when the player turned runtime patches
    // off in Launcher Settings > Mac (Parallels).
    const disableRuntimePatches =
      args.disableRuntimePatches === true ||
      config.uiOptions.runtimePatchesEnabled === false;
    // GM accounts only (the renderer reads the login's privilege level).
    const weatherCommandsAllowed = args.weatherCommandsAllowed === true;
    runtimePatchesAllowed = !disableRuntimePatches;
    const linuxPatchRequest = {
      charPatch: Array.isArray(args.charSelectCombos)
        ? args.charSelectCombos.filter(
            (value): value is string => typeof value === "string",
          )
        : [],
      buttonPatch: Array.isArray(args.classButtons)
        ? args.classButtons.filter(
            (value): value is string => typeof value === "string",
          )
        : [],
      monsterRange: config.uiOptions.nameplateDistancePatch.enabled
        ? config.uiOptions.nameplateDistancePatch.monsterRange
        : undefined,
    };
    setBtuiPresentation(config.uiOptions.btuiDisplayMode);
    const useCefInGame = cefActive();
    const useNativeChatBridge = cefAvailable;
    if (useCefInGame) hideCompanionWindowsSafely();
    sendRuntimeEvent(
      "btui-presentation-active",
      { mode: getBtuiPresentationMode() },
      "launcher",
    );
    console.info("[Game launch] starting", {
      gamePath: values[0],
      ip_port: `${values[1]}:10300`,
      cefEnabled: useCefInGame,
      hasCharacter: Boolean(values[4]),
      realm: values[5],
    });
    if (context.platform === "linux") {
      linuxWineCommand =
        config.uiOptions.linuxWineExecutable?.trim() ||
        process.env.BT_LAUNCHER_WINE_BINARY?.trim() ||
        "wine";
      const winePrefix =
        config.uiOptions.linuxWinePrefix?.trim() ||
        process.env.WINEPREFIX?.trim();
      linuxWineEnvironment = {
        ...process.env,
        ...(winePrefix ? { WINEPREFIX: winePrefix } : {}),
        // CEF emits thousands of Wine fixme lines during normal operation.
        // Keep launcher logs actionable unless the player explicitly opted
        // into Wine diagnostics before starting the launcher.
        WINEDEBUG: process.env.WINEDEBUG?.trim() || "-all",
      };
      console.info("[Linux Wine] resolved shared runtime", {
        executable: linuxWineCommand,
        winePrefix: winePrefix || "Wine default prefix",
      });
    }
    if (gameAlreadyRunning) {
      // This process was not created by this launch request, so the low-rate
      // external-process fallback remains responsible for noticing its exit.
      if (context.platform === "win32") {
        if (launcherOwnedDaocPid === undefined) {
          const matchedPid = await findServerMatchedDaocPid(values[1], 10300);
          if (matchedPid === undefined)
            throw new Error(
              "A game1127.dll process is already running, but it does not match the Blackthorn server. Close that client before launching.",
            );
          launcherOwnedDaocPid = matchedPid;
        } else {
          await launcherOwnedNameplatePid();
        }
      }
      if (context.platform === "linux")
        await patchLinuxGameForActivity(
          "attached to already-running Linux game",
          linuxPatchRequest,
        );
      setManagedGameActivity(false);
      setGameActivity("running");
      await applyConfiguredNameplatePatch("attached to already-running game");
      hideLauncherForGame();
      if (
        context.platform === "win32" &&
        getBtuiPresentationMode() === "companion" &&
        launcherOwnedDaocPid !== undefined
      )
        void focusGameProcessWhenReady(launcherOwnedDaocPid);
      if (useNativeChatBridge) {
        const cefStatus = await withLauncherStage(
          "Starting the in-game UI runtime",
          () => handlers.startCefLifecycle(handlers.getToken()),
        );
        console.info("[CEF] lifecycle attached to running game", cefStatus);
        return "Attached BTUI to running game";
      }
      await cefLifecycle
        ?.shutdown()
        .catch((error) =>
          console.warn("[CEF] could not stop inactive in-game renderer", error),
        );
      return "Game already running";
    }
    if (context.platform === "win32") {
      const compatibility = await applyWindowsGameCompatibility(values[0], {
        processes: context.processes,
        environment: context.environment,
      });
      console.info("[Windows compatibility] per-game launch settings", {
        gamePath: compatibility.gamePath,
        arm64ChpeDisabled: compatibility.arm64ChpeDisabled,
        highPerformanceGpu: compatibility.highPerformanceGpu,
      });
      if (compatibility.errors.length > 0)
        console.warn(
          "[Windows compatibility] could not apply every per-game setting",
          compatibility.errors,
        );
    }
    if (context.platform === "linux") {
      const preflight = await handlers.checkLinuxWineSetup({
        wineExecutable: config.uiOptions.linuxWineExecutable,
        winePrefix: config.uiOptions.linuxWinePrefix,
        gamePath: config.gamePath,
        // Initialize and exercise the selected prefix before starting CEF.
        // A brand-new Wine prefix can otherwise take longer than the CEF
        // control handshake and make the first launch fail spuriously.
        runWindowsRuntime: true,
      });
      if (!preflight.ready) {
        const failures = preflight.checks
          .filter((check) => check.status === "fail")
          .map((check) => check.message);
        throw new Error(
          `Linux Wine setup needs attention before launch: ${failures.join(" ")}`,
        );
      }
    }
    if (useNativeChatBridge) {
      await withLauncherStage("Installing the in-game UI bridge", () =>
        installDevelopmentBridgeOverride(values[0]),
      );
    }
    let cefRuntime: string | undefined;
    let cefBridgeRegistryPath: string | undefined;
    if (useNativeChatBridge) {
      const cefStatus = await withLauncherStage(
        "Starting the in-game UI runtime",
        () => handlers.startCefLifecycle(handlers.getToken()),
      );
      cefRuntime = cefStatus.runtime;
      cefBridgeRegistryPath = cefStatus.bridgeRegistryPath;
      // The native Windows launch inherits this process's environment block,
      // which is how the self-loaded bridge finds the session registry. A game
      // started without the launcher inherits nothing and stays dark.
      if (cefBridgeRegistryPath)
        process.env.BTUI_MVP_REGISTRY_PATH = cefBridgeRegistryPath;
      else delete process.env.BTUI_MVP_REGISTRY_PATH;
      console.info("[CEF] lifecycle ready before game launch", cefStatus);
    } else {
      delete process.env.BTUI_MVP_REGISTRY_PATH;
      await cefLifecycle
        ?.shutdown()
        .catch((error) =>
          console.warn("[CEF] could not stop inactive in-game renderer", error),
        );

      // If the CEF bridge is explicitly disabled, Linux automatic
      // game launch still uses btui_game_launcher.exe to start and monitor
      // DAoC through Wine. That helper is distributed with the runtime, so
      // prepare the runtime without starting CEF itself.
      const customLinuxCommand =
        config.uiOptions.linuxGameCustomCommand?.trim();
      if (context.platform === "linux" && !customLinuxCommand) {
        if (!cefLifecycle)
          throw new Error(
            "The Linux game-launch helper is unavailable. Enable the Linux runtime or configure a custom Wine command.",
          );
        cefRuntime = await withLauncherStage(
          "Preparing the Linux game launcher",
          () => handlers.prepareCefRuntime(),
        );
        console.info("[Linux] game-launch helper runtime ready", {
          runtime: cefRuntime,
        });
      }
    }
    if (CUSTOM_WEATHER_TREE_EFFECTS_ENABLED) {
      await writeWeatherSettings(path.dirname(values[0]), {
        quality: config.uiOptions.weatherEffectsLowCost ? "low" : "high",
        snow: config.uiOptions.snowEnabled !== false,
      }).catch((error) =>
        console.warn("[Weather] could not write the weather settings", error),
      );
    }
    const statsPanelDllPath = resolveStatsPanelDll(
      config.uiOptions,
      cefRuntime,
    );
    const runtimePatchStartExports = statsPanelStartExports({
      ...config.uiOptions,
      weatherCommandsAllowed,
    });
    console.info("[Game launch] runtime patch DLL selected", {
      path: statsPanelDllPath ?? null,
      exports: runtimePatchStartExports,
      developmentOverride: process.env.BTUI_STATS_PANEL_DEV_DLL ?? null,
    });
    if (runtimePatchStartExports.length > 0 && !statsPanelDllPath) {
      console.warn(
        "[Game launch] runtime patch DLL is unavailable; weather and tree effects will not start",
        {
          runtime: cefRuntime,
          override: process.env.BTUI_STATS_PANEL_DEV_DLL,
          exports: runtimePatchStartExports,
        },
      );
    }
    const gameStartedAt = new Date();
    if (nativeApi) {
      const iconPath = await withLauncherStage(
        "Preparing the game launch icon",
        materializeEmbeddedGameIcon,
      );
      const launch = await withLauncherStage(
        "Creating and preparing the DAoC process",
        () =>
          launchWindowsGameSuspended(nativeApi, {
            gamePath: values[0],
            ip: values[1],
            disableRuntimePatches,
            port: 10300,
            account: values[2],
            password: values[3],
            character: values[4],
            realm: values[5],
            iconPath,
            monsterRange: linuxPatchRequest.monsterRange,
            charSelectOffsets: Array.isArray(args.charSelectCombos)
              ? args.charSelectCombos
              : [],
            classButtonOffsets: Array.isArray(args.classButtons)
              ? args.classButtons
              : [],
            btuiRegistryPath: cefBridgeRegistryPath,
            launcherConfigPath: handlers.getLauncherConfigPath(),
            clipboardPasteEnabled: config.uiOptions.clipboardPasteEnabled,
            itemTooltipsEnabled: config.uiOptions.itemTooltipsEnabled,
            statsPanelDllPath,
            statsPanelStartExports: runtimePatchStartExports,
            allowManyInstances: launcherAutomation.allowOtherClients,
          }),
      );
      launcherOwnedDaocPid = launch.processId;
      automationGamePid = launch.processId;
      console.info("[Game launch] DAoC process created", {
        pid: launch.processId,
      });
      setManagedGameActivity(true);
      setGameActivity("running");
      hideLauncherForGame();
      if (getBtuiPresentationMode() === "companion")
        void focusGameProcessWhenReady(launch.processId);
      void launch.exit.then(
        (exitCode) => {
          void recordGameExit({
            processId: launch.processId,
            executable: values[0],
            startedAt: gameStartedAt,
            exitCode,
            platform: context.platform,
            logger: console,
            gameDirectory: path.dirname(values[0]),
          }).catch((error) =>
            console.warn("[Game crash] diagnostics could not be recorded", {
              processId: launch.processId,
              error,
            }),
          );
          if (launcherOwnedDaocPid === launch.processId)
            launcherOwnedDaocPid = undefined;
          // Native Windows launches expose the actual game process handle, so
          // restore the launcher immediately instead of waiting for tasklist.
          setManagedGameActivity(false);
          setGameActivity("stopped");
          if (launcherAutomation.quitWithGame) app.quit();
        },
        (error) => {
          if (launcherOwnedDaocPid === launch.processId)
            launcherOwnedDaocPid = undefined;
          console.warn("DAoC process exit watcher failed", error);
          setManagedGameActivity(false);
          setGameActivity("stopped");
        },
      );
      return "Game started";
    }
    const result = await withLauncherStage("Starting DAoC through Wine", () =>
      handlers.launchDaoc({
        gamePath: values[0],
        ip: values[1],
        disableRuntimePatches,
        port: 10300,
        account: values[2],
        password: values[3],
        character: values[4],
        realm: values[5],
        charPatch: linuxPatchRequest.charPatch,
        buttonPatch: linuxPatchRequest.buttonPatch,
        monsterRange: linuxPatchRequest.monsterRange,
        customCommand: config.uiOptions.linuxGameCustomCommand,
        wineExecutable: config.uiOptions.linuxWineExecutable,
        winePrefix: config.uiOptions.linuxWinePrefix,
        linuxLauncherHelper: cefRuntime
          ? path.join(cefRuntime, "btui_game_launcher.exe")
          : undefined,
        btuiRegistryPath: cefBridgeRegistryPath,
        launcherConfigPath: handlers.getLauncherConfigPath(),
        clipboardPasteEnabled: config.uiOptions.clipboardPasteEnabled,
        statsPanelScaleEnabled: config.uiOptions.statsPanelScaleEnabled,
        legacyIconsEnabled: config.uiOptions.legacyIconsEnabled,
        weatherEnabled: config.uiOptions.weatherEnabled,
        characterSelectEnabled: config.uiOptions.characterSelectEnabled,
        itemTooltipsEnabled: config.uiOptions.itemTooltipsEnabled,
        weatherCommandsAllowed,
      }),
    );
    setManagedGameActivity(true);
    setGameActivity("running");
    hideLauncherForGame();
    if (getBtuiPresentationMode() === "companion") {
      const focusPid = launcherOwnedDaocPid;
      if (focusPid !== undefined) void focusGameProcessWhenReady(focusPid);
    }
    let gameDetected = false;
    let gameProcessId: number | undefined;
    const customLinuxCommand = config.uiOptions.linuxGameCustomCommand?.trim();
    if (context.platform === "linux" && !customLinuxCommand) {
      // The bundled Linux helper waits on the real DAoC child before it exits.
      // Its exit event is therefore the game lifecycle signal; no process scan
      // is needed while a launcher-owned game is active.
      result.runner.once("exit", (exitCode, signal) => {
        if (!gameDetected) return;
        if (gameProcessId !== undefined)
          void recordGameExit({
            processId: gameProcessId,
            executable: values[0],
            startedAt: gameStartedAt,
            exitCode,
            signal,
            platform: context.platform,
            logger: console,
            gameDirectory: path.dirname(values[0]),
          }).catch((error) =>
            console.warn("[Game crash] diagnostics could not be recorded", {
              processId: gameProcessId,
              error,
            }),
          );
        setManagedGameActivity(false);
        setGameActivity("stopped");
      });
      result.runner.once("error", () => {
        if (!gameDetected) return;
        setManagedGameActivity(false);
        setGameActivity("stopped");
      });
    }
    void result.game.then(
      (record) => {
        gameDetected = true;
        gameProcessId = record.pid;
        setGameActivity("running");
        // A user-provided Linux command may detach Wine from its shell. Keep
        // the low-rate external-process fallback enabled for that case; the
        // bundled helper is the path with a reliable runner exit signal.
        if (customLinuxCommand) setManagedGameActivity(false);
      },
      (error) => {
        const message =
          error instanceof Error
            ? error.message
            : "DAoC did not start successfully.";
        console.warn("DAoC process detection failed", error);
        setManagedGameActivity(false);
        setGameActivity("stopped");
        sendRuntimeEvent(
          "game-launch-failed",
          {
            message,
            logPath: getLogFilePath(),
          },
          "launcher",
        );
      },
    );
    return "Game started";
  });
  registerCommand("prepare_cef_runtime", async () => {
    if (!cefActive() || !cefLifecycle) return { enabled: false };
    const runtime = await withLauncherStage(
      "Preparing the in-game UI runtime",
      () => handlers.prepareCefRuntime(),
    );
    return { enabled: true, runtime };
  });
  registerCommand("request_cef_window", async (args) => {
    const windowKey = typeof args.windowKey === "string" ? args.windowKey : "";
    const action =
      args.action === "hide" || args.action === "toggle" ? args.action : "show";
    console.info("[CEF] window requested", {
      windowKey,
      action,
      cefEnabled: cefActive(),
    });
    if (!cefActive()) throw new Error("CEF in-game mode is not active.");
    await handlers.controlCefWindow(windowKey, action);
    console.info("[CEF] window command completed", { windowKey, action });
  });
  registerCommand("get_btui_window_backend", () =>
    cefActive() ? "cef" : "companion",
  );
  registerCommand("hide_all_cef_windows", async () => {
    if (!cefActive()) throw new Error("CEF in-game mode is not active.");
    const hidden = await handlers.hideAllCefWindows();
    console.info("[CEF] hid all windows", { hidden });
    return hidden;
  });

  // Keep game-process identity caching only for the launch-time focus handoff.
  // Companion panels themselves never poll foreground state: polling was able
  // to hide a panel while it was being opened or interacted with, and could
  // race the native input transition on Windows.
  const nativeWindowControl = nativeApi
    ? new WindowsWindowControl(nativeApi)
    : undefined;
  const gamePidCacheTtlMs = 5_000;
  let gamePidCacheAt = 0;
  let gamePidCache: readonly number[] = [];
  const focusGameProcessWhenReady = async (pid: number): Promise<void> => {
    if (context.platform !== "win32" || !nativeWindowControl) return;

    const deadline = Date.now() + 10_000;
    let lastError: unknown;
    while (Date.now() < deadline) {
      let candidates: readonly number[] = [pid];
      try {
        // The process returned by CreateProcessW is normally the visible
        // client, but a launcher/helper chain can leave the visible top-level
        // window on another matching game PID. Keep the original PID first
        // for ownership, then try every currently detected game process.
        candidates = [...new Set([pid, ...(await getGamePids())])];
      } catch (error) {
        lastError = error;
      }
      for (const candidate of candidates) {
        try {
          if (
            nativeWindowControl.focusProcess(candidate) &&
            nativeWindowControl.isProcessForeground(candidate)
          )
            return;
        } catch (error) {
          lastError = error;
        }
      }
      await new Promise<void>((resolve) => setTimeout(resolve, 50));
    }
    console.warn("[Game focus] could not focus DAoC after launch", {
      pid,
      error: lastError,
    });
  };
  const getGamePids = async (): Promise<readonly number[]> => {
    const now = Date.now();
    if (now - gamePidCacheAt < gamePidCacheTtlMs) return gamePidCache;
    const records = await context.processes.list();
    gamePidCache = findGameProcesses(records).map((record) => record.pid);
    gamePidCacheAt = now;
    return gamePidCache;
  };
  const stopGamePidCacheListener = onGameActivityChanged(() => {
    // A new/ended game process invalidates the long-lived identity cache.
    gamePidCacheAt = 0;
  });
  stopCompanionLifecycleListener = () => {
    stopGamePidCacheListener();
    stopCompanionGameLifecycleListener();
  };

  const stopCompanionGameLifecycleListener = onGameActivityChanged(
    (activity) => {
      if (getBtuiPresentationMode() !== "companion") return;
      if (activity === "running") {
        // Build Craft/Map hidden while the player is still logging in, so
        // /craft and /btmap only have to show an already-loaded window.
        clearTimeout(companionPrewarmTimer);
        companionPrewarmTimer = setTimeout(() => {
          if (getGameActivity() === "running") void prewarmCompanionWindows();
        }, 3_000);
        return;
      }
      if (activity !== "stopped") return;
      clearTimeout(companionPrewarmTimer);

      // Capture the visible labels before destroying the native surfaces. The
      // next authoritative in-world transition recreates only this snapshot.
      const labels = getVisibleCompanionWindowLabels();
      sendRuntimeEvent("companion-game-session-ended", { labels }, "launcher");
      void closeCompanionWindowsForGameExit(labels).catch((error) =>
        console.warn(
          "[BTUI] failed to close companion windows after game exit",
          error,
        ),
      );
    },
  );
}

async function migrateLegacyConfig(): Promise<void> {
  // Resolve this with the same rule used by createLauncherServiceContext.
  // Otherwise a Linux install with an existing XDG config would also create a
  // second, inactive config.json in Electron's userData directory.
  const target = await resolveLauncherConfigPath({
    executableDirectory: app.getPath("userData"),
    platform: process.platform,
    environment: process.env,
  });
  try {
    await readFile(target);
    return;
  } catch (error) {
    if ((error as NodeJS.ErrnoException).code !== "ENOENT") throw error;
  }

  const legacy = app.isPackaged
    ? path.join(process.resourcesPath, "resources", "config.json")
    : path.join(app.getAppPath(), "resources", "config.json");
  try {
    const contents = await readFile(legacy);
    await mkdir(path.dirname(target), { recursive: true });
    await writeFile(target, contents, { flag: "wx", mode: 0o600 });
    console.info(`Migrated launcher config to ${target}`);
  } catch (error) {
    if (
      (error as NodeJS.ErrnoException).code !== "ENOENT" &&
      (error as NodeJS.ErrnoException).code !== "EEXIST"
    )
      throw error;
  }
}

function senderWindowByWebContents(
  senderId: number,
): BrowserWindow | undefined {
  return getAllWindows().find((window) => window.webContents.id === senderId);
}

function startGameActivityMonitor(): () => void {
  const adapter = createSystemProcessAdapter();
  let stopped = false;
  let timer: NodeJS.Timeout | undefined;
  let polling = false;
  let missedScans = 0;
  const MANAGED_GAME_MISSED_SCANS = 4;
  const schedule = () => {
    if (stopped || timer) return;
    // The native process handle is the primary lifecycle signal for a game
    // started by the launcher. Keep this scan as a fallback as well: if that
    // watcher is delayed or fails, stale "running" state must not leave the
    // launcher hidden in the tray indefinitely.
    timer = setTimeout(() => {
      timer = undefined;
      void poll();
    }, 5_000);
  };
  const poll = async () => {
    if (stopped || polling) return;
    polling = true;
    try {
      const all = await adapter.list();
      // Beside other clients (automation), only this launcher's own game is
      // its activity; other games starting or exiting must not start or stop
      // its in-game UI.
      const processes = launcherAutomation.allowOtherClients
        ? all.filter((record) => record.pid === automationGamePid)
        : all;
      const seen =
        Boolean(findDaocProcess(processes)) || isCamelotRunning(processes);
      // A game this launcher started is watched through its process handle,
      // which reports the exit itself. A single scan that misses it (tasklist
      // can return a short list on a busy machine) must not read as an exit:
      // that shuts the in-game UI down under a game that is still running.
      // The scan stays the fallback, but only after several misses in a row.
      missedScans = seen ? 0 : missedScans + 1;
      if (
        !seen &&
        launcherManagedGame &&
        getGameActivity() === "running" &&
        missedScans < MANAGED_GAME_MISSED_SCANS
      ) {
        console.warn("[Game activity] scan missed the launcher's game", {
          missedScans,
          pid: automationGamePid,
        });
      } else {
        setGameActivity(seen ? "running" : "stopped");
      }
    } catch (error) {
      // Unknown is intentionally fail-safe: the updater cannot install while
      // process inspection is unavailable.
      setGameActivity("unknown");
      console.warn("Unable to inspect game activity", error);
    } finally {
      polling = false;
      schedule();
    }
  };
  const wake = () => {
    if (stopped || polling) return;
    if (timer) {
      clearTimeout(timer);
      timer = undefined;
    }
    void poll();
  };
  wakeGameActivityMonitor = wake;
  void poll();
  return () => {
    stopped = true;
    if (timer) clearTimeout(timer);
    if (wakeGameActivityMonitor === wake) wakeGameActivityMonitor = undefined;
  };
}

async function installAppProtocol(): Promise<void> {
  if (process.env.ELECTRON_RENDERER_URL) return;
  const rendererRoot = path.join(app.getAppPath(), "dist");
  protocol.registerFileProtocol("blackthorn", (request, callback) => {
    const url = new URL(request.url);
    const relative = decodeURIComponent(url.pathname).replace(/^\/+/, "");
    const candidate = path.resolve(rendererRoot, relative || "index.html");
    const allowed =
      candidate === rendererRoot ||
      candidate.startsWith(`${rendererRoot}${path.sep}`);
    if (!allowed)
      return callback({
        data: Buffer.from("Forbidden"),
        mimeType: "text/plain",
      });
    const hasExtension = path.extname(candidate) !== "";
    callback({
      path: hasExtension ? candidate : path.join(rendererRoot, "index.html"),
    });
  });
}

function installCsp(): void {
  // Tooling runs the built launcher against local servers, whose API and
  // realtime endpoints are plain http/ws on loopback (as the in-game UI allows).
  const localServer =
    launcherAutomation.headless || launcherAutomation.autoplay
      ? " http://127.0.0.1:* ws://127.0.0.1:*"
      : "";
  session.defaultSession.webRequest.onHeadersReceived((details, callback) => {
    if (process.env.ELECTRON_RENDERER_URL)
      return callback({ responseHeaders: details.responseHeaders });
    callback({
      responseHeaders: {
        ...details.responseHeaders,
        "Content-Security-Policy": [
          `default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data: blob: https:; media-src 'self' https:; font-src 'self' data:; connect-src 'self'${localServer} https: wss:; object-src 'none'; base-uri 'none'; frame-ancestors 'none'`,
        ],
      },
    });
  });
}

function createTray(iconPath: string): Tray {
  const tray = new Tray(iconPath);
  tray.setToolTip("Blackthorn Launcher");
  tray.setContextMenu(
    Menu.buildFromTemplate([
      {
        label: "Open Blackthorn Launcher",
        click: showLauncherFromTray,
      },
      {
        label: "Open Launcher Logs",
        click: () => shell.showItemInFolder(getLogFilePath()),
      },
      { type: "separator" },
      { label: "Quit", click: () => app.quit() },
    ]),
  );
  tray.on("click", showLauncherFromTray);
  tray.on("double-click", showLauncherFromTray);
  return tray;
}

/**
 * Follow the running game's player state, for whichever BTUI backend is up.
 *
 * Starting is idempotent: game activity can be re-announced without the reader
 * being torn down and rebuilt, which would mean resolving the player state from
 * scratch each time.
 */
function startPlayerPositionReader(): void {
  if (playerPositionMonitor) return;

  playerPositionMonitor = startPlayerPositionMonitor({
    api: createKoffiWin32Api(),
    processes: createSystemProcessAdapter(),
    // beside other clients, read only the game this launcher started
    ...(launcherAutomation.allowOtherClients
      ? { onlyProcess: () => automationGamePid }
      : {}),
    logger: console,
    publish(position: PlayerPosition | null) {
      sendRuntimeEvent("player-position", position);
      cefRealtimeRelay?.publish({ Type: "PlayerPosition", Data: position });
    },
  });
}

function stopPlayerPositionReader(): void {
  playerPositionMonitor?.stop();
  playerPositionMonitor = undefined;
}

let tray: Tray | undefined;
let stopGameActivityMonitor: (() => void) | undefined;
let stopCompanionLifecycleListener: (() => void) | undefined;
let stopLauncherVisibilityListener: (() => void) | undefined;
let stopDiscordActivityListener: (() => void) | undefined;
let stopRendererGameActivityListener: (() => void) | undefined;
let stopCompanionDisplayListeners: (() => void) | undefined;
let stopLinuxRuntimePatchListener: (() => void) | undefined;
let stopPlayerPositionActivityListener: (() => void) | undefined;
let launcherManagedGame = false;
let wakeGameActivityMonitor: (() => void) | undefined;
let appQuitRequested = false;

const launcherVisibility = createLauncherVisibilityController({
  getLauncher: () => getWindow("launcher"),
  noHideForGame: app.commandLine.hasSwitch("no-hide"),
});

function setManagedGameActivity(active: boolean): void {
  launcherManagedGame = active;
  if (!active) wakeGameActivityMonitor?.();
}

function hideLauncherForGame(): void {
  launcherVisibility.hideForGame();
}

function minimizeLauncherToTray(): void {
  hideLauncherForGame();
  // Reconcile immediately instead of waiting for the next scheduled scan.
  // The game can have exited just before the player clicked the close button.
  wakeGameActivityMonitor?.();
}

function showLauncherFromTray(): void {
  launcherVisibility.showFromTray();
}

// Set by tools such as kiki: see automation.ts. Off for normal launches.
const launcherAutomation = readLauncherAutomation();
// The game process this launcher started, for automation beside other clients.
let automationGamePid: number | undefined;

function updateLauncherVisibilityForGameActivity(activity: string): void {
  // A headless launcher has no window to show or hide; it quits when its own
  // game exits (run_command's exit watcher).
  if (launcherAutomation.headless) return;
  launcherVisibility.updateForGameActivity(activity);
}

function shouldKeepLauncherInTray(): boolean {
  return getGameActivity() === "running" && !hasActiveClientOperation();
}

function hasActiveClientOperation(): boolean {
  return clientOperationControllers.size > 0;
}

void app
  .whenReady()
  .then(async () => {
    if (
      !app.isPackaged &&
      process.env.BLACKTHORN_SMOKE_TEST === "1" &&
      process.env.BLACKTHORN_HASH_SMOKE_FIXTURE
    ) {
      try {
        await runHashSmokeFixture(process.env.BLACKTHORN_HASH_SMOKE_FIXTURE);
        app.exit(0);
      } catch (error) {
        console.error("Bundled Electron hash smoke failed", error);
        app.exit(1);
      }
      return;
    }
    if (isElevatedClientWorker) {
      if (!elevatedClientWorkerPath)
        throw new Error("Elevated client worker job path is missing.");
      await runElevatedClientWorker(elevatedClientWorkerPath);
      return;
    }
    await migrateLegacyConfig();
    await installAppProtocol();
    installCsp();
    installIpc();
    registerCoreCommands();
    registerRuntimeCommands();
    registerCompatibilityCommands();
    stopCompanionDisplayListeners = installCompanionDisplayListeners();
    await registerServiceCommands();
    const launcherIconPath = await materializeEmbeddedLauncherIcon();
    const { launcher } = createInitialWindows(launcherIconPath, {
      headless: launcherAutomation.headless,
    });
    launcher.on("close", (event) => {
      if (!appQuitRequested && hasActiveClientOperation()) {
        app.quit();
        return;
      }
      if (!appQuitRequested && shouldKeepLauncherInTray()) {
        event.preventDefault();
        minimizeLauncherToTray();
      }
    });
    tray = createTray(launcherIconPath);
    initializeUpdater();
    stopLauncherVisibilityListener = onGameActivityChanged(
      updateLauncherVisibilityForGameActivity,
    );
    stopRendererGameActivityListener = onGameActivityChanged((activity) => {
      sendRuntimeEvent("game-activity", activity, "launcher");
    });
    stopDiscordActivityListener = onGameActivityChanged((activity) => {
      if (activity === "running") void discordPresence.setPlaying();
      else if (activity === "stopped") void discordPresence.setLauncher();
    });
    if (getGameActivity() === "running") void discordPresence.setPlaying();
    else void discordPresence.setLauncher();
    stopGameActivityMonitor = startGameActivityMonitor();
    // Live coordinates are wanted by both BTUI backends: in game they reach the
    // CEF surfaces over the relay, and in companion mode the windows are
    // ordinary Electron renderers listening for the same event. What both must
    // avoid is the reader attaching while DAoC is still loading â€” resolving the
    // player state means a synchronous read of the whole game module and a scan
    // over it, and doing that repeatedly against a half-started game is what
    // made Windows report the launcher as hung. So it follows the game rather
    // than the launcher: it attaches once the game is up and lets go when it
    // exits.
    if (process.platform === "win32") {
      stopPlayerPositionActivityListener = onGameActivityChanged((activity) => {
        if (activity === "running") startPlayerPositionReader();
        else if (activity === "stopped") stopPlayerPositionReader();
      });
      if (getGameActivity() === "running") startPlayerPositionReader();
    }
    if (app.isPackaged)
      void checkForUpdates().catch((error) =>
        console.warn("Update check failed", error),
      );
  })
  .catch((error) => {
    console.error("Blackthorn launcher startup failed", error);
    try {
      dialog.showErrorBox(
        "Blackthorn Launcher could not start",
        "The launcher encountered an error during startup and must close.\n\n" +
          `Error: ${error instanceof Error ? error.message : String(error)}\n\n` +
          `Log file: ${getLogFilePath()}\n\n` +
          "Please include this error and the log file when contacting Blackthorn support.",
      );
    } finally {
      app.exit(1);
    }
  });
app.on("before-quit", (event) => {
  if (isElevatedClientWorker) {
    shutdownComplete = true;
    return;
  }
  appQuitRequested = true;
  for (const controller of livePreflightControllers.values())
    controller.abort(new Error("Launcher is closing"));
  for (const controller of clientOperationControllers)
    controller.abort(new Error("Launcher is closing"));
  stopGameActivityMonitor?.();
  stopCompanionLifecycleListener?.();
  stopLinuxRuntimePatchListener?.();
  stopLauncherVisibilityListener?.();
  stopDiscordActivityListener?.();
  stopRendererGameActivityListener?.();
  stopCompanionDisplayListeners?.();
  stopCefRecoveryListener?.();
  stopNameplatePatchListener?.();
  stopPlayerPositionActivityListener?.();
  stopPlayerPositionReader();
  if (shutdownComplete) return;

  if (isUpdateQuitRequested()) {
    // The installer is already waiting for this process. Do not make it wait
    // for network-backed CEF/Discord shutdown work, otherwise NSIS can spend
    // a long time waiting or start the replacement while this instance still
    // owns Electron's single-instance lock. Start cleanup on a best-effort
    // basis, then let Electron exit immediately.
    console.info(
      "[Shutdown] launcher update restart requested; exiting without waiting for graceful cleanup",
    );
    shutdownComplete = true;
    void Promise.all([
      flushCompanionWindowStates().catch((error) =>
        console.warn("Companion window state flush failed", error),
      ),
      cefLifecycle?.shutdown(),
      cefRealtimeRelay?.stop(),
      cefUiServer?.stop(),
      discordPresence.shutdown(),
    ]).catch((error) =>
      console.warn("[Shutdown] best-effort update cleanup failed", error),
    );
    return;
  }

  event.preventDefault();
  if (shutdownPromise) return;
  const gracefulShutdown = Promise.all([
    flushCompanionWindowStates().catch((error) =>
      console.warn("Companion window state flush failed", error),
    ),
    cefLifecycle
      ?.shutdown()
      .catch((error) => console.warn("CEF lifecycle shutdown failed", error)),
    cefRealtimeRelay
      ?.stop()
      .catch((error) =>
        console.warn("CEF realtime relay shutdown failed", error),
      ),
    cefUiServer
      ?.stop()
      .catch((error) => console.warn("CEF UI server shutdown failed", error)),
    discordPresence
      .shutdown()
      .catch((error) => console.warn("Discord shutdown failed", error)),
  ]).then(() => "complete" as const);
  const shutdownTimeout = new Promise<"timeout">((resolve) =>
    setTimeout(() => resolve("timeout"), gracefulShutdownTimeoutMs),
  );
  shutdownPromise = Promise.race([gracefulShutdown, shutdownTimeout]).then(
    (result) => {
      shutdownComplete = true;
      if (result === "timeout") {
        console.warn(
          `[Shutdown] graceful cleanup exceeded ${gracefulShutdownTimeoutMs}ms; forcing launcher exit`,
        );
      }
      // Cleanup is finished (or timed out). A second app.quit() would ask every
      // remaining renderer to close again and can be cancelled by a BTUI close
      // handler, leaving the launcher alive with its shutdown already complete.
      app.exit(0);
    },
  );
});

app.on("second-instance", () => {
  showLauncherFromTray();
});
app.on("window-all-closed", () => {
  if (process.platform !== "darwin") app.quit();
});
app.on("activate", () => {
  if (getAllWindows().length === 0)
    void materializeEmbeddedLauncherIcon()
      .then((iconPath) => createInitialWindows(iconPath))
      .catch((error) =>
        console.error("Failed to restore launcher window", error),
      );
});
