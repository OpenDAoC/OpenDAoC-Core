import {
  copyFile,
  mkdir,
  readFile,
  readdir,
  rename,
  rm,
  stat,
  writeFile,
} from "node:fs/promises";
import { constants as fsConstants } from "node:fs";
import path from "node:path";

export interface PanelSnapshotEntry {
  name: string;
  displayName: string;
  sourceCharacter: string;
  createdAtMs: number;
  sizeBytes: number;
  sections: string[];
  width?: number;
  height?: number;
}

const SNAPSHOT_SUFFIX = ".panels.ini";
const SNAPSHOT_METADATA_SUFFIX = ".meta.json";
const SNAPSHOT_NAME =
  /^(\d{4}-\d{2}-\d{2}_\d{2}-\d{2}-\d{2}\.\d{3})_(.+)\.panels\.ini$/u;
const DEFAULT_INI_NAME = "default.ini";
const DEFAULT_INI_BACKUP_NAME = "default.ini.bt-launcher.bak";

export interface NewCharacterPanelDefaultStatus {
  width: number;
  height: number;
  customized: boolean;
  canRestore: boolean;
}

export function resolvePanelSnapshotDirectory(configFile: string): string {
  return path.join(path.dirname(configFile), "ini-panel-snapshots");
}

export function extractPanelsSection(text: string): string {
  const match = /(?:^|\r?\n)(\[Panels\][\s\S]*?)(?=\r?\n\[[^\r\n]+\]|$)/iu.exec(
    text,
  );
  if (!match?.[1])
    throw new Error("The active character INI has no [Panels] section.");
  return match[1].replace(/\r?\n$/u, "");
}

export function replacePanelsSection(text: string, panels: string): string {
  const cleanPanels = extractPanelsSection(panels);
  const match = /(?:^|\r?\n)\[Panels\][\s\S]*?(?=\r?\n\[[^\r\n]+\]|$)/iu.exec(
    text,
  );
  if (!match)
    throw new Error("The target character INI has no [Panels] section.");
  const newline = text.includes("\r\n") ? "\r\n" : "\n";
  const replacement = `${match[0].startsWith("\r\n") ? "\r\n" : match[0].startsWith("\n") ? "\n" : ""}${cleanPanels.replace(/\r?\n/gu, newline)}`;
  return (
    text.slice(0, match.index) +
    replacement +
    text.slice(match.index + match[0].length)
  );
}

function safeViewportDimension(value: number): number {
  if (!Number.isInteger(value) || value <= 0 || value > 0xffff)
    throw new Error("The game viewport dimensions are invalid.");
  return value;
}

function escapeRegExp(value: string): string {
  return value.replace(/[.*+?^${}()|[\]\\]/gu, "\\$&");
}

function sectionPattern(sectionName: string): RegExp {
  return new RegExp(
    `(?:^|\\r?\\n)(\\[${escapeRegExp(sectionName)}\\][\\s\\S]*?)(?=\\r?\\n\\[[^\\r\\n]+\\]|$)`,
    "iu",
  );
}

export function extractNamedSection(
  text: string,
  sectionName: string,
): string | null {
  return (
    sectionPattern(sectionName)
      .exec(text)?.[1]
      ?.replace(/\r?\n$/u, "") ?? null
  );
}

export function replaceOrAppendNamedSection(
  text: string,
  sectionName: string,
  section: string,
): string {
  const newline = text.includes("\r\n") ? "\r\n" : "\n";
  const normalized = section.replace(/\r?\n/gu, newline).replace(/\r?\n$/u, "");
  const match = sectionPattern(sectionName).exec(text);
  if (match) {
    const prefix = match[0].startsWith("\r\n")
      ? "\r\n"
      : match[0].startsWith("\n")
        ? "\n"
        : "";
    // The last section's match runs to the end of the file, line break and
    // all; keep the break.
    const suffix = /\r?\n$/u.test(match[0]) ? newline : "";
    return `${text.slice(0, match.index)}${prefix}${normalized}${suffix}${text.slice(match.index + match[0].length)}`;
  }
  // Sections follow one another directly, as the game writes them.
  const separator = text.length === 0 || text.endsWith(newline) ? "" : newline;
  return `${text}${separator}${normalized}${newline}`;
}

