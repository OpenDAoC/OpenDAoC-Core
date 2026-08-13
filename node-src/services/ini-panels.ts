import {
  mkdir,
  readFile,
  readdir,
  rename,
  rm,
  stat,
  writeFile,
} from "node:fs/promises";
import path from "node:path";

export interface PanelSnapshotEntry {
  name: string;
  sourceCharacter: string;
  createdAtMs: number;
  sizeBytes: number;
}

const SNAPSHOT_SUFFIX = ".panels.ini";
const SNAPSHOT_NAME =
  /^(\d{4}-\d{2}-\d{2}_\d{2}-\d{2}-\d{2}\.\d{3})_(.+)\.panels\.ini$/u;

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

function safeCharacterName(characterName: string): string {
  const value = characterName.trim();
  if (!/^[A-Za-z][A-Za-z'-]{0,62}$/u.test(value))
    throw new Error("Character name is invalid for an INI panel snapshot.");
  return value;
}

function safeSnapshotName(snapshotName: string): string {
  if (
    path.basename(snapshotName) !== snapshotName ||
    !SNAPSHOT_NAME.test(snapshotName)
  )
    throw new Error("Panel snapshot name is invalid.");
  return snapshotName;
}

function timestampName(date: Date): string {
  return date
    .toISOString()
    .replace("T", "_")
    .replace(/:/gu, "-")
    .replace("Z", "");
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
        const metadata = await stat(path.join(snapshotDirectory, name)).catch(
          () => undefined,
        );
        if (!match || !metadata?.isFile()) return undefined;
        return {
          name,
          sourceCharacter: match[2],
          createdAtMs: metadata.mtimeMs,
          sizeBytes: metadata.size,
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
  now?: Date;
}): Promise<PanelSnapshotEntry> {
  const characterName = safeCharacterName(options.characterName);
  const currentIni = path.join(options.iniDirectory, `${characterName}-5.ini`);
  const panels = extractPanelsSection(await readFile(currentIni, "utf8"));
  await mkdir(options.snapshotDirectory, { recursive: true });
  const name = `${timestampName(options.now ?? new Date())}_${characterName}${SNAPSHOT_SUFFIX}`;
  const file = path.join(options.snapshotDirectory, name);
  await writeFile(file, `${panels}\n`, { encoding: "utf8", flag: "wx" });
  const metadata = await stat(file);
  return {
    name,
    sourceCharacter: characterName,
    createdAtMs: metadata.mtimeMs,
    sizeBytes: metadata.size,
  };
}

export async function applyPanelSnapshot(options: {
  iniDirectory: string;
  snapshotDirectory: string;
  characterName: string;
  snapshotName: string;
}): Promise<void> {
  const characterName = safeCharacterName(options.characterName);
  const snapshotName = safeSnapshotName(options.snapshotName);
  const currentIni = path.join(options.iniDirectory, `${characterName}-5.ini`);
  const [current, snapshot] = await Promise.all([
    readFile(currentIni, "utf8"),
    readFile(path.join(options.snapshotDirectory, snapshotName), "utf8"),
  ]);
  const temporary = path.join(
    options.iniDirectory,
    `.${characterName}-5.panels-${process.pid}-${Date.now()}.tmp`,
  );
  try {
    await writeFile(temporary, replacePanelsSection(current, snapshot), {
      encoding: "utf8",
      flag: "wx",
    });
    await rename(temporary, currentIni);
  } catch (error) {
    await rm(temporary, { force: true }).catch(() => undefined);
    throw error;
  }
}
