import { createHash } from "node:crypto";
import { copyFile, mkdir, readFile, readdir, rm, stat } from "node:fs/promises";
import path from "node:path";
import { readIniHistoryVersion } from "./ini-history.ts";
import {
  atomicWrite,
  extractNamedSection,
  removeNamedSection,
  replaceOrAppendNamedSection,
  safeCharacterName,
  safeSnapshotName,
} from "./ini-panels.ts";

/**
 * Copying settings between characters.
 *
 * A character's settings live in `<Name>-5.ini` next to user.dat. The client
 * reads the file at login and writes the whole file from memory when the
 * character is saved (logout, quit, spec swaps), so a copy works on the files
 * and the caller deals with a character that is logged in: it asks the game to
 * save first and reload after, or guards the copied sections until logout.
 */

const INI_SUFFIX = "-5.ini";
const BACKUP_MANIFEST = "manifest.json";
const BACKUP_ID = /^\d{4}-\d{2}-\d{2}_\d{2}-\d{2}-\d{2}\.\d{3}$/u;
/** Copies kept for undo. Older backups are removed after each copy. */
const BACKUPS_KEPT = 20;

export interface IniCharacterEntry {
  name: string;
  modifiedMs: number;
  sections: string[];
  /** A short hash per section (lower-case name), to show what a copy would change. */
  fingerprints: Record<string, string>;
}

export type IniCopySource =
  | { kind: "character"; name: string }
  | { kind: "snapshot"; name: string }
  /** An earlier version of a character, kept by the launcher's history. */
  | { kind: "history"; name: string; version: string };

export interface IniCopyResult {
  backupId: string;
  copied: { name: string; sections: string[] }[];
  failed: { name: string; error: string }[];
  /** Chosen sections the source does not have; they were left alone. */
  missing: string[];
}

export interface IniCopyBackup {
  id: string;
  createdAtMs: number;
  source: IniCopySource;
  sections: string[];
  targets: string[];
}

interface BackupManifest extends IniCopyBackup {
  version: 1;
}

export function resolveIniCopyBackupDirectory(configFile: string): string {
  return path.join(path.dirname(configFile), "ini-copy-backups");
}

export function characterIniPath(
  iniDirectory: string,
  characterName: string,
): string {
  return path.join(
    iniDirectory,
    `${safeCharacterName(characterName)}${INI_SUFFIX}`,
  );
}

/** The same section written with other line breaks has the same fingerprint. */
export function sectionFingerprints(text: string): Record<string, string> {
  const result: Record<string, string> = {};
  for (const name of listSectionNames(text)) {
    const section = extractNamedSection(text, name);
    if (section === null) continue;
    result[name.toLowerCase()] = createHash("sha1")
      .update(section.replace(/\r\n/gu, "\n").replace(/\s+$/u, ""))
      .digest("hex")
      .slice(0, 12);
  }
  return result;
}

export function listSectionNames(text: string): string[] {
  const sections: string[] = [];
  for (const match of text.matchAll(/(?:^|\r?\n)\[([^\]\r\n]+)\]/gu))
    if (!sections.some((s) => s.toLowerCase() === match[1].toLowerCase()))
      sections.push(match[1]);
  return sections;
}

/** Characters with an INI, most recently played first. */
export async function listIniCharacters(
  iniDirectory: string,
): Promise<IniCharacterEntry[]> {
  const names = await readdir(iniDirectory).catch(
    (error: NodeJS.ErrnoException) => {
      if (error.code === "ENOENT") return [] as string[];
      throw error;
    },
  );
  const entries = await Promise.all(
    names
      .filter((file) => file.toLowerCase().endsWith(INI_SUFFIX))
      .map(async (file): Promise<IniCharacterEntry | undefined> => {
        const name = file.slice(0, -INI_SUFFIX.length);
        try {
          safeCharacterName(name);
        } catch {
          return undefined;
        }
        const full = path.join(iniDirectory, file);
        const info = await stat(full).catch(() => undefined);
        if (!info?.isFile()) return undefined;
        const text = await readFile(full, "utf8").catch(() => "");
        return {
          name,
          modifiedMs: info.mtimeMs,
          sections: listSectionNames(text),
          fingerprints: sectionFingerprints(text),
        };
      }),
  );
  return entries
    .filter((entry): entry is IniCharacterEntry => Boolean(entry))
    .sort((a, b) => b.modifiedMs - a.modifiedMs);
}

