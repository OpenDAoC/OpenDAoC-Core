import path from "node:path";
import type { Environment } from "./types.ts";

export type CefRuntimeTarget = "windows-x86" | "linux-x64";

// Keep the launcher-side contract explicit. Runtime package manifests are
// generated from native/btui-ingame/include/btui/protocol.h in the build
// pipelines and must agree with these values.
export const BTUI_CEF_PROTOCOL_VERSION = 4;
export const BTUI_CEF_REGISTRY_VERSION = 7;

export const DEFAULT_CEF_MANIFEST_URLS: Record<CefRuntimeTarget, string> = {
  "windows-x86":
    "https://client.blackthorn-daoc.com/cef/windows-x86/manifest.json",
  "linux-x64": "https://client.blackthorn-daoc.com/cef/linux-x64/manifest.json",
};
export const DEFAULT_CEF_MANIFEST_URL =
  DEFAULT_CEF_MANIFEST_URLS["windows-x86"];
export const WINDOWS_CEF_RUNTIME_FILES = [
  "btui_cef_host.exe",
  "btui_game_launcher.exe",
  "btui_window_control.exe",
  "libcef.dll",
  "resources.pak",
] as const;
export const LINUX_CEF_RUNTIME_FILES = [
  "btui_cef_host",
  "btui_window_control",
  "btui_game_launcher.exe",
  "libcef.so",
  "resources.pak",
] as const;
// Compatibility export for existing Windows callers/tests.
export const REQUIRED_CEF_RUNTIME_FILES = WINDOWS_CEF_RUNTIME_FILES;

export function cefRuntimeTarget(
  platform: NodeJS.Platform = process.platform,
  architecture: string = process.arch,
): CefRuntimeTarget {
  if (platform === "win32") return "windows-x86";
  if (platform === "linux" && architecture === "x64") return "linux-x64";
  throw new Error(`BTUI CEF is unsupported on ${platform}/${architecture}.`);
}

export function requiredCefRuntimeFiles(
  target: CefRuntimeTarget,
): readonly string[] {
  return target === "linux-x64"
    ? LINUX_CEF_RUNTIME_FILES
    : WINDOWS_CEF_RUNTIME_FILES;
}

export interface CefSessionPaths {
  nativeRoot: string;
  nativeRegistry: string;
  bridgeRoot: string;
  bridgeRegistry: string;
  ephemeral: boolean;
  /** Linux: TMPDIR-based log path to avoid buffer overflow in btui_cef_host with long wine prefix paths */
  cefLogPath?: string;
  /** Linux: TMPDIR-based cache path to avoid buffer overflow in btui_cef_host with long wine prefix paths */
  cefCachePath?: string;
}

export interface CefRuntimeManifest {
  version: string;
  platform?: "windows" | "linux";
  architecture?: "x86" | "x64";
  protocolVersion?: number;
  registryVersion?: number;
  archiveUrl: string;
  archiveFile?: string;
  sha256: string;
}
export interface CefWindowDefinition {
  key: string;
  path: string;
  width: number;
  height: number;
  x: number;
  y: number;
  aliases?: Array<{ windowName: string }>;
  /** Whether this surface is sent the high-frequency map object stream. Off by
   *  default: those messages arrive several times a second and only the
   *  surfaces that actually plot markers have any use for them. */
  mapObjects?: boolean;
}
export interface CefWindowManifest {
  version: number;
  windows: CefWindowDefinition[];
}
export interface CommandSpec {
  command: string;
  args: string[];
  cwd: string;
  env?: NodeJS.ProcessEnv;
}

