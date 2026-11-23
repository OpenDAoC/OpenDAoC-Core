import assert from "node:assert/strict";
import { mkdtemp, readFile, rm, writeFile, mkdir } from "node:fs/promises";
import os from "node:os";
import path from "node:path";
import { test } from "node:test";
import { setTimeout as delay } from "node:timers/promises";
import { CefLifecycle } from "./cef-lifecycle.ts";
import {
  createLauncherServiceContext,
  createLauncherServiceHandlers,
} from "../integration.ts";
import {
  handleLiveSpecSwap,
  emptyQuickbars,
  renameQuickbarSpells,
  type LiveSpecSwapOptions,
} from "./live-spec-swap.ts";

const spec1 = "[Panels]\r\nMain=1\r\n[Quickbar]\r\nHotkey_0=spec-one-spell\r\n";
const spec2 = "[Panels]\r\nMain=1\r\n[Quickbar]\r\nHotkey_0=spec-two-spell\r\n";

test(
  "a concurrent layout flush cannot overwrite incoming quickbars or the next backup",
  { timeout: 10000 },
  async (t) => {
    const directory = await mkdtemp(
      path.join(os.tmpdir(), "bt-live-spec-race-"),
    );
    t.after(() => rm(directory, { force: true, recursive: true }));
    const ini = path.join(
      directory,
      "Electronic Arts",
      "Dark Age of Camelot",
      "Blackthorn",
    );
    await mkdir(ini, { recursive: true });
    const file = path.join(ini, "Tester-5.ini");
    await writeFile(path.join(ini, "Tester-5-2.ini"), spec2);
    let memory = spec1;
    let releaseSave!: () => void;
    const saveGate = new Promise<void>((resolve) => {
      releaseSave = resolve;
    });
    let saveStarted!: () => void;
    const started = new Promise<void>((resolve) => {
      saveStarted = resolve;
    });
    let reloadQueued!: () => void;
    const queued = new Promise<void>((resolve) => {
      reloadQueued = resolve;
    });
    // Use the real native-command queue, replacing only the external executable.
    const lifecycle = Object.create(CefLifecycle.prototype);
    lifecycle.profileIniQueue = Promise.resolve();
    // The game was launched with BTUI inside DAoC, so the bridge is up.
    Object.defineProperty(lifecycle, "started", { get: () => true });
    lifecycle.applyProfileIni = async (operation: string) => {
      if (operation === "save") {
        saveStarted();
        await saveGate;
        await writeFile(file, memory);
      } else if (operation === "save-spec") {
        await writeFile(file, memory);
      } else memory = await readFile(file, "utf8");
    };
    lifecycle.requestProfileIni = (
      operation: Parameters<CefLifecycle["requestProfileIni"]>[0],
      character: string,
    ) => {
      const result = CefLifecycle.prototype.requestProfileIni.call(
        lifecycle,
        operation,
        character,
      );
      if (operation === "reload-spec") reloadQueued();
      return result;
    };
    const context = await createLauncherServiceContext({
      executableDirectory: directory,
      platform: "win32",
      environment: { APPDATA: directory },
    });
    context.state.daocPid = 77;
    const handlers = createLauncherServiceHandlers(context, {
      cefLifecycle: lifecycle,
    });
    const request = {
      characterName: "Tester",
      previousSpecSwapId: 1,
      newSpecSwapId: 2,
      swapId: "a".repeat(32),
    };
    await handlers.handleLiveSpecSwap(request, "prepare");
    const layoutRead = handlers.getIniCopyState("Tester");
    await started;
    const reload = handlers.handleLiveSpecSwap(request, "reload");
    // Before the fix the reload reaches the native queue while the save is still
    // blocked. Afterwards the whole swap waits, so release the save after a bound.
    await Promise.race([queued, delay(1000)]);
    releaseSave();
    await Promise.all([layoutRead, reload]);
    assert.equal(memory, spec2);
    await handlers.handleLiveSpecSwap(
      {
        ...request,
        previousSpecSwapId: 2,
        newSpecSwapId: 1,
        swapId: "b".repeat(32),
      },
      "prepare",
    );
    assert.equal(
      await readFile(path.join(ini, "Tester-5-2.ini"), "utf8"),
      spec2,
    );
    await handlers.handleLiveSpecSwap(
      {
        ...request,
        previousSpecSwapId: 2,
        newSpecSwapId: 1,
        swapId: "b".repeat(32),
      },
      "reload",
    );
    assert.equal(memory, spec1);
  },
);

