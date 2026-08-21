import assert from "node:assert/strict";
import test from "node:test";
import {
  createX11GameForegroundProbe,
  hasFocusedCompanionWindow,
  isCompanionFocusSuppressed,
  startCompanionFocusMonitor,
  x11ForegroundParsers,
} from "./companion-focus.ts";

const nextTurn = () =>
  new Promise<void>((resolve) => {
    setImmediate(resolve);
  });

test("a focused companion panel is a valid foreground state", () => {
  assert.equal(
    hasFocusedCompanionWindow([
      { label: "launcher", focused: false },
      { label: "patchnotes", focused: true },
    ]),
    true,
  );
  assert.equal(
    hasFocusedCompanionWindow([
      { label: "launcher", focused: true },
      { label: "splashscreen", focused: false },
    ]),
    false,
  );
});

test("companion focus restores only the panels that were visible", async () => {
  let focused = true;
  let visible = ["map", "craft"];
  const hidden: string[][] = [];
  const restored: string[][] = [];
  const monitor = startCompanionFocusMonitor({
    enabled: () => true,
    isGameForeground: async () => focused,
    getVisibleWindowLabels: () => visible,
    hideWindows: async (labels) => {
      hidden.push([...labels]);
      visible = visible.filter((label) => !labels.includes(label));
    },
    restoreWindows: async (labels) => {
      restored.push([...labels]);
      visible = [...labels];
    },
    pollIntervalMs: 10_000,
    stableSamples: 1,
  });

  await nextTurn();
  // Craft was already hidden by the player before DAoC lost focus.
  visible = ["map"];
  focused = false;
  await monitor.poll();
  assert.deepEqual(hidden, [["map"]]);
  assert.equal(isCompanionFocusSuppressed(), true);

  focused = true;
  await monitor.poll();
  assert.deepEqual(restored, [["map"]]);
  assert.deepEqual(visible, ["map"]);
  assert.equal(isCompanionFocusSuppressed(), false);
  monitor.stop();
});

test("an unavailable foreground probe does not flicker companion windows", async () => {
  let hideCount = 0;
  const monitor = startCompanionFocusMonitor({
    enabled: () => true,
    isGameForeground: async () => undefined,
    getVisibleWindowLabels: () => ["map"],
    hideWindows: () => {
      hideCount++;
    },
    restoreWindows: () => undefined,
    pollIntervalMs: 10_000,
  });
  await nextTurn();
  await monitor.poll();
  assert.equal(hideCount, 0);
  assert.equal(isCompanionFocusSuppressed(), false);
  monitor.stop();
});

test("disabling the focus policy restores panels hidden by the policy", async () => {
  let enabled = true;
  let focused = false;
  let visible = ["map"];
  const hidden: string[][] = [];
  const restored: string[][] = [];
  const monitor = startCompanionFocusMonitor({
    enabled: () => enabled,
    isGameForeground: async () => focused,
    getVisibleWindowLabels: () => visible,
    hideWindows: async (labels) => {
      hidden.push([...labels]);
      visible = visible.filter((label) => !labels.includes(label));
    },
    restoreWindows: async (labels) => {
      restored.push([...labels]);
      visible = [...labels];
    },
    pollIntervalMs: 10_000,
    stableSamples: 1,
  });

  await nextTurn();
  await monitor.poll();
  assert.deepEqual(hidden, [["map"]]);

  enabled = false;
  await monitor.poll();
  assert.deepEqual(restored, [["map"]]);
  assert.deepEqual(visible, ["map"]);
  assert.equal(isCompanionFocusSuppressed(), false);
  monitor.stop();
});

test("a game-session reset discards hidden panels without restoring them", async () => {
  let focused = false;
  let visible = ["map", "craft"];
  const hidden: string[][] = [];
  const restored: string[][] = [];
  const monitor = startCompanionFocusMonitor({
    enabled: () => true,
    isGameForeground: async () => focused,
    getVisibleWindowLabels: () => visible,
    hideWindows: async (labels) => {
      hidden.push([...labels]);
      visible = visible.filter((label) => !labels.includes(label));
    },
    restoreWindows: async (labels) => {
      restored.push([...labels]);
      visible = [...labels];
    },
    pollIntervalMs: 10_000,
    stableSamples: 1,
  });

  await nextTurn();
  await monitor.poll();
  assert.deepEqual(hidden, [["map", "craft"]]);

  const discarded = monitor.discardHiddenWindows();
  assert.deepEqual(discarded, ["map", "craft"]);
  assert.deepEqual(restored, []);
  assert.equal(isCompanionFocusSuppressed(), false);

  focused = true;
  await monitor.poll();
  assert.deepEqual(restored, []);
  assert.deepEqual(visible, []);
  monitor.stop();
});

test("X11 foreground probe maps the active window to its process identity", async () => {
  const commands: string[][] = [];
  const probe = createX11GameForegroundProbe({
    environment: { DISPLAY: ":0" },
    getGamePids: async () => [42],
    processes: {
      commandExists: async () => true,
      run: async (_command, args) => {
        commands.push([...args]);
        return args.includes("_NET_ACTIVE_WINDOW")
          ? {
              stdout: "_NET_ACTIVE_WINDOW(WINDOW): window id # 0x12\n",
              stderr: "",
              exitCode: 0,
            }
          : {
              stdout: "_NET_WM_PID(CARDINAL) = 42\n",
              stderr: "",
              exitCode: 0,
            };
      },
    },
  });
  assert.equal(await probe(), true);
  assert.deepEqual(commands, [
    ["-root", "_NET_ACTIVE_WINDOW"],
    ["-id", "0x12", "_NET_WM_PID"],
  ]);
  assert.equal(
    x11ForegroundParsers.parseActiveWindowId(
      "_NET_ACTIVE_WINDOW(WINDOW): window id # 0x0",
    ),
    "0x0",
  );
  assert.equal(
    x11ForegroundParsers.parseWindowPid("_NET_WM_PID(CARDINAL) = 42"),
    42,
  );
});