export function validateCefRuntimeManifest(
  value: unknown,
  expectedTarget?: CefRuntimeTarget,
): CefRuntimeManifest {
  const manifest = value as Partial<CefRuntimeManifest>;
  if (
    !manifest ||
    typeof manifest.version !== "string" ||
    !/^[\w.-]{1,80}$/.test(manifest.version)
  )
    throw new Error("CEF runtime manifest has an invalid version.");
  if (
    typeof manifest.sha256 !== "string" ||
    !/^[a-f\d]{64}$/i.test(manifest.sha256)
  )
    throw new Error("CEF runtime manifest has an invalid SHA-256 hash.");
  if (
    typeof manifest.archiveUrl !== "string" ||
    new URL(manifest.archiveUrl).protocol !== "https:"
  )
    throw new Error("CEF runtime archive URL must use HTTPS.");
  if (
    manifest.archiveFile !== undefined &&
    !/^[A-Za-z0-9._-]{1,160}$/.test(manifest.archiveFile)
  )
    throw new Error("CEF runtime manifest has an invalid archive filename.");
  if (expectedTarget) {
    const [expectedPlatform, expectedArchitecture] = expectedTarget.split("-");
    if (
      manifest.platform !== expectedPlatform ||
      manifest.architecture !== expectedArchitecture
    )
      throw new Error(
        `CEF runtime manifest targets ${manifest.platform ?? "unknown"}/${manifest.architecture ?? "unknown"}, expected ${expectedTarget}.`,
      );
    if (
      manifest.protocolVersion !== BTUI_CEF_PROTOCOL_VERSION ||
      manifest.registryVersion !== BTUI_CEF_REGISTRY_VERSION
    ) {
      const actualProtocol = manifest.protocolVersion ?? "missing";
      const actualRegistry = manifest.registryVersion ?? "missing";
      throw new Error(
        `The in-game UI files are incompatible with this launcher version. ` +
          `CEF runtime ${manifest.version} (${manifest.platform ?? "unknown"}/${manifest.architecture ?? "unknown"}) ` +
          `targets ${expectedTarget}, but the launcher requires protocol ${BTUI_CEF_PROTOCOL_VERSION} and registry ${BTUI_CEF_REGISTRY_VERSION}; ` +
          `received protocol ${actualProtocol} and registry ${actualRegistry}. ` +
          "Please contact a Blackthorn developer and include this complete message.",
      );
    }
  }
  return manifest as CefRuntimeManifest;
}

export function createCefSessionPaths(options: {
  platform: NodeJS.Platform;
  runtime: string;
  sessionId: string;
  environment?: Environment;
  winePrefix?: string | null;
}): CefSessionPaths {
  if (!/^[a-f\d-]{8,80}$/i.test(options.sessionId))
    throw new Error("CEF session ID is invalid.");
  if (options.platform === "win32") {
    const nativeRoot = path.join(
      options.runtime,
      "sessions",
      options.sessionId,
    );
    return {
      nativeRoot,
      nativeRegistry: path.join(nativeRoot, "btui-mvp.registry"),
      bridgeRoot: nativeRoot,
      bridgeRegistry: path.join(nativeRoot, "btui-mvp.registry"),
      ephemeral: true,
    };
  }
  if (options.platform !== "linux")
    throw new Error(`CEF sessions are unsupported on ${options.platform}.`);
  const environment = options.environment ?? process.env;
  const prefix =
    options.winePrefix?.trim() ||
    environment.WINEPREFIX?.trim() ||
    (environment.HOME ? path.join(environment.HOME, ".wine") : "");
  if (!prefix) throw new Error("HOME and WINEPREFIX are unset.");
  const relative = path.join(
    "users",
    "Public",
    "Blackthorn",
    "btui",
    options.sessionId,
  );
  const nativeRoot = path.join(prefix, "drive_c", relative);
  const bridgeRoot = `C:\\${relative.split(path.sep).join("\\")}`;
  const tmpdir = environment.TMPDIR || "/tmp";
  const shortId = options.sessionId.slice(0, 8);
  const cefLogPath = path.join(tmpdir, `btui-cef-${shortId}.log`);
  const cefCachePath = path.join(tmpdir, `btui-cef-${shortId}-cache`);
  return {
    nativeRoot,
    nativeRegistry: path.join(nativeRoot, "btui-mvp.registry"),
    bridgeRoot,
    bridgeRegistry: `${bridgeRoot}\\btui-mvp.registry`,
    ephemeral: true,
    cefLogPath,
    cefCachePath,
  };
}

function runtimeExecutable(
  runtime: string,
  target: CefRuntimeTarget,
  name: string,
) {
  const executable = `${name}${target === "windows-x86" ? ".exe" : ""}`;
  return target === "linux-x64"
    ? path.posix.join(runtime, executable)
    : path.win32.join(runtime, executable);
}

export function validateCefWindowManifest(
  manifest: CefWindowManifest,
): CefWindowManifest {
  if (manifest.version !== 1)
    throw new Error(
      `Unsupported CEF window manifest version ${manifest.version}.`,
    );
  if (!Array.isArray(manifest.windows) || manifest.windows.length === 0)
    throw new Error("CEF window manifest contains no windows.");
  const keys = new Set<string>();
  for (const window of manifest.windows) {
    if (
      !/^[\w-]{1,63}$/.test(window.key) ||
      keys.has(window.key) ||
      !window.path.startsWith("/btui/") ||
      !Number.isInteger(window.width) ||
      !Number.isInteger(window.height) ||
      window.width < 1 ||
      window.height < 1 ||
      window.width > 8192 ||
      window.height > 8192
    ) {
      throw new Error(
        `CEF window manifest has an invalid entry for key '${window.key}'.`,
      );
    }
    keys.add(window.key);
  }
  return manifest;
}

