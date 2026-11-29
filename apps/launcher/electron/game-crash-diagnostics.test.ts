import assert from "node:assert/strict";
import test from "node:test";
import {
  classifyGameExit,
  formatWindowsExitCode,
  selectWindowsApplicationEvents,
  summarizeGameExit,
  windowsExitStatusName,
} from "./game-crash-diagnostics.ts";

test("formats and names Windows crash exit codes", () => {
  assert.equal(formatWindowsExitCode(0xc0000005), "0xC0000005");
  assert.equal(windowsExitStatusName(0xc0000005), "STATUS_ACCESS_VIOLATION");
  assert.equal(formatWindowsExitCode(null), null);
});

test("classifies clean, crash, and terminated game exits", () => {
  assert.equal(classifyGameExit(0), "clean-exit");
  assert.equal(classifyGameExit(0xc0000005), "crash");
  assert.equal(classifyGameExit(0xc000013a), "terminated");
  assert.equal(classifyGameExit(null, "SIGTERM"), "terminated");
  assert.equal(classifyGameExit(7), "abnormal-exit");
});

test("summarizes the game lifetime and crash status", () => {
  const startedAt = new Date("2026-08-17T01:52:00.000Z");
  const summary = summarizeGameExit(
    {
      processId: 1234,
      executable: "C:\\Blackthorn\\camelot.exe",
      startedAt,
      exitCode: 0xc0000005,
      platform: "win32",
    },
    new Date("2026-08-17T01:52:47.000Z"),
  );

  assert.deepEqual(summary, {
    processId: 1234,
    executable: "C:\\Blackthorn\\camelot.exe",
    startedAt: "2026-08-17T01:52:00.000Z",
    endedAt: "2026-08-17T01:52:47.000Z",
    durationMs: 47_000,
    exitCode: 0xc0000005,
    exitCodeHex: "0xC0000005",
    exitStatus: "STATUS_ACCESS_VIOLATION",
    signal: null,
    classification: "crash",
  });
});

test("selects Windows crash events by lifetime and process id", () => {
  const events = [
    {
      eventId: 1000,
      provider: "Application Error",
      timeCreated: "2026-08-17T01:52:47.100Z",
      data: {
        ProcessId: "1234",
        FaultingModuleName: "game1127.dll",
      },
    },
    {
      eventId: 1001,
      provider: "Windows Error Reporting",
      timeCreated: "2026-08-17T01:52:47.200Z",
      data: { P1: "camelot.exe", P2: "1.127.0.0" },
    },
    {
      eventId: 1000,
      provider: "Application Error",
      timeCreated: "2026-08-17T01:52:47.300Z",
      data: { ProcessId: "9999", AppName: "other.exe" },
    },
    {
      eventId: 1000,
      provider: "Application Error",
      timeCreated: "2026-08-17T01:42:47.100Z",
      data: { ProcessId: "1234", AppName: "camelot.exe" },
    },
    {
      eventId: 1000,
      provider: "Application Error",
      timeCreated: "2026-08-17T01:52:47.400Z",
      data: { ProcessId: "9999", AppName: "camelot.exe" },
    },
  ] as const;

  assert.equal(
    selectWindowsApplicationEvents(
      events,
      1234,
      "C:\\Blackthorn\\camelot.exe",
      new Date("2026-08-17T01:52:00.000Z"),
      new Date("2026-08-17T01:52:47.000Z"),
    ).length,
    2,
  );
});

test("finds the btmod crash report of the crashed process", async () => {
  const { mkdtemp, mkdir, writeFile } = await import("node:fs/promises");
  const os = await import("node:os");
  const path = await import("node:path");
  const { findBtmodCrashReport } = await import("./game-crash-diagnostics.ts");
  const game = await mkdtemp(path.join(os.tmpdir(), "bt-crash-"));
  await mkdir(path.join(game, "crashes"));
  const report = [
    "Blackthorn game crash report",
    "thread: 33116 (game main thread)",
    "in a zone: yes",
    "",
    "exception: 0xC0000005 ACCESS_VIOLATION",
    "at: 0062825D  game1127.dll+0x2825D (VA 0x42825D) [patched by stability-packets]",
    "access: read of address 0x00000010 (null pointer + offset)",
    "",
    "registers:",
    "  EAX=00000000 EBX=00000000",
    "",
    "likely call stack (return addresses found on the stack, newest first):",
    "   0  0062825D  game1127.dll+0x2825D (VA 0x42825D)",
    "   1  0062FCD0  game1127.dll+0x22FCD0 (VA 0x42FCD0)",
    "",
    "memory:",
    "  address space: 3900 MB used of 4095 MB",
    "  largest free block: 12 MB  <-- LOW: the 32-bit client is close to out of memory",
  ].join("\r\n");
  await writeFile(
    path.join(game, "crashes", "crash-20261128-182642-1234.txt"),
    report,
  );
  await writeFile(
    path.join(game, "crashes", "crash-20261128-182642-1234.dmp"),
    "MDMP",
  );
  await writeFile(
    path.join(game, "crashes", "crash-20261128-100000-999.txt"),
    "other process",
  );

  const found = await findBtmodCrashReport(
    game,
    1234,
    new Date(Date.now() + 60_000),
  );
  assert.ok(found);
  assert.equal(path.basename(found.path), "crash-20261128-182642-1234.txt");
  assert.equal(
    path.basename(found.dumpPath ?? ""),
    "crash-20261128-182642-1234.dmp",
  );
  assert.deepEqual(found.summary, [
    "thread: 33116 (game main thread)",
    "in a zone: yes",
    "exception: 0xC0000005 ACCESS_VIOLATION",
    "at: 0062825D  game1127.dll+0x2825D (VA 0x42825D) [patched by stability-packets]",
    "access: read of address 0x00000010 (null pointer + offset)",
    "0  0062825D  game1127.dll+0x2825D (VA 0x42825D)",
    "1  0062FCD0  game1127.dll+0x22FCD0 (VA 0x42FCD0)",
    "address space: 3900 MB used of 4095 MB",
    "largest free block: 12 MB  <-- LOW: the 32-bit client is close to out of memory",
  ]);

  // Under Wine the pid differs: the newest report since the game started.
  const wine = await findBtmodCrashReport(game, 4242, new Date(0));
  assert.equal(
    path.basename(wine?.path ?? ""),
    "crash-20261128-182642-1234.txt",
  );
  assert.equal(
    await findBtmodCrashReport(path.join(game, "missing"), 1, new Date(0)),
    undefined,
  );
});
