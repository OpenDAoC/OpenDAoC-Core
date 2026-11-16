import { readFile, rm, stat } from "node:fs/promises";
import path from "node:path";
import { readOptionalIni, replaceIni } from "./spec-swap.ts";

export interface LiveSpecSwapRequest {
  characterName: string;
  previousSpecSwapId: number;
  newSpecSwapId: number;
  swapId: string;
}
type Journal = LiveSpecSwapRequest & {
  processId: number;
  phase: "prepared" | "committing" | "reloaded";
  incoming: string;
  outgoing: string;
};
export interface LiveSpecSwapOptions extends LiveSpecSwapRequest {
  directory: string;
  processId: number;
  phase: "prepare" | "reload" | "abort";
  native: (
    operation: "save-spec" | "reload-spec" | "restore-spec",
    character: string,
  ) => Promise<void>;
}
const pending = new Map<string, Promise<unknown>>();

// Slots 1-3 hold the specs' bars; 4-6 and 7-9 the same specs' bolster bars
// (Thidranki, Old Frontiers), swapped in by the server while bolstered.
export const MAX_QUICKBAR_SLOT = 9;
const FIRST_BOLSTER_SLOT = 4;

// A fresh slot keeps the player's windows/settings but has no inherited bars.
// GroupSize=10 makes the native loader clear all 100 positions on all 3 bars.
export function emptyQuickbars(source: Buffer): Buffer {
  let quickbar = false;
  const lines = source
    .toString("latin1")
    .split(/\r?\n/)
    .filter((line) => {
      const section = /^\s*\[([^\]]+)\]/.exec(line);
      if (section) quickbar = /^Quickbar[23]?$/i.test(section[1].trim());
      return !quickbar;
    });
  return Buffer.from(
    lines.join("\r\n") +
      "\r\n[Quickbar]\r\nGroupSize=10\r\n[Quickbar2]\r\nGroupSize=10\r\n[Quickbar3]\r\nGroupSize=10\r\n",
    "latin1",
  );
}

export async function handleLiveSpecSwap(
  options: LiveSpecSwapOptions,
): Promise<void> {
  if (
    !/^[A-Za-z]{1,30}$/.test(options.characterName) ||
    !/^[a-f0-9]{32}$/.test(options.swapId)
  )
    throw new Error("Invalid live spec swap identity.");
  if (
    ![options.previousSpecSwapId, options.newSpecSwapId].every(
      (id) => Number.isInteger(id) && id >= 1 && id <= MAX_QUICKBAR_SLOT,
    ) ||
    options.previousSpecSwapId === options.newSpecSwapId
  )
    throw new Error("Invalid live spec slots.");
  if (!Number.isInteger(options.processId) || options.processId <= 0)
    throw new Error("DAoC process is not running.");
  if (!["prepare", "reload", "abort"].includes(options.phase))
    throw new Error("Invalid live spec swap phase.");
  const file = path.resolve(
    options.directory,
    options.characterName + "-5.ini",
  );
  const key = process.platform === "win32" ? file.toLowerCase() : file;
  const operation = (
    pending.get(key)?.catch(() => {}) ?? Promise.resolve()
  ).then(() => run(options, file));
  pending.set(key, operation);
  try {
    await operation;
  } finally {
    if (pending.get(key) === operation) pending.delete(key);
  }
}

async function run(options: LiveSpecSwapOptions, file: string): Promise<void> {
  const journalPath = file + ".live-spec-swap.json";
  const bytes = await readOptionalIni(journalPath);
  let journal: Journal | undefined = bytes
    ? JSON.parse(bytes.toString("utf8"))
    : undefined;
  const same = journal?.swapId === options.swapId;
  if (
    same &&
    (journal!.characterName !== options.characterName ||
      journal!.previousSpecSwapId !== options.previousSpecSwapId ||
      journal!.newSpecSwapId !== options.newSpecSwapId ||
      journal!.processId !== options.processId)
  )
    throw new Error(
      "The pending spec swap belongs to a different game session.",
    );
  const writeJournal = () =>
    replaceIni(journalPath, Buffer.from(JSON.stringify(journal)));
  const nativeIdentity = options.characterName + "|" + options.swapId;
  if (options.phase === "prepare") {
    // Includes partial/failed reloads: never re-save the old bars over a slot.
    if (same) return;
    // A new server transaction proves the old one was aborted/completed.
    // Read the incoming file before any native save or outgoing replacement.
    const incoming = await readOptionalIni(
      path.join(
        options.directory,
        options.characterName + "-5-" + options.newSpecSwapId + ".ini",
      ),
    );
    const started = Date.now();
    await options.native("save-spec", nativeIdentity);
    const metadata = await stat(file);
    if (
      !metadata.isFile() ||
      metadata.size === 0 ||
      metadata.mtimeMs < started - 2000
    )
      throw new Error("The game did not write a fresh quickbar profile.");
    // A disconnect can lose the server acknowledgement after activation.
    // Its next request identifies the actual active slot. Recover that slot
    // before saving it, instead of overwriting its backup with stale memory.
    if (journal && journal.phase !== "reloaded") {
      const recovery =
        journal.newSpecSwapId === options.previousSpecSwapId
          ? journal.incoming
          : journal.phase === "committing" &&
              journal.previousSpecSwapId === options.previousSpecSwapId
            ? journal.outgoing
            : undefined;
      if (recovery !== undefined) {
        await replaceIni(file, Buffer.from(recovery, "base64"));
        await options.native("restore-spec", nativeIdentity);
      }
    }
    const outgoing = await readFile(file);
    await replaceIni(
      path.join(
        options.directory,
        options.characterName + "-5-" + options.previousSpecSwapId + ".ini",
      ),
      outgoing,
    );
    journal = {
      characterName: options.characterName,
      previousSpecSwapId: options.previousSpecSwapId,
      newSpecSwapId: options.newSpecSwapId,
      swapId: options.swapId,
      processId: options.processId,
      phase: "prepared",
      outgoing: outgoing.toString("base64"),
      // Bolster bars start as a copy of the bars they replace: the server only
      // appends the styles a bolster grants, so every existing entry stays valid.
      incoming: (
        incoming ??
        (options.newSpecSwapId >= FIRST_BOLSTER_SLOT
          ? outgoing
          : emptyQuickbars(outgoing))
      ).toString("base64"),
    };
    await writeJournal();
    return;
  }
  if (!same) {
    if (options.phase === "abort") return;
    throw new Error("The outgoing quickbars have not been saved.");
  }
  if (options.phase === "abort") {
    if (journal!.phase === "prepared") {
      await replaceIni(file, Buffer.from(journal!.outgoing, "base64"));
      await options.native("reload-spec", nativeIdentity);
      await rm(journalPath);
    }
    return;
  }
  if (journal!.phase === "reloaded") return;
  journal!.phase = "committing";
  await writeJournal();
  await replaceIni(file, Buffer.from(journal!.incoming, "base64"));
  await options.native("reload-spec", nativeIdentity);
  journal!.phase = "reloaded";
  await writeJournal();
}