function backupId(date: Date): string {
  return date
    .toISOString()
    .replace("T", "_")
    .replace(/:/gu, "-")
    .replace("Z", "");
}

function sameName(a: string, b: string): boolean {
  return a.toLowerCase() === b.toLowerCase();
}

export async function readSource(options: {
  iniDirectory: string;
  snapshotDirectory: string;
  historyDirectory?: string;
  source: IniCopySource;
}): Promise<string> {
  if (options.source.kind === "history") {
    if (!options.historyDirectory)
      throw new Error("Earlier versions are not available here.");
    return readIniHistoryVersion(
      options.historyDirectory,
      options.source.name,
      options.source.version,
    );
  }
  if (options.source.kind === "character") {
    const file = characterIniPath(options.iniDirectory, options.source.name);
    return readFile(file, "utf8").catch((error: NodeJS.ErrnoException) => {
      if (error.code === "ENOENT")
        throw new Error(
          `${options.source.name} has no settings file yet. Log the character in and out once first.`,
        );
      throw error;
    });
  }
  const file = path.join(
    options.snapshotDirectory,
    safeSnapshotName(options.source.name),
  );
  return readFile(file, "utf8").catch((error: NodeJS.ErrnoException) => {
    if (error.code === "ENOENT")
      throw new Error("That saved preset no longer exists.");
    throw error;
  });
}

/** The chosen sections of the source, as they would be written. */
export async function readCopySections(options: {
  iniDirectory: string;
  snapshotDirectory: string;
  historyDirectory?: string;
  source: IniCopySource;
  sections: string[];
}): Promise<{ sections: Map<string, string>; missing: string[] }> {
  const text = await readSource(options);
  const sections = new Map<string, string>();
  const missing: string[] = [];
  for (const name of options.sections) {
    const section = extractNamedSection(text, name);
    if (section === null) missing.push(name);
    else sections.set(name, section);
  }
  return { sections, missing };
}

/** Writes the sections into an INI text, leaving every other section alone. */
export function mergeSections(
  text: string,
  sections: Map<string, string>,
): string {
  let updated = text;
  for (const [name, section] of sections)
    updated = replaceOrAppendNamedSection(updated, name, section);
  return updated;
}

/**
 * Copies the chosen sections from a character or a saved preset into each
 * target character's INI. Every target's file is backed up first, so the
 * whole copy can be undone.
 */
export async function copyIniSections(options: {
  iniDirectory: string;
  snapshotDirectory: string;
  backupDirectory: string;
  historyDirectory?: string;
  source: IniCopySource;
  sections: string[];
  targets: string[];
  now?: Date;
}): Promise<IniCopyResult> {
  const chosen = [...new Set(options.sections.map((s) => s.trim()))].filter(
    Boolean,
  );
  if (chosen.length === 0) throw new Error("Choose at least one setting.");
  const targets: string[] = [];
  for (const target of options.targets) {
    const name = safeCharacterName(target);
    if (
      options.source.kind === "character" &&
      sameName(name, options.source.name)
    )
      continue;
    if (!targets.some((t) => sameName(t, name))) targets.push(name);
  }
  if (targets.length === 0) throw new Error("Choose a character to copy to.");

  const { sections, missing } = await readCopySections({
    ...options,
    sections: chosen,
  });
  if (sections.size === 0)
    throw new Error("The source has none of the chosen settings.");

  const now = options.now ?? new Date();
  let id = backupId(now);
  let backupDir = path.join(options.backupDirectory, id);
  // Two copies in the same millisecond still get their own backup.
  for (
    let n = 1;
    await stat(backupDir).then(
      () => true,
      () => false,
    );
    n++
  ) {
    id = backupId(new Date(now.getTime() + n));
    backupDir = path.join(options.backupDirectory, id);
  }
  await mkdir(backupDir, { recursive: true });

  const result: IniCopyResult = {
    backupId: id,
    copied: [],
    failed: [],
    missing,
  };
  const backedUp: string[] = [];
  for (const target of targets) {
    const file = characterIniPath(options.iniDirectory, target);
    try {
      const current = await readFile(file, "utf8").catch(
        (error: NodeJS.ErrnoException) => {
          if (error.code === "ENOENT")
            throw new Error("No settings file yet: log in once first.");
          throw error;
        },
      );
      await copyFile(file, path.join(backupDir, path.basename(file)));
      backedUp.push(target);
      const updated = mergeSections(current, sections);
      if (updated !== current) await atomicWrite(file, updated);
      result.copied.push({ name: target, sections: [...sections.keys()] });
    } catch (error) {
      result.failed.push({
        name: target,
        error: error instanceof Error ? error.message : String(error),
      });
    }
  }

  const manifest: BackupManifest = {
    version: 1,
    id,
    createdAtMs: now.getTime(),
    source: options.source,
    sections: [...sections.keys()],
    targets: backedUp,
  };
  if (backedUp.length === 0) {
    await rm(backupDir, { recursive: true, force: true });
  } else {
    await atomicWrite(
      path.join(backupDir, BACKUP_MANIFEST),
      `${JSON.stringify(manifest, null, 2)}\n`,
    );
    await pruneBackups(options.backupDirectory);
  }
  return result;
}

