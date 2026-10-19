import { app, BrowserWindow, dialog } from "electron";
import { access, mkdir, readFile, writeFile } from "node:fs/promises";
import path from "node:path";
import { downloadFile } from "../node-src/services/index.ts";
import { registerCommand } from "./command-registry.js";
import {
  getAllWindows,
  getWindowLabel,
  setLockedZoomFactor,
} from "./window-manager.js";
import { legacyFetch } from "./legacy-fetch.ts";
import { persistCompanionWindow } from "./btui-presentation.js";

const SCREENSHOT_MIME_TYPES: Record<string, string> = {
  ".jpeg": "image/jpeg",
  ".jpg": "image/jpeg",
  ".png": "image/png",
  ".webp": "image/webp",
};

async function readImageAsDataUrl(filePath: string): Promise<string> {
  const mimeType = SCREENSHOT_MIME_TYPES[path.extname(filePath).toLowerCase()];
  if (!mimeType) throw new Error("Selected file is not a supported image");

  const contents = await readFile(filePath);
  return `data:${mimeType};base64,${contents.toString("base64")}`;
}

function senderWindow(senderId: number): BrowserWindow {
  const window = getAllWindows().find(
    (candidate) => candidate.webContents.id === senderId,
  );
  if (!window) throw new Error("Sender window is unavailable");
  return window;
}

function stringArg(args: Record<string, unknown>, name: string): string {
  const value = args[name];
  if (typeof value !== "string" || value.includes("\0"))
    throw new TypeError(`${name} must be a valid string`);
  return value;
}

// Electron's AppConfig directory is normally app.getPath("userData"), but
// the launcher service deliberately uses the XDG config location on Linux
// when that file already exists. Keep renderer file access on that same file
// instead of allowing config reads and writes to split between two paths.
let launcherConfigDirectory: string | undefined;

export function setLauncherConfigFile(file: string): void {
  if (!path.isAbsolute(file) || path.basename(file) !== "config.json")
    throw new TypeError(
      "Launcher config file must be an absolute config.json path",
    );
  launcherConfigDirectory = path.dirname(file);
}

function baseDirectory(value: unknown): string {
  switch (value) {
    case 2:
      return path.join(app.getPath("userData"), "cache");
    case 3:
      return app.getPath("userData");
    case 13:
      return launcherConfigDirectory ?? app.getPath("userData");
    case 4:
    case 14:
      return app.getPath("appData");
    case 5:
    case 15:
      return app.getPath("userData");
    case 6:
      return app.getPath("documents");
    case 7:
      return app.getPath("downloads");
    case 8:
      return app.getPath("pictures");
    case 10:
      return app.getPath("videos");
    case 11:
      return app.isPackaged
        ? path.join(process.resourcesPath, "resources")
        : path.join(app.getAppPath(), "resources");
    case 12:
      return app.getPath("temp");
    case 16:
      return path.join(app.getPath("userData"), "cache");
    case 17:
      return app.getPath("logs");
    case 18:
      return app.getPath("desktop");
    case 19:
      return path.dirname(process.execPath);
    case 21:
      return app.getPath("home");
    default:
      throw new Error("Unsupported base directory");
  }
}

function resolveRuntimePath(args: Record<string, unknown>): string {
  const value = stringArg(args, "path");
  const options = args.options as { baseDir?: unknown } | undefined;
  if (options?.baseDir !== undefined) {
    const base = baseDirectory(options.baseDir);
    const resolved = path.resolve(base, value);
    if (resolved !== base && !resolved.startsWith(`${base}${path.sep}`))
      throw new Error("Path escapes its base directory");
    return resolved;
  }
  if (!path.isAbsolute(value))
    throw new Error("A base directory is required for relative paths");
  return path.normalize(value);
}

function dialogOptions(value: unknown): Electron.OpenDialogOptions {
  const source =
    value && typeof value === "object"
      ? (value as Record<string, unknown>)
      : {};
  const properties: Electron.OpenDialogOptions["properties"] = [];
  if (source.directory === true) properties.push("openDirectory");
  else properties.push("openFile");
  if (source.multiple === true) properties.push("multiSelections");
  return {
    title: typeof source.title === "string" ? source.title : undefined,
    defaultPath:
      typeof source.defaultPath === "string" ? source.defaultPath : undefined,
    properties,
    filters: Array.isArray(source.filters)
      ? source.filters.filter((filter): filter is Electron.FileFilter => {
          if (!filter || typeof filter !== "object") return false;
          const item = filter as Record<string, unknown>;
          return (
            typeof item.name === "string" &&
            Array.isArray(item.extensions) &&
            item.extensions.every((extension) => typeof extension === "string")
          );
        })
      : undefined,
  };
}

