import { readdir, readFile, writeFile } from "node:fs/promises";
import path from "node:path";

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

function patchRegionsText(value: string): { text: string; changed: boolean } {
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

  return { text: patched.join(""), changed };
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

export interface RegionsDatPatchResult {
  scanned: string[];
  changed: string[];
}

/** Patch every custom UI regions.dat without depending on UI branding. */
export async function patchCustomUiRegions(
  gamePath: string,
  signal?: AbortSignal,
): Promise<RegionsDatPatchResult> {
  const customUiPath = path.join(gamePath, "ui", "custom");
  const files = await collectRegionsDatFiles(customUiPath, signal);
  const changed: string[] = [];

  for (const file of files) {
    signal?.throwIfAborted();
    const original = await readFile(file);
    const result = patchRegionsText(original.toString("latin1"));
    if (!result.changed) continue;
    await writeFile(file, Buffer.from(result.text, "latin1"));
    changed.push(file);
  }

  return { scanned: files, changed };
}