export function removeNamedSection(text: string, sectionName: string): string {
  const match = sectionPattern(sectionName).exec(text);
  if (!match) return text;
  const rest =
    text.slice(0, match.index) + text.slice(match.index + match[0].length);
  // Removing the last section takes its line break with it; keep the file's.
  const newline = text.includes("\r\n") ? "\r\n" : "\n";
  return /\r?\n$/u.test(text) && rest.length > 0 && !/\r?\n$/u.test(rest)
    ? `${rest}${newline}`
    : rest;
}

function defaultSectionName(width: number, height: number): string {
  return `Panels-${safeViewportDimension(width)}x${safeViewportDimension(height)}`;
}

function validateDefaultIniBackup(text: string): void {
  if (!/(?:^|\r?\n)\[Panels(?:-[^\]\r\n]+)?\](?:\r?\n|$)/iu.test(text))
    throw new Error("The new-character panel backup is malformed.");
}

export async function atomicWrite(
  file: string,
  contents: string,
): Promise<void> {
  const temporary = path.join(
    path.dirname(file),
    `.${path.basename(file)}.${process.pid}.${Date.now()}.tmp`,
  );
  try {
    await writeFile(temporary, contents, { encoding: "utf8", flag: "wx" });
    await rename(temporary, file);
  } catch (error) {
    await rm(temporary, { force: true }).catch(() => undefined);
    throw error;
  }
}

export async function getNewCharacterPanelDefaultStatus(options: {
  gameDirectory: string;
  width: number;
  height: number;
}): Promise<NewCharacterPanelDefaultStatus> {
  const sectionName = defaultSectionName(options.width, options.height);
  const current = await readFile(
    path.join(options.gameDirectory, DEFAULT_INI_NAME),
    "utf8",
  );
  let backup: string;
  try {
    backup = await readFile(
      path.join(options.gameDirectory, DEFAULT_INI_BACKUP_NAME),
      "utf8",
    );
  } catch (error) {
    if ((error as NodeJS.ErrnoException).code === "ENOENT") {
      return {
        width: options.width,
        height: options.height,
        customized: false,
        canRestore: false,
      };
    }
    throw error;
  }
  try {
    validateDefaultIniBackup(backup);
  } catch {
    return {
      width: options.width,
      height: options.height,
      customized: true,
      canRestore: false,
    };
  }
  return {
    width: options.width,
    height: options.height,
    customized:
      extractNamedSection(current, sectionName) !==
      extractNamedSection(backup, sectionName),
    canRestore: true,
  };
}

export async function saveNewCharacterPanelDefault(options: {
  gameDirectory: string;
  iniDirectory: string;
  characterName: string;
  width: number;
  height: number;
}): Promise<NewCharacterPanelDefaultStatus> {
  const characterName = safeCharacterName(options.characterName);
  const sectionName = defaultSectionName(options.width, options.height);
  const defaultIni = path.join(options.gameDirectory, DEFAULT_INI_NAME);
  const backupIni = path.join(options.gameDirectory, DEFAULT_INI_BACKUP_NAME);
  const [current, characterIni] = await Promise.all([
    readFile(defaultIni, "utf8"),
    readFile(path.join(options.iniDirectory, `${characterName}-5.ini`), "utf8"),
  ]);
  try {
    await copyFile(defaultIni, backupIni, fsConstants.COPYFILE_EXCL);
  } catch (error) {
    if ((error as NodeJS.ErrnoException).code !== "EEXIST") throw error;
  }
  const panels = extractPanelsSection(characterIni).replace(
    /^\[Panels\]/iu,
    `[${sectionName}]`,
  );
  await atomicWrite(
    defaultIni,
    replaceOrAppendNamedSection(current, sectionName, panels),
  );
  return getNewCharacterPanelDefaultStatus(options);
}