async function readManifest(
  backupDirectory: string,
  id: string,
): Promise<BackupManifest | undefined> {
  if (!BACKUP_ID.test(id)) return undefined;
  try {
    const parsed = JSON.parse(
      await readFile(path.join(backupDirectory, id, BACKUP_MANIFEST), "utf8"),
    ) as BackupManifest;
    if (
      parsed?.version !== 1 ||
      parsed.id !== id ||
      !Array.isArray(parsed.targets) ||
      !Array.isArray(parsed.sections)
    )
      return undefined;
    return parsed;
  } catch {
    return undefined;
  }
}

/** Copies that can be undone, newest first. */
export async function listIniCopyBackups(
  backupDirectory: string,
): Promise<IniCopyBackup[]> {
  const names = await readdir(backupDirectory).catch(
    (error: NodeJS.ErrnoException) => {
      if (error.code === "ENOENT") return [] as string[];
      throw error;
    },
  );
  const manifests = await Promise.all(
    names.map((name) => readManifest(backupDirectory, name)),
  );
  return manifests
    .filter((m): m is BackupManifest => Boolean(m))
    .sort((a, b) => b.createdAtMs - a.createdAtMs)
    .map(({ id, createdAtMs, source, sections, targets }) => ({
      id,
      createdAtMs,
      source,
      sections,
      targets,
    }));
}

async function pruneBackups(backupDirectory: string): Promise<void> {
  const names = (await readdir(backupDirectory).catch(() => [] as string[]))
    .filter((name) => BACKUP_ID.test(name))
    .sort()
    .reverse();
  for (const name of names.slice(BACKUPS_KEPT))
    await rm(path.join(backupDirectory, name), {
      recursive: true,
      force: true,
    });
}

/**
 * Puts back the sections a copy changed on each target and removes its
 * backup.
 * Returns the characters restored.
 */
export async function undoIniCopy(options: {
  iniDirectory: string;
  backupDirectory: string;
  backupId: string;
}): Promise<string[]> {
  const manifest = await readManifest(
    options.backupDirectory,
    options.backupId,
  );
  if (!manifest) throw new Error("That copy can no longer be undone.");
  const backupDir = path.join(options.backupDirectory, manifest.id);
  const restored: string[] = [];
  for (const target of manifest.targets) {
    const file = characterIniPath(options.iniDirectory, target);
    const original = await readFile(
      path.join(backupDir, path.basename(file)),
      "utf8",
    );
    // Only the copied sections go back, so anything changed on the character
    // since (quickbars, a new chat tab) is kept.
    const current = await readFile(file, "utf8").catch(() => original);
    let updated = current;
    for (const name of manifest.sections) {
      const section = extractNamedSection(original, name);
      updated =
        section === null
          ? removeNamedSection(updated, name)
          : replaceOrAppendNamedSection(updated, name, section);
    }
    if (updated !== current) await atomicWrite(file, updated);
    restored.push(target);
  }
  await rm(backupDir, { recursive: true, force: true });
  return restored;
}
