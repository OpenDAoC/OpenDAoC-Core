import { existsSync } from "node:fs";
import { readFile, writeFile } from "node:fs/promises";
import path from "node:path";

/** The btmod settings file beside game1127.dll. */
export const WEATHER_SETTINGS_FILE = "btmod-weather.txt";

/** Storm effects detail in btmod-weather.txt. */
export type WeatherQuality = "high" | "low";

/** The btmod weather settings the launcher owns. */
export interface LauncherWeatherSettings {
  quality: WeatherQuality;
  /** btmod `snow-enabled`: false = no falling or settled snow. */
  snow: boolean;
}

/**
 * Sets the launcher's keys in btmod-weather.txt text, keeping every other line
 * (the /weatherfx settings) as it is.
 */
export function mergeWeatherSettings(
  text: string,
  settings: LauncherWeatherSettings,
): string {
  const values = new Map<string, string>([
    ["quality", settings.quality],
    ["snow-enabled", settings.snow ? "on" : "off"],
  ]);
  const newline = text.includes("\r\n") ? "\r\n" : "\n";
  const lines = text.length > 0 ? text.split(/\r?\n/) : [];
  if (lines.length > 0 && lines[lines.length - 1] === "") lines.pop();
  const written = new Set<string>();
  const merged = lines.map((line) => {
    const key = line.trim().split(/\s+/)[0];
    const value = values.get(key);
    if (value === undefined || line.trimStart().startsWith("#")) return line;
    written.add(key);
    return `${key} ${value}`;
  });
  for (const [key, value] of values)
    if (!written.has(key)) merged.push(`${key} ${value}`);
  return merged.join(newline) + newline;
}

/**
 * Writes only btmod's weather quality and snow settings. btmod reads the file
 * again when it changes, so a running game follows within ~2 s. Sound is
 * controlled by the game's native Ambient Sounds option and is deliberately
 * not persisted here.
 */
export async function writeWeatherSettings(
  gameFolder: string,
  settings: LauncherWeatherSettings,
): Promise<boolean> {
  if (!gameFolder.trim()) return false;
  if (!existsSync(path.join(gameFolder, "game1127.dll"))) return false;
  const file = path.join(gameFolder, WEATHER_SETTINGS_FILE);
  const current = await readFile(file, "utf8").catch(() => "");
  const next = mergeWeatherSettings(current, settings);
  if (next === current) return false;
  await writeFile(file, next, "utf8");
  return true;
}
