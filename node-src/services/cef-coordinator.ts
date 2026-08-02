import path from "node:path";
import type { Environment } from "./types.ts";

export const DEFAULT_CEF_MANIFEST_URL =
  "https://client.blackthorn-daoc.com/cef/manifest.json";
export const REQUIRED_CEF_RUNTIME_FILES = [
  "btui_cef_host.exe",
  "btui_game_bridge.dll",
  "btui_bridge_injector.exe",
  "btui_game_launcher.exe",
  "btui_game_patcher.exe",
  "btui_window_control.exe",
  "libcef.dll",
  "resources.pak",
] as const;

export interface CefRuntimeManifest {
  version: string;
  archiveUrl: string;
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

export function validateCefRuntimeManifest(value: unknown): CefRuntimeManifest {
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
  return manifest as CefRuntimeManifest;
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
  token: string;
  manifest: CefWindowManifest;
  uiOrigin?: string;
  realtimeRelay?: { url: string; token: string };
  preloadWindows?: boolean;
  preloadWindowKeys?: readonly string[];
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
  const registry = path.join(options.runtime, "btui-mvp.registry");
  const origin = (options.uiOrigin ?? "http://localhost:1420").replace(
    /\/$/,
    "",
  );
  const windowUrl = (window: CefWindowDefinition): string => {
    const url = new URL(window.path, origin);
    url.searchParams.set("btuiHost", "cef");
    url.searchParams.set("btuiController", "launcher");
    url.searchParams.set("btuiSurfaceKey", window.key);
    if (options.realtimeRelay) {
      url.searchParams.set("btuiRelayUrl", options.realtimeRelay.url);
      url.searchParams.set("btuiRelayToken", options.realtimeRelay.token);
    }
    return url.toString();
  };
  return {
    command: path.join(options.runtime, "btui_cef_host.exe"),
    cwd: options.runtime,
    env: { ...process.env, BTUI_ACCESS_TOKEN: options.token },
    args: [
      `--registry=${registry}`,
      ...windowsToPreload.map(
        (window) =>
          `--window=${window.key}|${windowUrl(window)}|${window.width}|${window.height}|${window.x}|${window.y}`,
      ),
    ],
  };
}

export function buildCefCreateCommand(options: {
  runtime: string;
  window: CefWindowDefinition;
  uiOrigin?: string;
  realtimeRelay?: { url: string; token: string };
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
    url.searchParams.set("btuiRelayToken", options.realtimeRelay.token);
  }
  const registry = path.join(options.runtime, "btui-mvp.registry");
  const surface = path.join(
    options.runtime,
    `${path.basename(registry, path.extname(registry))}.${window.key}.surface`,
  );
  return {
    command: path.join(options.runtime, "btui_window_control.exe"),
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
      surface,
    ],
  };
}

export function buildCefControlCommand(options: {
  runtime: string;
  key: string;
  action: "show" | "hide" | "toggle" | "refresh";
  token?: string;
}): CommandSpec {
  if (options.key !== "@auth" && !/^[\w-]{1,63}$/.test(options.key))
    throw new Error("CEF window key is invalid.");
  return {
    command: path.join(options.runtime, "btui_window_control.exe"),
    cwd: options.runtime,
    env:
      options.token === undefined
        ? undefined
        : { ...process.env, BTUI_ACCESS_TOKEN: options.token },
    args: [
      path.join(options.runtime, "btui-mvp.registry"),
      options.key,
      options.action,
    ],
  };
}

export function buildCefInjectorCommand(runtime: string): CommandSpec {
  return {
    command: path.join(runtime, "btui_bridge_injector.exe"),
    args: [],
    cwd: runtime,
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
