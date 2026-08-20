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