function messageType(value: unknown): Electron.MessageBoxOptions["type"] {
  return value === "error" || value === "warning" || value === "question"
    ? value
    : "info";
}

function httpUrl(value: unknown): string {
  if (typeof value !== "string") throw new TypeError("URL must be a string");
  const url = new URL(value);
  if (url.protocol !== "https:" && url.protocol !== "http:")
    throw new Error("Only HTTP(S) requests are supported");
  return url.toString();
}

export function registerRuntimeCommands(): void {
  registerCommand("runtime_http_fetch", async (args) => {
    const options =
      args.options && typeof args.options === "object"
        ? (args.options as Record<string, unknown>)
        : {};
    const headers: Array<[string, string]> = [];
    if (Array.isArray(options.headers)) {
      for (const entry of options.headers) {
        if (
          Array.isArray(entry) &&
          entry.length === 2 &&
          typeof entry[0] === "string" &&
          typeof entry[1] === "string"
        )
          headers.push([entry[0], entry[1]]);
      }
    }
    const response = await legacyFetch(httpUrl(args.url), {
      method: typeof options.method === "string" ? options.method : "GET",
      headers,
      body: typeof options.body === "string" ? options.body : undefined,
    });
    return {
      url: response.url,
      status: response.status,
      statusText: response.statusText,
      headers: [...response.headers.entries()],
      body: await response.arrayBuffer(),
    };
  });
  registerCommand("runtime_fs_read_text", (args) =>
    readFile(resolveRuntimePath(args), "utf8"),
  );
  registerCommand("runtime_fs_write_text", async (args) => {
    const target = resolveRuntimePath(args);
    const contents = stringArg(args, "contents");
    await mkdir(path.dirname(target), { recursive: true });
    await writeFile(target, contents, "utf8");
  });
  registerCommand("runtime_fs_exists", async (args) =>
    access(resolveRuntimePath(args)).then(
      () => true,
      () => false,
    ),
  );
  registerCommand("runtime_fs_mkdir", async (args) => {
    const options = args.options as { recursive?: unknown } | undefined;
    await mkdir(resolveRuntimePath(args), {
      recursive: options?.recursive === true,
    });
  });
  registerCommand("runtime_dialog_open", async (args, context) => {
    const options =
      args.options &&
      typeof args.options === "object" &&
      !Array.isArray(args.options)
        ? (args.options as Record<string, unknown>)
        : {};
    const result = await dialog.showOpenDialog(
      senderWindow(context.senderId),
      dialogOptions(options),
    );
    if (result.canceled) return null;

    // Companion windows are intentionally non-activating. Native file inputs
    // therefore have no reliable foreground owner and can open behind the game.
    // The opt-in dataUrl result lets companion BTUI screens use this explicitly
    // parented Electron dialog without changing the existing path-returning API.
    if (options.dataUrl === true)
      return Promise.all(result.filePaths.map(readImageAsDataUrl));

    return result.filePaths.length === 1
      ? result.filePaths[0]
      : result.filePaths;
  });
  registerCommand("runtime_dialog_ask", async (args, context) => {
    const options =
      args.options && typeof args.options === "object"
        ? (args.options as Record<string, unknown>)
        : {};
    const result = await dialog.showMessageBox(senderWindow(context.senderId), {
      type: "question",
      title:
        typeof options.title === "string"
          ? options.title
          : "Blackthorn Launcher",
      message: stringArg(args, "text"),
      buttons: ["Yes", "No"],
      defaultId: 0,
      cancelId: 1,
    });
    return result.response === 0;
  });
  registerCommand("runtime_dialog_message", async (args, context) => {
    const options =
      args.options && typeof args.options === "object"
        ? (args.options as Record<string, unknown>)
        : {};
    await dialog.showMessageBox(senderWindow(context.senderId), {
      type: messageType(options.kind),
      title:
        typeof options.title === "string"
          ? options.title
          : "Blackthorn Launcher",
      message: stringArg(args, "text"),
    });
  });
  registerCommand("runtime_download", async (args) =>
    downloadFile({
      url: stringArg(args, "url"),
      destination: stringArg(args, "destination"),
    }),
  );
  registerCommand("runtime_save_window_state", async (args, context) => {
    const window = senderWindow(context.senderId);
    void args.flags;
    await persistCompanionWindow(getWindowLabel(window), window);
  });
  registerCommand("runtime_webview_set_zoom", (args, context) => {
    const value = args.scaleFactor;
    if (
      typeof value !== "number" ||
      !Number.isFinite(value) ||
      value < 0.25 ||
      value > 5
    )
      throw new Error("Invalid zoom factor");
    setLockedZoomFactor(senderWindow(context.senderId), value);
  });
  registerCommand("runtime_webview_set_focus", (_args, context) =>
    senderWindow(context.senderId).webContents.focus(),
  );
}
