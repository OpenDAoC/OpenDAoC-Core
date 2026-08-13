import { copyFile, rm, stat } from "node:fs/promises";
import path from "node:path";
import type { Environment, Platform } from "./types.ts";

export interface SpecSwapResult {
  ok: true;
  firstTime: boolean;
  characterName: string;
  previousSpecSwapId: number;
  newSpecSwapId: number;
  currentIni: string;
  previousSlotIni: string;
  newSlotIni?: string;
}

async function exists(file: string): Promise<boolean> {
  return stat(file).then(
    (value) => value.isFile(),
    () => false,
  );
}

export function resolveSpecSwapDirectory(options: {
  platform: Platform;
  environment: Environment;
  winePrefix?: string | null;
}): string {
  if (options.platform === "linux") {
    const prefix =
      options.winePrefix?.trim() ||
      options.environment.WINEPREFIX?.trim() ||
      (options.environment.HOME
        ? path.join(options.environment.HOME, ".wine")
        : undefined);
    const user = options.environment.USER?.trim();
    if (!prefix)
      throw new Error(
        "Failed to resolve the Wine prefix; configure it in launcher settings or set WINEPREFIX/HOME.",
      );
    if (!user) throw new Error("Failed to resolve the Linux user from USER.");
    return path.join(
      prefix,
      "drive_c",
      "users",
      user,
      "AppData",
      "Roaming",
      "Electronic Arts",
      "Dark Age of Camelot",
      "Blackthorn",
    );
  }

  const appData = options.environment.APPDATA?.trim();
  if (!appData) throw new Error("Failed to get APPDATA environment variable");
  return path.join(
    appData,
    "Electronic Arts",
    "Dark Age of Camelot",
    "Blackthorn",
  );
}

export async function waitForRecentStableFile(
  file: string,
  options: {
    earliestModifiedMs?: number;
    maxChecks?: number;
    waitMs?: number;
    delay?: (ms: number) => Promise<void>;
  } = {},
): Promise<void> {
  const earliest = options.earliestModifiedMs ?? Date.now() - 3_000;
  const delay =
    options.delay ??
    ((ms) => new Promise<void>((resolve) => setTimeout(resolve, ms)));
  let previous: string | undefined;
  let stable = 0;
  for (let check = 0; check < (options.maxChecks ?? 120); check++) {
    try {
      const metadata = await stat(file);
      const key = `${metadata.size}:${metadata.mtimeMs}`;
      if (
        metadata.isFile() &&
        metadata.mtimeMs >= earliest &&
        key === previous
      ) {
        if (++stable >= 2) return;
      } else stable = 0;
      previous = key;
    } catch {
      stable = 0;
    }
    await delay(options.waitMs ?? 250);
  }
  throw new Error(
    `Timed out waiting for recent INI write to stabilize: ${file}`,
  );
}

export async function handleSpecSwapIni(options: {
  directory: string;
  characterName: string;
  previousSpecSwapId: number;
  newSpecSwapId: number;
  waitForStable?: typeof waitForRecentStableFile;
}): Promise<SpecSwapResult> {
  if (!/^[^<>:"/\\|?*\x00-\x1f]+$/.test(options.characterName))
    throw new Error("Character name is invalid for an INI filename.");
  for (const [name, value] of [
    ["previous_spec_swap_id", options.previousSpecSwapId],
    ["new_spec_swap_id", options.newSpecSwapId],
  ] as const) {
    if (!Number.isInteger(value) || value < 1 || value > 5)
      throw new Error(`Invalid ${name} ${value}; expected 1-5`);
  }
  if (
    !(await stat(options.directory).then(
      (value) => value.isDirectory(),
      () => false,
    ))
  )
    throw new Error(
      `Blackthorn directory does not exist: ${options.directory}`,
    );
  const currentIni = path.join(
    options.directory,
    `${options.characterName}-5.ini`,
  );
  await (options.waitForStable ?? waitForRecentStableFile)(currentIni);
  const previousSlotIni = path.join(
    options.directory,
    `${options.characterName}-5-${options.previousSpecSwapId}.ini`,
  );
  const newSlotIni = path.join(
    options.directory,
    `${options.characterName}-5-${options.newSpecSwapId}.ini`,
  );
  const firstTime = !(await exists(newSlotIni));
  await rm(previousSlotIni, { force: true });
  await copyFile(currentIni, previousSlotIni);
  if (firstTime) await rm(currentIni);
  else await copyFile(newSlotIni, currentIni);
  return {
    ok: true,
    firstTime,
    characterName: options.characterName,
    previousSpecSwapId: options.previousSpecSwapId,
    newSpecSwapId: options.newSpecSwapId,
    currentIni,
    previousSlotIni,
    ...(firstTime ? {} : { newSlotIni }),
  };
}
