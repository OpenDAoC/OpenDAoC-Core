import { mkdir, readdir, readFile, stat, writeFile } from "node:fs/promises";
import path from "node:path";

const REALMWAR_FILES = [
  "realmwar_alb.xml",
  "realmwar_hib.xml",
  "realmwar_mid.xml",
] as const;

const BLACKTHORN_REGION_PATCHES = [
  {
    comments: ["; [BT] Custom", "; Dodens Gruva"],
    lines: [
      "[region246]",
      "zone_count=1",
      "zone_width=256",
      "zone_height=256",
      "zone0_number=246",
      "zone0_left=0",
      "zone0_top=0",
      "zone0_offsetx=18452",
      "zone0_offsety=16125",
      "zone0_width=21707",
      "zone0_height=21707",
      "zone0_desc=",
    ],
    blankBefore: false,
  },
  {
    comments: ["; Summoner's Hall"],
    lines: [
      "[region248]",
      "zone_count=1",
      "zone_width=256",
      "zone_height=256",
      "zone0_number=248",
      "zone0_left=0",
      "zone0_top=0",
      "zone0_offsetx=12000",
      "zone0_offsety=17000",
      "zone0_width=25000",
      "zone0_height=25000",
      "zone0_desc=",
    ],
    blankBefore: true,
  },
  {
    comments: ["; Marfach Caverns"],
    lines: [
      "[region276]",
      "zone_count=1",
      "zone_width=256",
      "zone_height=256",
      "zone0_number=276",
      "zone0_left=0",
      "zone0_top=0",
      "zone0_offsetx=13000",
      "zone0_offsety=18000",
      "zone0_width=20000",
      "zone0_height=20000",
      "zone0_desc=",
    ],
    blankBefore: true,
  },
  {
    comments: ["; Hall of the Corrupt"],
    lines: [
      "[region277]",
      "zone_count=1",
      "zone_width=256",
      "zone_height=256",
      "zone0_number=277",
      "zone0_left=0",
      "zone0_top=0",
      "zone0_offsetx=15000",
      "zone0_offsety=21500",
      "zone0_width=13000",
      "zone0_height=13000",
      "zone0_desc=",
    ],
    blankBefore: true,
  },
] as const;

const REGION_REMAPS = new Map([
  [1, 239],
  [100, 240],
  [200, 241],
]);

const BATTLEGROUND_REGION_IDS = new Set([239, 240, 241]);

interface RegionSection {
  start: number;
  end: number;
  dataEnd: number;
  regionId: number;
  zone0Number?: number;
}

function splitLines(value: string): string[] {
  const lines: string[] = [];
  let start = 0;
  while (start < value.length) {
    const newline = value.indexOf("\n", start);
    if (newline < 0) {
      lines.push(value.slice(start));
      break;
    }
    lines.push(value.slice(start, newline + 1));
    start = newline + 1;
  }
  return lines;
}

function lineContent(value: string): string {
  return value.replace(/\r?\n$/, "");
}

function activeRegionId(value: string): number | undefined {
  const match = /^\s*\[\s*region\s*(\d+)\s*\]\s*$/i.exec(lineContent(value));
  if (!match) return undefined;
  const regionId = Number(match[1]);
  return Number.isSafeInteger(regionId) ? regionId : undefined;
}

function zone0Number(value: string): number | undefined {
  const match = /^\s*zone0_number\s*=\s*(-?\d+)/i.exec(lineContent(value));
  if (!match) return undefined;
  const parsed = Number(match[1]);
  return Number.isSafeInteger(parsed) ? parsed : undefined;
}

function isDataLine(value: string): boolean {
  const trimmed = lineContent(value).trim();
  return trimmed.length > 0 && !trimmed.startsWith(";");
}

function findSections(lines: string[]): RegionSection[] {
  const starts: Array<{ index: number; regionId: number }> = [];
  for (const [index, line] of lines.entries()) {
    const regionId = activeRegionId(line);
    if (regionId !== undefined) starts.push({ index, regionId });
  }

  return starts.map((section, index) => {
    const end = starts[index + 1]?.index ?? lines.length;
    const dataEnd = (() => {
      for (let lineIndex = end - 1; lineIndex >= section.index; lineIndex--) {
        if (isDataLine(lines[lineIndex])) return lineIndex + 1;
      }
      return section.index + 1;
    })();
    return {
      start: section.index,
      end,
      dataEnd,
      regionId: section.regionId,
      zone0Number: lines
        .slice(section.index, end)
        .map(zone0Number)
        .find((value) => value !== undefined),
    };
  });
}

function commentLine(value: string): string {
  const content = lineContent(value);
  const newline = value.slice(content.length);
  if (!content.trim() || content.trimStart().startsWith(";")) return value;
  return `;${content}${newline}`;
}