export async function restoreNewCharacterPanelDefault(options: {
  gameDirectory: string;
  width: number;
  height: number;
}): Promise<NewCharacterPanelDefaultStatus> {
  const sectionName = defaultSectionName(options.width, options.height);
  const defaultIni = path.join(options.gameDirectory, DEFAULT_INI_NAME);
  const backup = await readFile(
    path.join(options.gameDirectory, DEFAULT_INI_BACKUP_NAME),
    "utf8",
  ).catch((error: NodeJS.ErrnoException) => {
    if (error.code === "ENOENT")
      throw new Error("The original new-character panel backup is missing.");
    throw error;
  });
  validateDefaultIniBackup(backup);
  const current = await readFile(defaultIni, "utf8");
  const originalSection = extractNamedSection(backup, sectionName);
  await atomicWrite(
    defaultIni,
    originalSection === null
      ? removeNamedSection(current, sectionName)
      : replaceOrAppendNamedSection(current, sectionName, originalSection),
  );
  return getNewCharacterPanelDefaultStatus(options);
}

export function safeCharacterName(characterName: string): string {
  const value = characterName.trim();
  if (!/^[A-Za-z][A-Za-z'-]{0,62}$/u.test(value))
    throw new Error("Character name is invalid for an INI panel snapshot.");
  return value;
}

export function safeSnapshotName(snapshotName: string): string {
  if (
    path.basename(snapshotName) !== snapshotName ||
    !SNAPSHOT_NAME.test(snapshotName)
  )
    throw new Error("Panel snapshot name is invalid.");
  return snapshotName;
}

function safeDisplayName(displayName: string): string {
  const value = displayName.trim();
  if (!value || value.length > 64 || /[\u0000-\u001f]/u.test(value))
    throw new Error("Panel snapshot name must be between 1 and 64 characters.");
  return value;
}

function metadataPath(snapshotDirectory: string, snapshotName: string): string {
  return path.join(
    snapshotDirectory,
    `${safeSnapshotName(snapshotName)}${SNAPSHOT_METADATA_SUFFIX}`,
  );
}

interface SnapshotMetadata {
  displayName?: string;
  sections?: string[];
  width?: number;
  height?: number;
}

async function readSnapshotMetadata(
  snapshotDirectory: string,
  snapshotName: string,
  fallbackDisplayName: string,
): Promise<{
  displayName: string;
  sections: string[];
  width?: number;
  height?: number;
}> {
  try {
    const parsed = JSON.parse(
      await readFile(metadataPath(snapshotDirectory, snapshotName), "utf8"),
    ) as SnapshotMetadata;
    const displayName =
      typeof parsed.displayName === "string"
        ? safeDisplayName(parsed.displayName)
        : fallbackDisplayName;
    const sections =
      Array.isArray(parsed.sections) &&
      parsed.sections.every((s) => typeof s === "string")
        ? (parsed.sections as string[])
        : [];
    const width =
      typeof parsed.width === "number" && Number.isFinite(parsed.width)
        ? parsed.width
        : undefined;
    const height =
      typeof parsed.height === "number" && Number.isFinite(parsed.height)
        ? parsed.height
        : undefined;
    return { displayName, sections, width, height };
  } catch {
    return { displayName: fallbackDisplayName, sections: [] };
  }
}

function timestampName(date: Date): string {
  return date
    .toISOString()
    .replace("T", "_")
    .replace(/:/gu, "-")
    .replace("Z", "");
}

export async function listIniSections(iniPath: string): Promise<string[]> {
  let text: string;
  try {
    text = await readFile(iniPath, "utf8");
  } catch (error) {
    if ((error as NodeJS.ErrnoException).code === "ENOENT") return [];
    throw error;
  }
  const sections: string[] = [];
  for (const match of text.matchAll(/(?:^|\r?\n)\[([^\]\r\n]+)\]/giu)) {
    sections.push(match[1]);
  }
  return sections;
}

export async function listCharactersInIniDirectory(
  iniDirectory: string,
): Promise<string[]> {
  let names: string[];
  try {
    names = await readdir(iniDirectory);
  } catch (error) {
    if ((error as NodeJS.ErrnoException).code === "ENOENT") return [];
    throw error;
  }
  return names
    .filter((name) => /^.+-5\.ini$/iu.test(name))
    .map((name) => name.slice(0, -".ini".length - 2));
}

export async function listPanelSnapshots(
  snapshotDirectory: string,
): Promise<PanelSnapshotEntry[]> {
  const names = await readdir(snapshotDirectory).catch(
    (error: NodeJS.ErrnoException) => {
      if (error.code === "ENOENT") return [];
      throw error;
    },
  );
  const entries = await Promise.all(
    names
      .filter((name) => SNAPSHOT_NAME.test(name))
      .map(async (name): Promise<PanelSnapshotEntry | undefined> => {
        const match = SNAPSHOT_NAME.exec(name);
        const fileStat = await stat(path.join(snapshotDirectory, name)).catch(
          () => undefined,
        );
        if (!match || !fileStat?.isFile()) return undefined;
        const meta = await readSnapshotMetadata(
          snapshotDirectory,
          name,
          match[2],
        );
        return {
          name,
          displayName: meta.displayName,
          sourceCharacter: match[2],
          createdAtMs: fileStat.mtimeMs,
          sizeBytes: fileStat.size,
          sections: meta.sections,
          width: meta.width,
          height: meta.height,
        };
      }),
  );
  return entries
    .filter((entry): entry is PanelSnapshotEntry => Boolean(entry))
    .sort((left, right) => right.createdAtMs - left.createdAtMs);
}

export async function snapshotCharacterPanels(options: {
  iniDirectory: string;
  snapshotDirectory: string;
  characterName: string;
  sections?: string[];
  displayName?: string;
  width?: number;
  height?: number;
  now?: Date;
}): Promise<PanelSnapshotEntry> {
  const characterName = safeCharacterName(options.characterName);
  const sections = options.sections?.length ? options.sections : ["Panels"];
  const currentIni = path.join(options.iniDirectory, `${characterName}-5.ini`);
  const iniText = await readFile(currentIni, "utf8");
  const parts: string[] = [];
  const saved: string[] = [];
  for (const section of sections) {
    const extracted = extractNamedSection(iniText, section);
    if (extracted === null) continue;
    parts.push(extracted);
    saved.push(section);
  }
  if (parts.length === 0)
    throw new Error(`${characterName}'s INI has none of the chosen settings.`);
  const displayName = options.displayName?.trim()
    ? safeDisplayName(options.displayName)
    : characterName;
  const content = parts.join("\n\n");
  await mkdir(options.snapshotDirectory, { recursive: true });
  const name = `${timestampName(options.now ?? new Date())}_${characterName}${SNAPSHOT_SUFFIX}`;
  const file = path.join(options.snapshotDirectory, name);
  await writeFile(file, `${content}\n`, { encoding: "utf8", flag: "wx" });
  const metaObj: SnapshotMetadata = {
    ...(displayName !== characterName ? { displayName } : {}),
    sections: saved,
    ...(options.width !== undefined ? { width: options.width } : {}),
    ...(options.height !== undefined ? { height: options.height } : {}),
  };
  const metaFile = metadataPath(options.snapshotDirectory, name);
  await writeFile(metaFile, `${JSON.stringify(metaObj, null, 2)}\n`, {
    encoding: "utf8",
  });
  const fileStat = await stat(file);
  return {
    name,
    displayName,
    sourceCharacter: characterName,
    createdAtMs: fileStat.mtimeMs,
    sizeBytes: fileStat.size,
    sections: saved,
    width: options.width,
    height: options.height,
  };
}

/** Saves sections that came from elsewhere (a share code) as a preset. */
export async function savePanelSnapshotSections(options: {
  snapshotDirectory: string;
  displayName: string;
  sections: Map<string, string>;
  now?: Date;
}): Promise<PanelSnapshotEntry> {
  const displayName = safeDisplayName(options.displayName);
  if (options.sections.size === 0)
    throw new Error("There are no settings to save.");
  const content = [...options.sections.values()]
    .map((section) => section.replace(/\r?\n$/u, ""))
    .join("\n\n");
  await mkdir(options.snapshotDirectory, { recursive: true });
  const name = `${timestampName(options.now ?? new Date())}_Shared${SNAPSHOT_SUFFIX}`;
  const file = path.join(options.snapshotDirectory, name);
  await writeFile(file, `${content}\n`, { encoding: "utf8", flag: "wx" });
  const sections = [...options.sections.keys()];
  await writeFile(
    metadataPath(options.snapshotDirectory, name),
    `${JSON.stringify({ displayName, sections }, null, 2)}\n`,
    { encoding: "utf8" },
  );
  const fileStat = await stat(file);
  return {
    name,
    displayName,
    sourceCharacter: "Shared",
    createdAtMs: fileStat.mtimeMs,
    sizeBytes: fileStat.size,
    sections,
  };
}

export async function renamePanelSnapshot(options: {
  snapshotDirectory: string;
  snapshotName: string;
  displayName: string;
}): Promise<void> {
  const snapshotName = safeSnapshotName(options.snapshotName);
  const displayName = safeDisplayName(options.displayName);
  await stat(path.join(options.snapshotDirectory, snapshotName)).then(
    (metadata) => {
      if (!metadata.isFile()) throw new Error("Panel snapshot does not exist.");
    },
    () => {
      throw new Error("Panel snapshot does not exist.");
    },
  );
  const destination = metadataPath(options.snapshotDirectory, snapshotName);
  // Keep the sections and resolution: they say what the snapshot holds.
  let existing: SnapshotMetadata = {};
  try {
    const parsed = JSON.parse(await readFile(destination, "utf8")) as unknown;
    if (parsed && typeof parsed === "object")
      existing = parsed as SnapshotMetadata;
  } catch {
    // No metadata yet, or unreadable: the name alone is still worth saving.
  }
  const temporary = `${destination}.${process.pid}.${Date.now()}.tmp`;
  await writeFile(
    temporary,
    `${JSON.stringify({ ...existing, displayName }, null, 2)}\n`,
    { encoding: "utf8", flag: "wx" },
  );
  try {
    await rm(destination, { force: true });
    await rename(temporary, destination);
  } catch (error) {
    await rm(temporary, { force: true }).catch(() => undefined);
    throw error;
  }
}

export async function deletePanelSnapshot(options: {
  snapshotDirectory: string;
  snapshotName: string;
}): Promise<void> {
  const snapshotName = safeSnapshotName(options.snapshotName);
  const snapshot = path.join(options.snapshotDirectory, snapshotName);
  await stat(snapshot).then(
    (metadata) => {
      if (!metadata.isFile()) throw new Error("Panel snapshot does not exist.");
    },
    () => {
      throw new Error("Panel snapshot does not exist.");
    },
  );
  await rm(snapshot);
  await rm(metadataPath(options.snapshotDirectory, snapshotName), {
    force: true,
  });
}

export async function applyPanelSnapshot(options: {
  iniDirectory: string;
  snapshotDirectory: string;
  characterName: string;
  snapshotName: string;
  sections?: string[];
}): Promise<void> {
  const characterName = safeCharacterName(options.characterName);
  const snapshotName = safeSnapshotName(options.snapshotName);
  const currentIni = path.join(options.iniDirectory, `${characterName}-5.ini`);
  const snapshotFile = path.join(options.snapshotDirectory, snapshotName);
  const [current, snapshotText] = await Promise.all([
    readFile(currentIni, "utf8"),
    readFile(snapshotFile, "utf8"),
  ]);
  // Determine which sections to apply: explicit arg > metadata > auto-detect.
  let sectionsToApply: string[];
  if (options.sections && options.sections.length > 0) {
    sectionsToApply = options.sections;
  } else {
    const meta = await readSnapshotMetadata(
      options.snapshotDirectory,
      snapshotName,
      "",
    );
    if (meta.sections.length > 0) {
      sectionsToApply = meta.sections;
    } else {
      sectionsToApply = await listIniSections(snapshotFile);
    }
  }
  let updated = current;
  for (const section of sectionsToApply) {
    const extracted = extractNamedSection(snapshotText, section);
    if (extracted !== null) {
      updated = replaceOrAppendNamedSection(updated, section, extracted);
    }
  }
  const temporary = path.join(
    options.iniDirectory,
    `.${characterName}-5.panels-${process.pid}-${Date.now()}.tmp`,
  );
  try {
    await writeFile(temporary, updated, {
      encoding: "utf8",
      flag: "wx",
    });
    await rename(temporary, currentIni);
  } catch (error) {
    await rm(temporary, { force: true }).catch(() => undefined);
    throw error;
  }
}