export function cefCacheRoot(
  environment: Environment = process.env,
  platform: NodeJS.Platform = process.platform,
): string {
  if (platform === "linux") {
    const dataHome =
      environment.XDG_DATA_HOME ||
      (environment.HOME
        ? path.join(environment.HOME, ".local", "share")
        : undefined);
    if (!dataHome)
      throw new Error(
        "XDG_DATA_HOME and HOME are not set; cannot resolve the Linux BTUI runtime directory.",
      );
    return path.join(dataHome, "blackthorn", "btui-cef");
  }
  if (platform === "win32") {
    if (!environment.LOCALAPPDATA)
      throw new Error(
        "LOCALAPPDATA is not set; cannot install the BTUI CEF runtime.",
      );
    return path.join(environment.LOCALAPPDATA, "Blackthorn", "btui-cef");
  }
  throw new Error(`BTUI CEF runtime is not supported on ${platform}.`);
}

export function buildCefHostCommand(options: {
  runtime: string;
  target?: CefRuntimeTarget;
  session?: CefSessionPaths;
  token: string;
  manifest: CefWindowManifest;
  uiOrigin?: string;
  realtimeRelay?: { url: string; commandUrl: string; token: string };
  disableGpu?: boolean;
  preloadWindows?: boolean;
  preloadWindowKeys?: readonly string[];
  presentation?: "inGame" | "companion";
}): CommandSpec {
  const manifest = validateCefWindowManifest(options.manifest);
  const preloadWindowKeys =
    options.preloadWindowKeys == null
      ? undefined
      : new Set(options.preloadWindowKeys);
  const windowsToPreload =
    options.preloadWindows === false
      ? []
      : preloadWindowKeys == null
        ? manifest.windows
        : manifest.windows.filter((window) =>
            preloadWindowKeys.has(window.key),
          );
  const target = options.target ?? "windows-x86";
  const session =
    options.session ??
    createCefSessionPaths({
      platform: "win32",
      runtime: options.runtime,
      sessionId: "00000000",
    });
  const registry = session.nativeRegistry;
  const origin = (options.uiOrigin ?? "http://localhost:1420").replace(
    /\/$/,
    "",
  );
  const windowUrl = (window: CefWindowDefinition): string => {
    const url = new URL(window.path, origin);
    url.searchParams.set("btuiHost", "cef");
    url.searchParams.set("btuiController", "launcher");
    url.searchParams.set("btuiSurfaceKey", window.key);
    if (options.presentation === "companion")
      url.searchParams.set("btuiPresentation", "companion");
    if (options.realtimeRelay) {
      url.searchParams.set("btuiRelayUrl", options.realtimeRelay.url);
      url.searchParams.set(
        "btuiRelayCommandUrl",
        options.realtimeRelay.commandUrl,
      );
      url.searchParams.set("btuiRelayToken", options.realtimeRelay.token);
    }
    return url.toString();
  };
  return {
    command: runtimeExecutable(options.runtime, target, "btui_cef_host"),
    cwd: options.runtime,
    env: { ...process.env, BTUI_ACCESS_TOKEN: options.token },
    args: [
      ...(options.disableGpu ? ["--disable-gpu"] : []),
      `--registry=${registry}`,
      `--cache-path=${session.cefCachePath ?? path.join(session.nativeRoot, "cef-cache")}`,
      `--log-path=${session.cefLogPath ?? path.join(session.nativeRoot, "btui-cef-native.log")}`,
      `--bridge-surface-root=${session.bridgeRoot}`,
      ...windowsToPreload.map(
        (window) =>
          `--window=${window.key}|${windowUrl(window)}|${window.width}|${window.height}|${window.x}|${window.y}`,
      ),
    ],
  };
}

export function buildCefCreateCommand(options: {
  runtime: string;
  target?: CefRuntimeTarget;
  session?: CefSessionPaths;
  window: CefWindowDefinition;
  uiOrigin?: string;
  realtimeRelay?: { url: string; commandUrl: string; token: string };
}): CommandSpec {
  const window = options.window;
  const origin = (options.uiOrigin ?? "http://localhost:1420").replace(
    /\/$/,
    "",
  );
  const url = new URL(window.path, origin);
  url.searchParams.set("btuiHost", "cef");
  url.searchParams.set("btuiController", "launcher");
  url.searchParams.set("btuiSurfaceKey", window.key);
  if (options.realtimeRelay) {
    url.searchParams.set("btuiRelayUrl", options.realtimeRelay.url);
    url.searchParams.set(
      "btuiRelayCommandUrl",
      options.realtimeRelay.commandUrl,
    );
    url.searchParams.set("btuiRelayToken", options.realtimeRelay.token);
  }
  const target = options.target ?? "windows-x86";
  const session =
    options.session ??
    createCefSessionPaths({
      platform: "win32",
      runtime: options.runtime,
      sessionId: "00000000",
    });
  const registry = session.nativeRegistry;
  const nativeSurface = path.join(
    session.nativeRoot,
    `${path.basename(registry, path.extname(registry))}.${window.key}.surface`,
  );
  const bridgeSurface = `${session.bridgeRoot}\\${path.basename(nativeSurface)}`;
  return {
    command: runtimeExecutable(options.runtime, target, "btui_window_control"),
    cwd: options.runtime,
    args: [
      registry,
      "@create",
      window.key,
      url.toString(),
      String(window.width),
      String(window.height),
      String(window.x),
      String(window.y),
      bridgeSurface,
      nativeSurface,
    ],
  };
}

