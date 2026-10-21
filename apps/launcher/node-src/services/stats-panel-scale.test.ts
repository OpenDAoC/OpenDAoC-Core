import assert from "node:assert/strict";
import path from "node:path";
import test from "node:test";
import {
  resolveStatsPanelDll,
  statsPanelScaleAllowed,
} from "./stats-panel-scale.ts";

const runtime = path.resolve("runtime");
const always = () => true;

test("the stats panel DLL comes from the in-game UI runtime when enabled", () => {
  assert.equal(
    resolveStatsPanelDll(true, runtime, {}, always),
    path.join(runtime, "btui_stats_panel.dll"),
  );
  assert.equal(resolveStatsPanelDll(false, runtime, {}, always), undefined);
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
  assert.equal(
    resolveStatsPanelDll(true, runtime, environment, always),
    undefined,
  );
});
