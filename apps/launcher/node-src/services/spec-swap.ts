import { copyFile, rm, stat } from "node:fs/promises";
import path from "node:path";
import type { Environment, Platform } from "./types.ts";

export interface SpecSwapResult {
  ok: true;
  firstTime: boolean;
  ignoredDuplicate?: boolean;
  processId?: number;
  characterName: string;
  previousSpecSwapId: number;
  reportedPreviousSpecSwapId?: number;
  newSpecSwapId: number;
  currentIni: string;
  previousSlotIni: string;
  newSlotIni?: string;
}

type SlotState =
  | { kind: "active"; slot: number }
  | { kind: "switching"; from: number; to: number };

const slotStates = new Map<string, SlotState>();

export function resetSpecSwapStateForTests(): void {
  slotStates.clear();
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
  processId?: number;
  saveActiveIni?: (characterName: string) => Promise<void>;
  reloadActiveIni?: (characterName: string) => Promise<void>;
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
  if (options.previousSpecSwapId === options.newSpecSwapId)
    throw new Error("Previous and new spec swap IDs must be different.");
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
  const key = `${options.processId ?? 0}:${options.characterName.toLowerCase()}`;
  const tracked = slotStates.get(key);
  if (tracked?.kind === "active" && tracked.slot === options.newSpecSwapId) {
    return {
      ok: true,
      firstTime: false,
      ignoredDuplicate: true,
      ...(options.processId ? { processId: options.processId } : {}),
      characterName: options.characterName,
      previousSpecSwapId: tracked.slot,
      reportedPreviousSpecSwapId: options.previousSpecSwapId,
      newSpecSwapId: options.newSpecSwapId,
      currentIni,
      previousSlotIni: path.join(
        options.directory,
        `${options.characterName}-5-${tracked.slot}.ini`,
      ),
    };
  }
  if (tracked?.kind === "switching") {
    if (tracked.to === options.newSpecSwapId)
      return {
        ok: true,
        firstTime: false,
        ignoredDuplicate: true,
        ...(options.processId ? { processId: options.processId } : {}),
        characterName: options.characterName,
        previousSpecSwapId: tracked.from,
        reportedPreviousSpecSwapId: options.previousSpecSwapId,
        newSpecSwapId: options.newSpecSwapId,
        currentIni,
        previousSlotIni: path.join(
          options.directory,
          `${options.characterName}-5-${tracked.from}.ini`,
        ),
      };
    throw new Error(
      `Another INI spec swap is already running for ${options.characterName}: ${tracked.from}->${tracked.to}`,
    );
  }
  const previousSpecSwapId =
    tracked?.kind === "active" ? tracked.slot : options.previousSpecSwapId;
  slotStates.set(key, {
    kind: "switching",
    from: previousSpecSwapId,
    to: options.newSpecSwapId,
  });
  try {
    if (options.saveActiveIni)
      await options.saveActiveIni(options.characterName);
    else await (options.waitForStable ?? waitForRecentStableFile)(currentIni);
    if (!(await exists(currentIni)))
      throw new Error(
        `Live client save did not create the active INI: ${currentIni}`,
      );
    const previousSlotIni = path.join(
      options.directory,
      `${options.characterName}-5-${previousSpecSwapId}.ini`,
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
    if (options.reloadActiveIni)
      await options.reloadActiveIni(options.characterName);
    slotStates.set(key, { kind: "active", slot: options.newSpecSwapId });
    return {
      ok: true,
      firstTime,
      characterName: options.characterName,
      ...(options.processId ? { processId: options.processId } : {}),
      previousSpecSwapId,
      reportedPreviousSpecSwapId: options.previousSpecSwapId,
      newSpecSwapId: options.newSpecSwapId,
      currentIni,
      previousSlotIni,
      ...(firstTime ? {} : { newSlotIni }),
    };
  } catch (error) {
    slotStates.set(key, { kind: "active", slot: previousSpecSwapId });
    throw error;
  }
}
