import assert from "node:assert/strict";
import path from "node:path";
import test from "node:test";
import {
  CHARACTER_SELECT_START_EXPORT,
  STATS_PANEL_START_EXPORT,
} from "../native/stats-panel-patch.ts";
import {
  resolveStatsPanelDll,
  statsPanelScaleAllowed,
  statsPanelStartExports,
} from "./stats-panel-scale.ts";

const runtime = path.resolve("runtime");
const always = () => true;

test("the stats panel DLL comes from the in-game UI runtime when enabled", () => {
  assert.equal(
    resolveStatsPanelDll(true, runtime, {}, always),
    path.join(runtime, "btui_stats_panel.dll"),
  );
  // The character select patch still needs it with the panel off.
  assert.equal(
    resolveStatsPanelDll(false, runtime, {}, always),
    path.join(runtime, "btui_stats_panel.dll"),
  );
  assert.equal(
    resolveStatsPanelDll(
      false,
      runtime,
      { BT_LAUNCHER_DISABLE_CHARACTER_SELECT: "1" },
      always,
    ),
    undefined,
  );
  assert.equal(resolveStatsPanelDll(true, undefined, {}, always), undefined);
  assert.equal(
    resolveStatsPanelDll(true, runtime, {}, () => false),
    undefined,
  );
});

test("a development DLL overrides the runtime's", () => {
  const dll = path.resolve("build", "btui_stats_panel.dll");
  assert.equal(
    resolveStatsPanelDll(
      true,
      runtime,
      { BTUI_STATS_PANEL_DEV_DLL: dll },
      always,
    ),
    dll,
  );
});

test("the recovery switch turns the stats panel off", () => {
  const environment = { BT_LAUNCHER_DISABLE_STATS_PANEL_SCALE: "1" };
  assert.equal(statsPanelScaleAllowed(true, environment), false);
  assert.deepEqual(statsPanelStartExports(true, environment), [
    CHARACTER_SELECT_START_EXPORT,
  ]);
});

test("each runtime patch that is on gets its start export", () => {
  assert.deepEqual(statsPanelStartExports(true, {}), [
    STATS_PANEL_START_EXPORT,
    CHARACTER_SELECT_START_EXPORT,
  ]);
  assert.deepEqual(statsPanelStartExports(false, {}), [
    CHARACTER_SELECT_START_EXPORT,
  ]);
  assert.deepEqual(
    statsPanelStartExports(true, { BT_LAUNCHER_DISABLE_CHARACTER_SELECT: "1" }),
    [STATS_PANEL_START_EXPORT],
  );
  assert.deepEqual(
    statsPanelStartExports(false, {
      BT_LAUNCHER_DISABLE_CHARACTER_SELECT: "1",
    }),
    [],
  );
});