export function buildCefControlCommand(options: {
  runtime: string;
  target?: CefRuntimeTarget;
  session?: CefSessionPaths;
  key: string;
  action: "show" | "hide" | "toggle" | "refresh";
  token?: string;
}): CommandSpec {
  if (options.key !== "@auth" && !/^[\w-]{1,63}$/.test(options.key))
    throw new Error("CEF window key is invalid.");
  return {
    command: runtimeExecutable(
      options.runtime,
      options.target ?? "windows-x86",
      "btui_window_control",
    ),
    cwd: options.runtime,
    env:
      options.token === undefined
        ? undefined
        : { ...process.env, BTUI_ACCESS_TOKEN: options.token },
    args: [
      options.session?.nativeRegistry ??
        path.join(options.runtime, "btui-mvp.registry"),
      options.key,
      options.action,
    ],
  };
}

export function buildCefHideAllCommand(options: {
  runtime: string;
  target?: CefRuntimeTarget;
  session?: CefSessionPaths;
}): CommandSpec {
  return {
    command: runtimeExecutable(
      options.runtime,
      options.target ?? "windows-x86",
      "btui_window_control",
    ),
    args: [
      options.session?.nativeRegistry ??
        path.join(options.runtime, "btui-mvp.registry"),
      "@windows",
      "hide_all",
    ],
    cwd: options.runtime,
  };
}

export function buildCefBridgeHeartbeatCommand(options: {
  runtime: string;
  target: CefRuntimeTarget;
  session: CefSessionPaths;
}): CommandSpec {
  return {
    command: runtimeExecutable(
      options.runtime,
      options.target,
      "btui_window_control",
    ),
    args: [options.session.nativeRegistry, "@bridge", "heartbeat"],
    cwd: options.runtime,
  };
}

export function buildCefViewportCommand(options: {
  runtime: string;
  target: CefRuntimeTarget;
  session: CefSessionPaths;
}): CommandSpec {
  return {
    command: runtimeExecutable(
      options.runtime,
      options.target,
      "btui_window_control",
    ),
    args: [options.session.nativeRegistry, "@viewport", "get"],
    cwd: options.runtime,
  };
}

export function buildCefNameplateCommand(options: {
  runtime: string;
  target: CefRuntimeTarget;
  session: CefSessionPaths;
  monsterRange: number;
}): CommandSpec {
  if (
    !Number.isInteger(options.monsterRange) ||
    options.monsterRange < 1200 ||
    options.monsterRange > 4000
  )
    throw new Error(
      "Nameplate range must be an integer between 1200 and 4000.",
    );
  return {
    command: runtimeExecutable(
      options.runtime,
      options.target,
      "btui_window_control",
    ),
    args: [
      options.session.nativeRegistry,
      "@nameplates",
      String(options.monsterRange),
    ],
    cwd: options.runtime,
  };
}

export type ProfileIniOperation =
  | "save"
  | "reload"
  | "save-spec"
  | "reload-spec"
  | "restore-spec"
  | "save-keyboard"
  | "load-keyboard";

export function buildCefProfileIniCommand(options: {
  runtime: string;
  target: CefRuntimeTarget;
  session: CefSessionPaths;
  operation: ProfileIniOperation;
  characterName: string;
}): CommandSpec {
  if (!/^[\x20-\x7e]{1,63}$/u.test(options.characterName))
    throw new Error("Character name must be 1-63 ASCII characters.");
  return {
    command: runtimeExecutable(
      options.runtime,
      options.target,
      "btui_window_control",
    ),
    args: [
      options.session.nativeRegistry,
      "@profile",
      options.operation,
      options.characterName,
    ],
    cwd: options.runtime,
  };
}

export function cefWindowCommandForRoute(options: {
  runtime: string;
  manifest: CefWindowManifest;
  routePath: string;
  forceShow: boolean;
}): CommandSpec {
  const window = validateCefWindowManifest(options.manifest).windows.find(
    (candidate) => candidate.path === options.routePath,
  );
  if (!window)
    throw new Error(
      `No configured CEF surface for route ${options.routePath}.`,
    );
  return buildCefControlCommand({
    runtime: options.runtime,
    key: window.key,
    action: options.forceShow ? "show" : "toggle",
  });
}
