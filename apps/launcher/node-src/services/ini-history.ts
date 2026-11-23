import { createHash } from "node:crypto";
import {
  mkdir,
  readFile,
  readdir,
  rm,
  stat,
  writeFile,
} from "node:fs/promises";
import path from "node:path";
import { safeCharacterName } from "./ini-panels.ts";

/**
 * Earlier versions of each character's settings, kept by the launcher so a UI
 * the game reset, or a change the player regrets, can be put back. A version
 * is kept each time the file changes; identical saves are not kept twice.
 */

const VERSION_ID = /^\d{4}-\d{2}-\d{2}_\d{2}-\d{2}-\d{2}\.\d{3}$/u;
/** Versions kept per character. */
export const HISTORY_KEPT = 25;

export interface IniHistoryVersion {
  id: string;
  character: string;
  savedAtMs: number;
  sizeBytes: number;
}

export function resolveIniHistoryDirectory(configFile: string): string {
  return path.join(path.dirname(configFile), "ini-history");
}

export function contentHash(text: string): string {
  return createHash("sha1").update(text).digest("hex");
}

function versionId(date: Date): string {
  return date
    .toISOString()
    .replace("T", "_")
    .replace(/:/gu, "-")
    .replace("Z", "");
}

function idToMs(id: string): number {
  const iso = `${id.slice(0, 10)}T${id.slice(11, 13)}:${id.slice(14, 16)}:${id.slice(17)}Z`;
  const ms = Date.parse(iso);
  return Number.isFinite(ms) ? ms : 0;
}

function characterDirectory(historyDirectory: string, character: string) {
  return path.join(historyDirectory, safeCharacterName(character));
}

async function versionIds(directory: string): Promise<string[]> {
  const names = await readdir(directory).catch(() => [] as string[]);
  return names
    .filter(
      (name) => name.endsWith(".ini") && VERSION_ID.test(name.slice(0, -4)),
    )
    .map((name) => name.slice(0, -4))
    .sort()
    .reverse();
}

/** Newest first. */
export async function listIniHistory(
  historyDirectory: string,
  character: string,
): Promise<IniHistoryVersion[]> {
  const directory = characterDirectory(historyDirectory, character);
  const ids = await versionIds(directory);
  const versions = await Promise.all(
    ids.map(async (id) => {
      const info = await stat(path.join(directory, `${id}.ini`)).catch(
        () => undefined,
      );
      return info
        ? {
            id,
            character: safeCharacterName(character),
            savedAtMs: idToMs(id),
            sizeBytes: info.size,
          }
        : undefined;
    }),
  );
  return versions.filter((v): v is IniHistoryVersion => Boolean(v));
}

/** Characters with at least one kept version. */
export async function listIniHistoryCharacters(
  historyDirectory: string,
): Promise<string[]> {
  const names = await readdir(historyDirectory).catch(() => [] as string[]);
  return names.filter((name) => {
    try {
      safeCharacterName(name);
      return true;
    } catch {
      return false;
    }
  });
}

export async function readIniHistoryVersion(
  historyDirectory: string,
  character: string,
  id: string,
): Promise<string> {
  if (!VERSION_ID.test(id)) throw new Error("That saved version is invalid.");
  return readFile(
    path.join(characterDirectory(historyDirectory, character), `${id}.ini`),
    "utf8",
  ).catch((error: NodeJS.ErrnoException) => {
    if (error.code === "ENOENT")
      throw new Error("That saved version no longer exists.");
    throw error;
  });
}

/**
 * Keeps this text as a version of the character unless it is the same as the
 * newest one. Returns the new version's id, or null when nothing was kept.
 */
export async function recordIniHistory(options: {
  historyDirectory: string;
  character: string;
  text: string;
  now?: Date;
  kept?: number;
}): Promise<string | null> {
  if (!/\[[^\]\r\n]+\]/u.test(options.text)) return null; // empty or half-written
  const directory = characterDirectory(
    options.historyDirectory,
    options.character,
  );
  const ids = await versionIds(directory);
  if (ids[0]) {
    const newest = await readFile(
      path.join(directory, `${ids[0]}.ini`),
      "utf8",
    ).catch(() => "");
    if (newest === options.text) return null;
  }
  await mkdir(directory, { recursive: true });
  let at = (options.now ?? new Date()).getTime();
  let id = versionId(new Date(at));
  // A version newer than the clock (copied in, clock change) still sorts last.
  while (ids.includes(id) || (ids[0] && id <= ids[0])) {
    at += 1;
    id = versionId(new Date(at));
  }
  await writeFile(path.join(directory, `${id}.ini`), options.text, {
    encoding: "utf8",
    flag: "wx",
  });
  for (const old of [id, ...ids].slice(options.kept ?? HISTORY_KEPT))
    await rm(path.join(directory, `${old}.ini`), { force: true });
  return id;
}