test("live swap discovers an already-running game when the launcher has no cached PID", async (t) => {
  const directory = await mkdtemp(
    path.join(os.tmpdir(), "bt-live-spec-context-"),
  );
  t.after(() => rm(directory, { force: true, recursive: true }));
  const iniDirectory = path.join(
    directory,
    "Electronic Arts",
    "Dark Age of Camelot",
    "Blackthorn",
  );
  await mkdir(iniDirectory, { recursive: true });
  const file = path.join(iniDirectory, "Tester-5.ini");
  await writeFile(path.join(iniDirectory, "Tester-5-2.ini"), spec2);
  let running = true;
  const context = await createLauncherServiceContext({
    executableDirectory: directory,
    platform: "win32",
    environment: { APPDATA: directory },
    processes: {
      list: async () => (running ? [{ pid: 77, name: "game1127.dll" }] : []),
      commandExists: async () => false,
      run: async () => ({ stdout: "", stderr: "", exitCode: 0 }),
      spawn: () => {
        throw new Error("not used");
      },
    },
  });
  const calls: string[] = [];
  let memory = spec1;
  const handlers = createLauncherServiceHandlers(context, {
    cefLifecycle: {
      async requestProfileIni(operation: string, character: string) {
        calls.push(`${operation}:${character}`);
        if (operation === "save-spec") await writeFile(file, memory);
        else memory = await readFile(file, "utf8");
      },
    } as never,
  });
  const request = {
    characterName: "Tester",
    previousSpecSwapId: 1,
    newSpecSwapId: 2,
    swapId: "a".repeat(32),
  };
  assert.equal(context.state.daocPid, 0);
  await handlers.handleLiveSpecSwap(request, "prepare");
  assert.equal(context.state.daocPid, 77);
  assert.equal(context.state.daocActive, true);
  assert.equal(memory, spec1);
  await handlers.handleLiveSpecSwap(request, "reload");
  assert.equal(memory, spec2);
  assert.equal(
    await readFile(path.join(iniDirectory, "Tester-5-1.ini"), "utf8"),
    spec1,
  );
  assert.deepEqual(calls, [
    `save-spec:Tester|${request.swapId}`,
    `reload-spec:Tester|${request.swapId}`,
  ]);

  // With no discoverable game, reject before contacting the bridge or saving bars.
  running = false;
  context.state.daocPid = 0;
  await assert.rejects(
    handlers.handleLiveSpecSwap(
      { ...request, swapId: "b".repeat(32) },
      "prepare",
    ),
    /DAoC process is not running/,
  );
  assert.equal(calls.length, 2);
});

async function fixture(t: { after: (fn: () => Promise<void>) => void }) {
  const directory = await mkdtemp(path.join(os.tmpdir(), "bt-live-spec-"));
  t.after(() => rm(directory, { force: true, recursive: true }));
  const file = path.join(directory, "Tester-5.ini");
  let memory = spec1;
  let reloadFails = false;
  const calls: string[] = [];
  const options: LiveSpecSwapOptions = {
    directory,
    characterName: "Tester",
    previousSpecSwapId: 1,
    newSpecSwapId: 2,
    swapId: "a".repeat(32),
    processId: 1234,
    phase: "prepare",
    native: async (operation) => {
      calls.push(operation);
      if (operation === "save-spec") await writeFile(file, memory);
      else {
        if (reloadFails) throw new Error("Native reload failed");
        memory = await readFile(file, "utf8");
      }
    },
  };
  return {
    options,
    file,
    calls,
    get memory() {
      return memory;
    },
    set memory(value: string) {
      memory = value;
    },
    failReload(value: boolean) {
      reloadFails = value;
    },
    slot: (id: number) => path.join(directory, "Tester-5-" + id + ".ini"),
  };
}

test("live round trip retains different bars and deletion only affects its own spec", async (t) => {
  const f = await fixture(t);
  await writeFile(f.slot(2), spec2);
  await handleLiveSpecSwap(f.options);
  assert.equal(f.memory, spec1, "preparation does not replace live bars");
  // A skill update may remove an invalid outgoing spell before reload.
  f.memory = "[Quickbar]\r\n";
  await handleLiveSpecSwap({ ...f.options, phase: "reload" });
  assert.equal(f.memory, spec2);
  assert.equal(await readFile(f.slot(1), "utf8"), spec1);
  f.memory = "[Quickbar]\r\nHotkey_1=another-spec-two-spell\r\n";
  const returning = {
    ...f.options,
    previousSpecSwapId: 2,
    newSpecSwapId: 1,
    swapId: "b".repeat(32),
  };
  await handleLiveSpecSwap(returning);
  await handleLiveSpecSwap({ ...returning, phase: "reload" });
  assert.equal(f.memory, spec1);
  assert.match(await readFile(f.slot(2), "utf8"), /another-spec-two-spell/);
});

