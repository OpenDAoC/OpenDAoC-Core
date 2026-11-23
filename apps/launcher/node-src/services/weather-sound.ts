import { existsSync } from "node:fs";
import { readFile, writeFile } from "node:fs/promises";
import path from "node:path";

// The weather sound volumes from Settings > Sounds. btmod (btui_stats_panel.dll)
// keeps its weather settings in btmod-weather.txt beside game1127.dll and
// reads that file again whenever it changes (every 2 s while the game runs),
// so writing these keys into it changes the sound in a running game as well
// as at the next start. See docs/runtime-weather.md.
export const WEATHER_SETTINGS_FILE = "btmod-weather.txt";

/** Volumes 0..1: the master volume and each sound's share of it. */
export interface WeatherSoundSettings {
  /** WEATHER_SOUND_VERSION once the defaults below were applied to it. */
  version?: number;
  master: number;
  rain: number;
  roof: number;
  wind: number;
  thunder: number;
}

// 2: the default master volume went from 0.7 to 0.35 (weather 50% quieter).
export const WEATHER_SOUND_VERSION = 2;
const OLD_DEFAULT_MASTER = 0.7;

export const defaultWeatherSound: WeatherSoundSettings = {
  version: WEATHER_SOUND_VERSION,
  master: 0.35,
  rain: 1,
  roof: 1,
  wind: 1,
  thunder: 1,
};

// Setting -> btmod key, in the order they are added to a file that lacks them.
const KEYS: [Exclude<keyof WeatherSoundSettings, "version">, string][] = [
  ["master", "volume"],
  ["rain", "rain-volume"],
  ["roof", "roof-volume"],
  ["wind", "wind-volume"],
  ["thunder", "thunder-volume"],
];

function volume(value: unknown, fallback: number): number {
  return typeof value === "number" && Number.isFinite(value)
    ? Math.min(1, Math.max(0, value))
    : fallback;
}

export function normalizeWeatherSound(source: unknown): WeatherSoundSettings {
  const value = (source ?? {}) as Partial<Record<string, unknown>>;
  // Saved before version 2, the old default master volume is the old default,
  // not a choice: it becomes the new one, once.
  const oldDefault =
    value.version !== WEATHER_SOUND_VERSION &&
    value.master === OLD_DEFAULT_MASTER;
  return {
    version: WEATHER_SOUND_VERSION,
    master: oldDefault
      ? defaultWeatherSound.master
      : volume(value.master, defaultWeatherSound.master),
    rain: volume(value.rain, defaultWeatherSound.rain),
    roof: volume(value.roof, defaultWeatherSound.roof),
    wind: volume(value.wind, defaultWeatherSound.wind),
    thunder: volume(value.thunder, defaultWeatherSound.thunder),
  };
}

function format(value: number): string {
  return String(Math.round(value * 100) / 100);
}

/**
 * Storm effects detail (Settings > Gameplay > Weather): "low" is btmod's
 * low-cost mode for old graphics cards (`quality low`).
 */
export type WeatherQuality = "high" | "low";

/**
 * The settings file with the volume keys (and `quality`, when given) set:
 * lines for them are replaced in place, missing ones are added at the end,
 * everything else stays as it was.
 */
export function mergeWeatherSoundSettings(
  text: string,
  settings: WeatherSoundSettings,
  quality?: WeatherQuality,
): string {
  const newline = text.includes("\r\n") ? "\r\n" : "\n";
  const lines = text.length > 0 ? text.split(/\r?\n/) : [];
  if (lines.length > 0 && lines[lines.length - 1] === "") lines.pop();
  const values = new Map<string, string>(
    KEYS.map(([setting, key]) => [key, format(settings[setting])]),
  );
  if (quality) values.set("quality", quality);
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
 * Writes the volumes (and the storm effects detail) into btmod-weather.txt in
 * the game's folder (the one holding game1127.dll; nothing is written anywhere
 * else). Leaves the file alone (no new modification time, so btmod does not
 * reload) when it already holds them. Returns whether it wrote.
 */
export async function writeWeatherSoundSettings(
  gameFolder: string,
  settings: WeatherSoundSettings,
  quality?: WeatherQuality,
): Promise<boolean> {
  if (!gameFolder.trim()) return false;
  if (!existsSync(path.join(gameFolder, "game1127.dll"))) return false;
  const file = path.join(gameFolder, WEATHER_SETTINGS_FILE);
  const current = await readFile(file, "utf8").catch(() => "");
  const next = mergeWeatherSoundSettings(current, settings, quality);
  if (next === current) return false;
  await writeFile(file, next, "utf8");
  return true;
}
