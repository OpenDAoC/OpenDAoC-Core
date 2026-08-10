import { invoke } from "./runtime";
import { readTextFile, writeTextFile } from "./runtime/fs";

import { isBTUIRuntime } from "./http/http";
import type { Config, UiOptions } from "./models/config";
import { launcherConfigBaseDir } from "./storage";

const CONFIG_FILE = "config.json";

/**
 * Whether config.json is reachable from here at all. Both launcher hosts can
 * read and write it directly, and an in-game CEF surface reaches it over the
 * realtime relay, which allowlists exactly these file commands. A plain browser
 * has no host behind it and never touches the file.
 */
export const canPersistLauncherConfig = isBTUIRuntime;

/**
 * config.json is shared by every launcher and BTUI window, and each of them
 * holds its own copy in React state for as long as it is alive. Writing that
 * copy back wholesale reverts whatever another window changed in the meantime,
 * so a save re-reads the file first and lays only its own changes over it.
 */

// Saves from this window are serialized so two quick changes cannot read the
// same file and write over each other.
let writeQueue: Promise<unknown> = Promise.resolve();

export async function readLauncherConfigFile(): Promise<Partial<Config>> {
  const contents = await readTextFile(CONFIG_FILE, {
    baseDir: launcherConfigBaseDir(),
  });
  return JSON.parse(contents) as Partial<Config>;
}

async function writeLauncherConfigFile(config: Config) {
  console.info("[LauncherConfig] writing config.json");
  await writeTextFile(CONFIG_FILE, JSON.stringify(config), {
    baseDir: launcherConfigBaseDir(),
  });
  console.info("[LauncherConfig] config.json written; updating runtime config");
  await invoke("set_config", { val: config }).catch((error) => {
    console.warn("[LauncherConfig] Failed to update runtime config", error);
  });
  console.info("[LauncherConfig] runtime config updated");
}

/**
 * Applies `mutate` to the config as it is on disk right now. `fallback` stands
 * in when the file cannot be read, so a save still lands rather than being lost
 * to an unreadable config.
 */
export function updateLauncherConfig(
  mutate: (current: Config) => Config,
  fallback: Config,
): Promise<Config> {
  if (!isBTUIRuntime) return Promise.resolve(mutate(fallback));

  const save = writeQueue
    .catch(() => {})
    .then(async () => {
      console.info("[LauncherConfig] save started; reading latest config.json");
      let current: Config;
      try {
        current = (await readLauncherConfigFile()) as Config;
      } catch (error) {
        console.warn(
          "[LauncherConfig] Failed to re-read config before saving",
          error,
        );
        current = fallback;
      }

      const next = mutate(current);
      await writeLauncherConfigFile(next);
      console.info("[LauncherConfig] save completed");
      return next;
    });

  writeQueue = save;
  return save;
}

/**
 * Writes one `uiOptions` key to config.json as it stands on disk.
 *
 * `commitConfigChange` is for a window holding a snapshot of the whole config
 * and diffing it. A window that owns a single settings block has no such
 * snapshot and should not invent one, so this reads, replaces the one key, and
 * writes. An unreadable file means the save is skipped rather than a
 * default-shaped config being written over whatever is really there.
 */
export function persistUiOption<K extends keyof UiOptions>(
  key: K,
  value: UiOptions[K],
): Promise<void> {
  if (!isBTUIRuntime) return Promise.resolve();

  const save = writeQueue
    .catch(() => {})
    .then(async () => {
      let current: Config;
      try {
        current = (await readLauncherConfigFile()) as Config;
      } catch (error) {
        console.warn(
          "[LauncherConfig] Skipped saving a UI option; config is unreadable",
          error,
        );
        return;
      }

      await writeLauncherConfigFile({
        ...current,
        uiOptions: { ...current.uiOptions, [key]: value },
      });
    });

  writeQueue = save;
  return save;
}

const changedKeys = <T extends object>(
  previous: T | undefined,
  next: T | undefined,
): (keyof T)[] => {
  if (!next) return [];
  return (Object.keys(next) as (keyof T)[]).filter(
    (key) => !Object.is(previous?.[key], next[key]),
  );
};

// Both snapshots come out of the same spread chain, so an untouched key still
// holds the very object it was read with and compares equal by identity.
function applyConfigChanges(
  current: Config,
  previous: Config,
  next: Config,
): Config {
  const merged = { ...current } as Config;

  for (const key of changedKeys(previous, next)) {
    if (key === "uiOptions") continue;
    (merged as any)[key] = next[key];
  }

  const uiOptions = { ...(current.uiOptions ?? {}) } as Config["uiOptions"];
  for (const key of changedKeys(previous.uiOptions, next.uiOptions)) {
    (uiOptions as any)[key] = next.uiOptions[key];
  }
  merged.uiOptions = uiOptions;

  return merged;
}

/**
 * Saves the difference between the config a window last knew and the one it
 * now wants, over whatever is on disk. Keys the window never touched — another
 * window's effect window layout, menu items, keybindings — are left alone.
 *
 * Removing a key is not expressible: an option the window drops is kept as it
 * was on disk. Nothing deletes config keys today, and unsetting one is a value
 * change (`undefined`) rather than a removal.
 */
export function commitConfigChange(
  previous: Config,
  next: Config,
): Promise<Config> {
  return updateLauncherConfig(
    (current) => applyConfigChanges(current, previous, next),
    next,
  );
}