test("first visit creates empty bars, preserving window settings and clearing every bar", async (t) => {
  const f = await fixture(t);
  await handleLiveSpecSwap(f.options);
  await handleLiveSpecSwap({ ...f.options, phase: "reload" });
  assert.match(f.memory, /Main=1/);
  assert.doesNotMatch(f.memory, /Hotkey_/);
  assert.equal((f.memory.match(/GroupSize=10/g) ?? []).length, 3);
  assert.equal(await readFile(f.slot(1), "utf8"), spec1);
  assert.doesNotMatch(
    emptyQuickbars(
      Buffer.from("[QUICKBAR2]\nHotkey_99=spell\n[Chat]\nA=B"),
    ).toString(),
    /spell/,
  );
});

test("duplicate prepare and failed reload retries never overwrite either saved spec", async (t) => {
  const f = await fixture(t);
  await writeFile(f.slot(2), spec2);
  await Promise.all([
    handleLiveSpecSwap(f.options),
    handleLiveSpecSwap(f.options),
  ]);
  assert.deepEqual(f.calls, ["save-spec"]);
  f.failReload(true);
  await assert.rejects(handleLiveSpecSwap({ ...f.options, phase: "reload" }));
  f.memory = "invalid outgoing bars after skills changed";
  await handleLiveSpecSwap(f.options);
  f.failReload(false);
  await handleLiveSpecSwap({ ...f.options, phase: "reload" });
  f.memory = "user edited restored bars";
  await handleLiveSpecSwap({ ...f.options, phase: "reload" });
  assert.equal(
    f.memory,
    "user edited restored bars",
    "duplicate completion does not undo edits",
  );
  assert.equal(await readFile(f.slot(1), "utf8"), spec1);
  assert.equal(await readFile(f.slot(2), "utf8"), spec2);
  assert.equal(f.calls.filter((op) => op === "save-spec").length, 1);
});

test("unreadable destination and missing native support fail before outgoing backup changes", async (t) => {
  const f = await fixture(t);
  await mkdir(f.slot(2));
  await assert.rejects(handleLiveSpecSwap(f.options));
  assert.deepEqual(f.calls, []);
  await rm(f.slot(2), { recursive: true });
  await assert.rejects(
    handleLiveSpecSwap({
      ...f.options,
      native: async () => {
        throw new Error("old bridge");
      },
    }),
  );
  await assert.rejects(readFile(f.slot(1)));
});

test("server rejection restores original memory after rollback, and a new process cannot reuse a pending save", async (t) => {
  const f = await fixture(t);
  await handleLiveSpecSwap(f.options);
  f.memory = "bars affected by rejected skill update";
  await assert.rejects(handleLiveSpecSwap({ ...f.options, processId: 9876 }));
  await handleLiveSpecSwap({ ...f.options, phase: "abort" });
  assert.equal(f.memory, spec1);
});

test("a reconnect after lost commit or failed reload recovers the active slot before backing it up", async (t) => {
  const f = await fixture(t);
  await writeFile(f.slot(2), spec2);
  await handleLiveSpecSwap(f.options);
  // Server committed spec 2, but the game/launcher disconnected before reload.
  // A new authenticated request reports spec 2 as the outgoing active slot.
  f.memory = "stale spec-one bars";
  const next = {
    ...f.options,
    processId: 9876,
    swapId: "b".repeat(32),
    previousSpecSwapId: 2,
    newSpecSwapId: 1,
  };
  await handleLiveSpecSwap(next);
  assert.equal(f.memory, spec2);
  assert.equal(await readFile(f.slot(2), "utf8"), spec2);
  await handleLiveSpecSwap({ ...next, phase: "reload" });
  assert.equal(f.memory, spec1);
});

