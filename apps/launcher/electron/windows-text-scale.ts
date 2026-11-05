import { spawnSync } from "node:child_process";

const WINDOWS_TEXT_SCALE_REGISTRY_PATH =
  "HKCU\\Software\\Microsoft\\Accessibility";
const WINDOWS_TEXT_SCALE_REGISTRY_VALUE = "TextScaleFactor";
const MIN_WINDOWS_TEXT_SCALE = 1;
const MAX_WINDOWS_TEXT_SCALE = 2.25;

/**
 * Read the Windows Accessibility > Text size setting.
 *
 * This is deliberately not monitor DPI. `AppliedDPI` describes display
 * scaling and Electron already converts BrowserWindow bounds through its DIP
 * coordinate system. BTUI only needs the accessibility text scale that the
 * old WebView2/Tauri host compensated with page zoom.
 */
const TEXT_SCALE_CACHE_MS = 10_000;
let cachedTextScale: { value: number; at: number } | undefined;

export function getWindowsTextScaleFactor(): number {
  if (process.platform !== "win32") return 1;
  const now = Date.now();
  if (cachedTextScale && now - cachedTextScale.at < TEXT_SCALE_CACHE_MS)
    return cachedTextScale.value;
  const value = readWindowsTextScaleFactor();
  cachedTextScale = { value, at: now };
  return value;
}

function readWindowsTextScaleFactor(): number {

  try {
    const result = spawnSync(
      "reg.exe",
      [
        "query",
        WINDOWS_TEXT_SCALE_REGISTRY_PATH,
        "/v",
        WINDOWS_TEXT_SCALE_REGISTRY_VALUE,
      ],
      { encoding: "utf8", windowsHide: true },
    );
    const match = /TextScaleFactor\s+REG_DWORD\s+0x([0-9a-f]+)/i.exec(
      result.stdout ?? "",
    );
    if (!match) return 1;

    const percentage = Number.parseInt(match[1], 16);
    const factor = percentage / 100;
    return Number.isFinite(factor) && factor >= MIN_WINDOWS_TEXT_SCALE
      ? Math.min(MAX_WINDOWS_TEXT_SCALE, factor)
      : 1;
  } catch (_error) {
    return 1;
  }
}

export function getWindowsTextZoomFactor(): number {
  return 1 / getWindowsTextScaleFactor();
}