function replaceRegionHeader(value: string, regionId: number): string {
  const content = lineContent(value);
  const newline = value.slice(content.length);
  const match = /^(\s*)\[\s*region\s*\d+\s*\](\s*)$/i.exec(content);
  if (!match) return value;
  return `${match[1]}[region${String(regionId).padStart(3, "0")}]${match[2]}${newline}`;
}

function lineEnding(value: string): string {
  if (value.includes("\r\n")) return "\r\n";
  if (value.includes("\n")) return "\n";
  return "\r\n";
}

function isSectionHeader(value: string): boolean {
  const trimmed = lineContent(value).trim();
  return trimmed.startsWith("[") && trimmed.endsWith("]");
}

function normalizedRegionHeader(value: string): string {
  return lineContent(value).trim().replace(/\s+/g, "").toLowerCase();
}

function renderLines(lines: readonly string[], ending: string): string {
  return lines.map((line) => `${line}${ending}`).join("");
}

function ensureBlankLineBeforeAppend(value: string, ending: string): string {
  if (!value) return value;
  let result = value;
  if (result.length > 0 && !result.endsWith("\n")) result += ending;
  if (!result.endsWith(`${ending}${ending}`)) result += ending;
  return result;
}

function ensureRegionComments(
  value: string,
  patch: (typeof BLACKTHORN_REGION_PATCHES)[number],
  ending: string,
): { text: string; changed: boolean } {
  const lines = splitLines(value);
  const header = normalizedRegionHeader(patch.lines[0]);
  const headerIndex = lines.findIndex(
    (line) => normalizedRegionHeader(line) === header,
  );
  if (headerIndex < 0) return { text: value, changed: false };

  let commentStart = headerIndex;
  while (
    commentStart > 0 &&
    lineContent(lines[commentStart - 1])
      .trimStart()
      .startsWith(";")
  ) {
    commentStart--;
  }

  const expected = renderLines(patch.comments, ending);
  const current = lines.slice(commentStart, headerIndex).join("");
  if (current !== expected) {
    let replacement = "";
    if (
      patch.blankBefore &&
      commentStart > 0 &&
      lineContent(lines[commentStart - 1]).trim()
    ) {
      replacement += ending;
    }
    replacement += expected;
    lines.splice(
      commentStart,
      headerIndex - commentStart,
      ...splitLines(replacement),
    );
    return { text: lines.join(""), changed: true };
  }

  if (
    patch.blankBefore &&
    commentStart > 0 &&
    lineContent(lines[commentStart - 1]).trim()
  ) {
    lines.splice(commentStart, 0, ending);
    return { text: lines.join(""), changed: true };
  }

  return { text: value, changed: false };
}

function applyBlackthornRegionPatch(
  value: string,
  patch: (typeof BLACKTHORN_REGION_PATCHES)[number],
  ending: string,
): { text: string; changed: boolean } {
  const lines = splitLines(value);
  const header = normalizedRegionHeader(patch.lines[0]);
  const headerIndex = lines.findIndex(
    (line) => normalizedRegionHeader(line) === header,
  );
  const rendered = splitLines(renderLines(patch.lines, ending));

  if (headerIndex < 0) {
    return {
      text: `${ensureBlankLineBeforeAppend(value, ending)}${renderLines(
        patch.comments,
        ending,
      )}${renderLines(patch.lines, ending)}`,
      changed: true,
    };
  }

  let sectionEnd = lines.length;
  for (let index = headerIndex + 1; index < lines.length; index++) {
    if (isSectionHeader(lines[index])) {
      sectionEnd = index;
      break;
    }
  }

  let dataEnd = headerIndex;
  for (let index = sectionEnd - 1; index >= headerIndex; index--) {
    const trimmed = lineContent(lines[index]).trim();
    if (trimmed && !trimmed.startsWith(";")) {
      dataEnd = index;
      break;
    }
  }

  const current = lines.slice(headerIndex, dataEnd + 1).join("");
  const expected = rendered.join("");
  if (current === expected) return { text: value, changed: false };
  lines.splice(headerIndex, dataEnd - headerIndex + 1, ...rendered);
  return { text: lines.join(""), changed: true };
}