test("panel snapshots read the INI on disk when the game bridge is not running", async (t) => {
  const directory = await mkdtemp(path.join(os.tmpdir(), "bt-panel-no-cef-"));
  t.after(() => rm(directory, { force: true, recursive: true }));
  const iniDirectory = path.join(
    directory,
    "Electronic Arts",
    "Dark Age of Camelot",
    "Blackthorn",
  );
  await mkdir(iniDirectory, { recursive: true });
  await writeFile(path.join(iniDirectory, "Tester-5.ini"), spec1);
  const context = await createLauncherServiceContext({
    executableDirectory: directory,
    platform: "win32",
    environment: { APPDATA: directory },
  });
  context.state.daocPid = 77;
  // The companion display never starts the lifecycle, so it has no session.
  const lifecycle = Object.create(CefLifecycle.prototype) as CefLifecycle;
  const handlers = createLauncherServiceHandlers(context, {
    cefLifecycle: lifecycle,
  });

  const entry = await handlers.snapshotCharacterPanels("Tester", ["Panels"]);
  assert.equal(entry.sourceCharacter, "Tester");
  assert.equal(entry.width, undefined);
  assert.equal(
    await readFile(
      path.join(
        path.dirname(context.config.file),
        "ini-panel-snapshots",
        entry.name,
      ),
      "utf8",
    ),
    "[Panels]\r\nMain=1\n",
  );

  // Copying works from the files alone: the logged-in target is written now
  // and its copied sections are guarded until the game exits.
  await writeFile(
    path.join(iniDirectory, "Scout-5.ini"),
    "[Panels]\r\nMain=2\r\n[Quickbar]\r\nHotkey_0=scout\r\n",
  );
  const copied = await handlers.copyIniSettings({
    source: { kind: "character", name: "Scout" },
    sections: ["Panels"],
    targets: ["Tester"],
    liveCharacter: "Tester",
  });
  assert.deepEqual(
    copied.copied.map((c) => c.name),
    ["Tester"],
  );
  assert.equal(copied.liveApplied, false);
  assert.deepEqual(copied.waitsForLogout, ["Panels"]);
  assert.match(
    await readFile(path.join(iniDirectory, "Tester-5.ini"), "utf8"),
    /\[Panels\]\r\nMain=2\r\n\[Quickbar\]\r\nHotkey_0=spec-one-spell/,
  );
  const undone = await handlers.undoIniCopy(copied.backupId, "Tester");
  assert.deepEqual(undone.restored, ["Tester"]);
  assert.equal(
    await readFile(path.join(iniDirectory, "Tester-5.ini"), "utf8"),
    spec1,
  );
});

test("bolster quickbars start as a copy and swap back to the normal bars", async (t) => {
  const f = await fixture(t);
  const entering = { ...f.options, previousSpecSwapId: 1, newSpecSwapId: 4 };
  await handleLiveSpecSwap(entering);
  await handleLiveSpecSwap({ ...entering, phase: "reload" });
  assert.equal(
    f.memory,
    spec1,
    "a first bolster slot copies the bars it replaces",
  );
  f.memory = "[Quickbar]\r\nHotkey_0=bolster-style\r\n";
  const leaving = {
    ...f.options,
    previousSpecSwapId: 4,
    newSpecSwapId: 1,
    swapId: "c".repeat(32),
  };
  await handleLiveSpecSwap(leaving);
  await handleLiveSpecSwap({ ...leaving, phase: "reload" });
  assert.equal(f.memory, spec1);
  assert.equal(
    await readFile(f.slot(4), "utf8"),
    "[Quickbar]\r\nHotkey_0=bolster-style\r\n",
  );
  await assert.rejects(
    handleLiveSpecSwap({ ...f.options, newSpecSwapId: 10 }),
    /Invalid live spec slots/,
  );
});

test("bolster copies rename hybrid spell hotkeys only", () => {
  const source = Buffer.from(
    [
      "[Panels]",
      "Hotkey_0=10,103,Guardian's Encouragement,320",
      "[Quickbar]",
      "GroupSize=10",
      "Hotkey_0=10,103,Guardian's Encouragement,320",
      "Hotkey_1=35,3,Guardian's Encouragement,723",
      "Hotkey_2=10,111,Nature's Fend,1411",
      "[Quickbar2]",
      "Hotkey_5=10,112,Oak's Stamina,25",
      "",
    ].join("\r\n"),
    "latin1",
  );
  const renamed = renameQuickbarSpells(source, {
    "Guardian's Encouragement": "Protector's Encouragement",
    "Oak's Stamina": "Redwood's Stamina",
  }).toString("latin1");
  assert.match(
    renamed,
    /\[Panels\]\r\nHotkey_0=10,103,Guardian's Encouragement,320/,
  );
  assert.match(renamed, /Hotkey_0=10,103,Protector's Encouragement,0/);
  assert.match(renamed, /Hotkey_1=35,3,Guardian's Encouragement,723/);
  assert.match(renamed, /Hotkey_2=10,111,Nature's Fend,1411/);
  assert.match(renamed, /Hotkey_5=10,112,Redwood's Stamina,0/);
  assert.equal(renameQuickbarSpells(source, {}), source);
  assert.equal(renameQuickbarSpells(source, undefined), source);
});
