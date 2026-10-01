import { createHash, randomUUID } from "node:crypto";
import { readFile, rename, rm, stat, writeFile } from "node:fs/promises";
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

// Serialize requests from launcher windows by file, not by reported game PID.
const inFlight = new Map<
  string,
  { id: string; promise: Promise<SpecSwapResult> }
>();
const completed = new Map<string, SpecSwapResult>();
const legacyCompleted = new Map<
  string,
  { id: string; stamp: string; result: SpecSwapResult }
>();
const MAX_COMPLETED_SWAPS = 256;

export function resetSpecSwapStateForTests(): void {
  inFlight.clear();
  completed.clear();
  legacyCompleted.clear();
}

function isMissing(error: unknown): boolean {
  return (error as NodeJS.ErrnoException).code === "ENOENT";
}

async function fileStamp(file: string): Promise<string> {
  try {
    const value = await stat(file, { bigint: true });
    // A rapid same-size write can retain all these values on filesystems with
    // coarse timestamps. It is still a new layout, not a duplicate event.
    const digest = createHash("sha256")
      .update(await readFile(file))
      .digest("hex");
    return `${value.ino}:${value.size}:${value.mtimeNs}:${value.ctimeNs}:${digest}`;
  } catch (error) {
    if (isMissing(error)) return "missing";
    throw error;
  }
}

export async function readOptionalIni(
  file: string,
): Promise<Buffer | undefined> {
  try {
    // Some platforms allow reading a directory. Reject it explicitly.
    if (!(await stat(file)).isFile())
      throw new Error(`INI is not a file: ${file}`);
    return await readFile(file);
  } catch (error) {
    if (isMissing(error)) return undefined;
    throw error;
  }
}

export async function replaceIni(
  file: string,
  contents: Buffer,
): Promise<void> {
  const temporary = `${file}.${randomUUID()}.tmp`;
  try {
    await writeFile(temporary, contents, { flag: "wx" });
    await rename(temporary, file);
  } finally {
    // Cleanup must not turn a committed replacement into a reported failure.
    await rm(temporary, { force: true }).catch(() => {});
  }
}

function remember<T>(map: Map<string, T>, key: string, value: T): void {
  map.set(key, value);
  if (map.size > MAX_COMPLETED_SWAPS) map.delete(map.keys().next().value!);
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

export interface SpecSwapOptions {
  directory: string;
  characterName: string;
  previousSpecSwapId: number;
  newSpecSwapId: number;
  swapId?: string;
  waitForStable?: typeof waitForRecentStableFile;
  processId?: number;
}

export async function handleSpecSwapIni(
  options: SpecSwapOptions,
): Promise<SpecSwapResult> {
  if (!/^[^<>:"/\\|?*\x00-\x1f]+$/.test(options.characterName))
    throw new Error("Character name is invalid for an INI filename.");
  for (const value of [options.previousSpecSwapId, options.newSpecSwapId]) {
    if (!Number.isInteger(value) || value < 1 || value > 5)
      throw new Error("Invalid spec swap ID " + value + "; expected 1-5");
  }
  if (options.previousSpecSwapId === options.newSpecSwapId)
    throw new Error("Previous and new spec swap IDs must be different.");
  if (
    options.swapId !== undefined &&
    (!options.swapId.trim() || options.swapId.length > 128)
  )
    throw new Error("Invalid spec swap notification ID.");

  const currentIni = path.resolve(
    options.directory,
    options.characterName + "-5.ini",
  );
  const key =
    process.platform === "win32" ? currentIni.toLowerCase() : currentIni;
  const id =
    options.swapId ??
    "legacy:" + options.previousSpecSwapId + ">" + options.newSpecSwapId;
  const previous = inFlight.get(key);
  if (previous?.id === id) return previous.promise;

  // Different swaps serialize too; duplicate callers share the actual outcome.
  // A failed attempt never installs a fictitious active-spec cache entry.
  const promise = (previous?.promise.catch(() => {}) ?? Promise.resolve()).then(
    () => rotateAfterLogout(options, currentIni, key, id),
  );
  inFlight.set(key, { id, promise });
  try {
    return await promise;
  } finally {
    if (inFlight.get(key)?.promise === promise) inFlight.delete(key);
  }
}

async function rotateAfterLogout(
  options: SpecSwapOptions,
  currentIni: string,
  key: string,
  id: string,
): Promise<SpecSwapResult> {
  const eventKey = JSON.stringify([key, id]);
  const prior = options.swapId ? completed.get(eventKey) : undefined;
  if (prior) return { ...prior, ignoredDuplicate: true };

  if (!(await stat(options.directory)).isDirectory())
    throw new Error(`Blackthorn path is not a directory: ${options.directory}`);

  // Compatibility with older servers: only suppress the same transition while
  // the active file is untouched. A new logout write must be processed.
  const legacy = !options.swapId ? legacyCompleted.get(key) : undefined;
  if (legacy?.id === id && legacy.stamp === (await fileStamp(currentIni)))
    return { ...legacy.result, ignoredDuplicate: true };

  const previousSlotIni = path.join(
    options.directory,
    options.characterName + "-5-" + options.previousSpecSwapId + ".ini",
  );
  const newSlotIni = path.join(
    options.directory,
    options.characterName + "-5-" + options.newSpecSwapId + ".ini",
  );

  // The server sends this event on logout. Saving or reloading the live UI here
  // races its normal teardown/save and depends on chat windows that no longer
  // exist. Let the next character login load the destination INI normally.
  await (options.waitForStable ?? waitForRecentStableFile)(currentIni);
  // Read the destination before modifying either file. Only ENOENT means this
  // is the first visit; access errors must not delete the active layout.
  const incoming = await readOptionalIni(newSlotIni);
  const outgoing = await readFile(currentIni);
  await replaceIni(previousSlotIni, outgoing);
  // Commit last, atomically. If this fails, the active INI still contains the
  // outgoing layout and retrying cannot copy the destination into its backup.
  if (incoming === undefined) await rm(currentIni);
  else await replaceIni(currentIni, incoming);

  const result: SpecSwapResult = {
    ok: true,
    firstTime: incoming === undefined,
    characterName: options.characterName,
    ...(options.processId ? { processId: options.processId } : {}),
    previousSpecSwapId: options.previousSpecSwapId,
    reportedPreviousSpecSwapId: options.previousSpecSwapId,
    newSpecSwapId: options.newSpecSwapId,
    currentIni,
    previousSlotIni,
    ...(incoming === undefined ? {} : { newSlotIni }),
  };
  if (options.swapId) remember(completed, eventKey, result);
  else {
    // Failure to inspect a committed file must not roll the operation back.
    const stamp = await fileStamp(currentIni).catch(() => undefined);
    if (stamp !== undefined)
      remember(legacyCompleted, key, { id, stamp, result });
  }
  return result;
}