function patchRegionsText(
  value: string,
  includeBlackthornRegions = false,
): { text: string; changed: boolean } {
  const lines = splitLines(value);
  const sections = findSections(lines);
  const commentLineIndexes = new Set<number>();
  const remappedHeaders = new Map<number, number>();

  for (const section of sections) {
    const remappedRegion = REGION_REMAPS.get(section.regionId);
    if (remappedRegion !== undefined) {
      remappedHeaders.set(section.start, remappedRegion);
      continue;
    }

    // The numeric zone id distinguishes the original battleground entry from
    // a region that was already remapped on an earlier update. Descriptions,
    // comments, and UI-specific names are intentionally ignored.
    if (
      BATTLEGROUND_REGION_IDS.has(section.regionId) &&
      section.zone0Number === section.regionId
    ) {
      for (
        let lineIndex = section.start;
        lineIndex < section.dataEnd;
        lineIndex++
      ) {
        commentLineIndexes.add(lineIndex);
      }
    }
  }

  let changed = false;
  const patched = lines.map((line, index) => {
    const remappedRegion = remappedHeaders.get(index);
    if (remappedRegion !== undefined) {
      const replacement = replaceRegionHeader(line, remappedRegion);
      changed ||= replacement !== line;
      return replacement;
    }

    if (commentLineIndexes.has(index)) {
      const replacement = commentLine(line);
      changed ||= replacement !== line;
      return replacement;
    }
    return line;
  });

  let text = patched.join("");
  if (includeBlackthornRegions) {
    const ending = lineEnding(text);
    for (const regionPatch of BLACKTHORN_REGION_PATCHES) {
      const comments = ensureRegionComments(text, regionPatch, ending);
      text = comments.text;
      changed ||= comments.changed;
      const region = applyBlackthornRegionPatch(text, regionPatch, ending);
      text = region.text;
      changed ||= region.changed;
    }
  }

  return { text, changed };
}

export interface RegionsDatPatchResult {
  scanned: string[];
  changed: string[];
}

export interface CustomUiPatchOptions {
  /** Bundled realm-war XML directory used by BobsUI. */
  realmwarXmlDirectory?: string;
}

async function collectRegionsDatFiles(
  directory: string,
  signal?: AbortSignal,
): Promise<string[]> {
  signal?.throwIfAborted();
  let entries;
  try {
    entries = await readdir(directory, { withFileTypes: true });
  } catch (error) {
    if ((error as NodeJS.ErrnoException).code === "ENOENT") return [];
    throw error;
  }

  const files: string[] = [];
  for (const entry of entries) {
    signal?.throwIfAborted();
    const entryPath = path.join(directory, entry.name);
    if (entry.isDirectory()) {
      files.push(...(await collectRegionsDatFiles(entryPath, signal)));
    } else if (entry.isFile() && entry.name.toLowerCase() === "regions.dat") {
      files.push(entryPath);
    }
  }
  return files;
}

async function isFile(file: string): Promise<boolean> {
  return stat(file).then(
    (value) => value.isFile(),
    () => false,
  );
}

async function isDirectory(directory: string): Promise<boolean> {
  return stat(directory).then(
    (value) => value.isDirectory(),
    () => false,
  );
}

async function syncRealmwarFiles(
  sourceDirectory: string,
  destinationDirectory: string,
  signal?: AbortSignal,
  sourceLabel = "realm-war bundle",
): Promise<void> {
  await mkdir(destinationDirectory, { recursive: true });
  for (const fileName of REALMWAR_FILES) {
    signal?.throwIfAborted();
    const source = path.join(sourceDirectory, fileName);
    const destination = path.join(destinationDirectory, fileName);
    const contents = await readFile(source).catch(() => {
      throw new Error(`Required ${sourceLabel} file '${source}' is missing.`);
    });
    const existing = await readFile(destination).catch(() => undefined);
    if (existing && Buffer.compare(existing, contents) === 0) continue;
    await writeFile(destination, contents);
  }
}

/**
 * Patch every custom UI regions.dat independently of branding. Realm War XML
 * files use the UI-specific source selected below.
 */
export async function patchCustomUiRegions(
  gamePath: string,
  signal?: AbortSignal,
  options: CustomUiPatchOptions = {},
): Promise<RegionsDatPatchResult> {
  const customUiPath = path.join(gamePath, "ui", "custom");
  const bysanUiDetected = await isFile(path.join(customUiPath, "bysanUI.exe"));
  const bobsUiDetected = await isDirectory(
    path.join(customUiPath, "Options", "- Bobs UI -"),
  );

  if (!(await isDirectory(customUiPath))) return { scanned: [], changed: [] };

  const isBysanOrUnbranded = bysanUiDetected || !bobsUiDetected;
  if (isBysanOrUnbranded) {
    await syncRealmwarFiles(
      path.join(gamePath, "ui", "atlantis"),
      customUiPath,
      signal,
      "Atlantis UI",
    );
  } else {
    if (!options.realmwarXmlDirectory) {
      throw new Error(
        "Bundled realm-war XML files are unavailable for BobsUI patching.",
      );
    }
    await syncRealmwarFiles(
      options.realmwarXmlDirectory,
      customUiPath,
      signal,
      "bundled BobsUI",
    );
  }

  const files = await collectRegionsDatFiles(customUiPath, signal);
  const canonicalRegionsPath = path.join(customUiPath, "Maps", "regions.dat");
  const changed: string[] = [];

  for (const file of files) {
    signal?.throwIfAborted();
    const original = await readFile(file);
    const result = patchRegionsText(
      original.toString("latin1"),
      (bysanUiDetected || bobsUiDetected) && file === canonicalRegionsPath,
    );
    if (!result.changed) continue;
    await writeFile(file, Buffer.from(result.text, "latin1"));
    changed.push(file);
  }

  return { scanned: files, changed };
}
