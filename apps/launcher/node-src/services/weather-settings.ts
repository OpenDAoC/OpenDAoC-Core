import { existsSync } from "node:fs";
import { readFile, writeFile } from "node:fs/promises";
import path from "node:path";

/** The btmod settings file beside game1127.dll. */
export const WEATHER_SETTINGS_FILE = "btmod-weather.txt";

/** Storm effects detail in btmod-weather.txt. */
export type WeatherQuality = "high" | "low";

export function mergeWeatherQualitySettings(
  text: string,
  quality: WeatherQuality,
): string {
  const newline = text.includes("\r\n") ? "\r\n" : "\n";
  const lines = text.length > 0 ? text.split(/\r?\n/) : [];
  if (lines.length > 0 && lines[lines.length - 1] === "") lines.pop();
  const written = new Set<string>();
  const merged = lines.map((line) => {
    const key = line.trim().split(/\s+/)[0];
    if (key !== "quality" || line.trimStart().startsWith("#")) return line;
    written.add(key);
    return `quality ${quality}`;
  });
  if (!written.has("quality")) merged.push(`quality ${quality}`);
  return merged.join(newline) + newline;
}

/**
 * Writes only btmod's weather quality setting. Sound is controlled by the
 * game's native Ambient Sounds option and is deliberately not persisted here.
 */
export async function writeWeatherQualitySettings(
  gameFolder: string,
  quality: WeatherQuality,
): Promise<boolean> {
  if (!gameFolder.trim()) return false;
  if (!existsSync(path.join(gameFolder, "game1127.dll"))) return false;
  const file = path.join(gameFolder, WEATHER_SETTINGS_FILE);
  const current = await readFile(file, "utf8").catch(() => "");
  const next = mergeWeatherQualitySettings(current, quality);
  if (next === current) return false;
  await writeFile(file, next, "utf8");
  return true;
}
