import assert from "node:assert/strict";
import path from "node:path";
import test from "node:test";
import {
  CHARACTER_SELECT_START_EXPORT,
  LEGACY_ICONS_START_EXPORT,
  MONSTER_CORPSES_START_EXPORT,
  STATS_PANEL_START_EXPORT,
  WEATHER_COMMANDS_EXPORT,
  WEATHER_START_EXPORT,
} from "../native/stats-panel-patch.ts";
import {
  monsterCorpsesAllowed,
  resolveStatsPanelDll,
  statsPanelScaleAllowed,
  statsPanelStartExports,
  weatherEffectsAllowed,
} from "./stats-panel-scale.ts";

const runtime = path.resolve("runtime");
const always = () => true;

test("the stats panel DLL comes from the in-game UI runtime when enabled", () => {
  assert.equal(
    resolveStatsPanelDll({ statsPanelScaleEnabled: true }, runtime, {}, always),
    path.join(runtime, "btui_stats_panel.dll"),
  );
  // The character select patch still needs it with the panel off.
  assert.equal(
    resolveStatsPanelDll(
      { statsPanelScaleEnabled: false },
      runtime,
      {},
      always,
    ),
    path.join(runtime, "btui_stats_panel.dll"),
  );
  assert.equal(
    resolveStatsPanelDll(
      { statsPanelScaleEnabled: false },
      runtime,
      {
        BT_LAUNCHER_DISABLE_CHARACTER_SELECT: "1",
        BT_LAUNCHER_DISABLE_MONSTER_CORPSES: "1",
        BT_LAUNCHER_DISABLE_WEATHER: "1",
      },
      always,
    ),
    undefined,
  );
  assert.equal(
    resolveStatsPanelDll(
      { statsPanelScaleEnabled: true },
      undefined,
      {},
      always,
    ),
    undefined,
  );
  assert.equal(
    resolveStatsPanelDll(
      { statsPanelScaleEnabled: true },
      runtime,
      {},
      () => false,
    ),
    undefined,
  );
});

test("a development DLL overrides the runtime's", () => {
  const dll = path.resolve("build", "btui_stats_panel.dll");
  assert.equal(
    resolveStatsPanelDll(
      { statsPanelScaleEnabled: true },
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
  assert.deepEqual(
    statsPanelStartExports({ statsPanelScaleEnabled: true }, environment),
    [
      CHARACTER_SELECT_START_EXPORT,
      WEATHER_START_EXPORT,
      MONSTER_CORPSES_START_EXPORT,
    ],
  );
});

test("each runtime patch that is on gets its start export", () => {
  assert.deepEqual(
    statsPanelStartExports({ statsPanelScaleEnabled: true }, {}),
    [
      STATS_PANEL_START_EXPORT,
      CHARACTER_SELECT_START_EXPORT,
      WEATHER_START_EXPORT,
      MONSTER_CORPSES_START_EXPORT,
    ],
  );
  assert.deepEqual(
    statsPanelStartExports({ statsPanelScaleEnabled: false }, {}),
    [
      CHARACTER_SELECT_START_EXPORT,
      WEATHER_START_EXPORT,
      MONSTER_CORPSES_START_EXPORT,
    ],
  );
  assert.deepEqual(
    statsPanelStartExports(
      { statsPanelScaleEnabled: true },
      { BT_LAUNCHER_DISABLE_CHARACTER_SELECT: "1" },
    ),
    [
      STATS_PANEL_START_EXPORT,
      WEATHER_START_EXPORT,
      MONSTER_CORPSES_START_EXPORT,
    ],
  );
  assert.deepEqual(
    statsPanelStartExports(
      { statsPanelScaleEnabled: false },
      {
        BT_LAUNCHER_DISABLE_CHARACTER_SELECT: "1",
        BT_LAUNCHER_DISABLE_MONSTER_CORPSES: "1",
        BT_LAUNCHER_DISABLE_WEATHER: "1",
      },
    ),
    [],
  );
});

test("legacy icons are on only when the player turns them on", () => {
  assert.deepEqual(
    statsPanelStartExports(
      { statsPanelScaleEnabled: true },
      { BT_LAUNCHER_DISABLE_WEATHER: "1" },
    ),
    [
      STATS_PANEL_START_EXPORT,
      CHARACTER_SELECT_START_EXPORT,
      MONSTER_CORPSES_START_EXPORT,
    ],
  );
  assert.deepEqual(
    statsPanelStartExports(
      {
        statsPanelScaleEnabled: false,
        legacyIconsEnabled: true,
      },
      {
        BT_LAUNCHER_DISABLE_CHARACTER_SELECT: "1",
        BT_LAUNCHER_DISABLE_WEATHER: "1",
      },
    ),
    [LEGACY_ICONS_START_EXPORT, MONSTER_CORPSES_START_EXPORT],
  );
  // Legacy icons alone still need the DLL.
  assert.equal(
    resolveStatsPanelDll(
      { statsPanelScaleEnabled: false, legacyIconsEnabled: true },
      runtime,
      { BT_LAUNCHER_DISABLE_CHARACTER_SELECT: "1" },
      always,
    ),
    path.join(runtime, "btui_stats_panel.dll"),
  );
});

test("weather effects are always on, with or without the stats panel", () => {
  assert.equal(weatherEffectsAllowed({}), true);
  assert.equal(weatherEffectsAllowed({ BT_LAUNCHER_DISABLE_WEATHER: "1" }), false);
  // The DLL starts their D3D worker itself: the panel is not needed (players
  // who turned it off lost weather, trees and water).
  assert.equal(
    resolveStatsPanelDll(
      { statsPanelScaleEnabled: false },
      runtime,
      { BT_LAUNCHER_DISABLE_CHARACTER_SELECT: "1" },
      always,
    ),
    path.join(runtime, "btui_stats_panel.dll"),
  );
  assert.deepEqual(
    statsPanelStartExports(
      { statsPanelScaleEnabled: true },
      { BT_LAUNCHER_DISABLE_CHARACTER_SELECT: "1" },
    ),
    [
      STATS_PANEL_START_EXPORT,
      WEATHER_START_EXPORT,
      MONSTER_CORPSES_START_EXPORT,
    ],
  );
});

test("monster corpses are always on, with a recovery switch", () => {
  assert.equal(monsterCorpsesAllowed({}), true);
  assert.equal(
    monsterCorpsesAllowed({ BT_LAUNCHER_DISABLE_MONSTER_CORPSES: "1" }),
    false,
  );
  assert.deepEqual(
    statsPanelStartExports(
      { statsPanelScaleEnabled: false },
      {
        BT_LAUNCHER_DISABLE_CHARACTER_SELECT: "1",
        BT_LAUNCHER_DISABLE_WEATHER: "1",
      },
    ),
    [MONSTER_CORPSES_START_EXPORT],
  );
});

test("/weatherfx is only turned on for GM accounts with weather on", () => {
  const exports = (
    settings: Parameters<typeof statsPanelStartExports>[0],
    environment: NodeJS.ProcessEnv = {},
  ) =>
    statsPanelStartExports(settings, environment).includes(
      WEATHER_COMMANDS_EXPORT,
    );
  assert.equal(exports({}), false);
  assert.equal(exports({ weatherCommandsAllowed: false }), false);
  assert.equal(exports({ weatherCommandsAllowed: true }), true);
  assert.equal(
    exports({ weatherCommandsAllowed: true }, { BT_LAUNCHER_DISABLE_WEATHER: "1" }),
    false,
  );
});

test("the Mac (Parallels) switches turn each runtime patch off", () => {
  const all = [
    STATS_PANEL_START_EXPORT,
    CHARACTER_SELECT_START_EXPORT,
    WEATHER_START_EXPORT,
    MONSTER_CORPSES_START_EXPORT,
  ];
  assert.deepEqual(statsPanelStartExports({}, {}), all);
  assert.deepEqual(
    statsPanelStartExports(
      {
        weatherEnabled: true,
        characterSelectEnabled: true,
        monsterCorpsesEnabled: true,
      },
      {},
    ),
    all,
  );
  assert.deepEqual(
    statsPanelStartExports({ weatherEnabled: false }, {}),
    all.filter((name) => name !== WEATHER_START_EXPORT),
  );
  assert.deepEqual(
    statsPanelStartExports({ characterSelectEnabled: false }, {}),
    all.filter((name) => name !== CHARACTER_SELECT_START_EXPORT),
  );
  assert.deepEqual(
    statsPanelStartExports({ monsterCorpsesEnabled: false }, {}),
    all.filter((name) => name !== MONSTER_CORPSES_START_EXPORT),
  );
  // Weather off also takes /weatherfx away, even for a GM.
  assert.deepEqual(
    statsPanelStartExports(
      { weatherEnabled: false, weatherCommandsAllowed: true },
      {},
    ).includes(WEATHER_COMMANDS_EXPORT),
    false,
  );
  // Everything off: no DLL is loaded at all.
  assert.equal(
    resolveStatsPanelDll(
      {
        statsPanelScaleEnabled: false,
        weatherEnabled: false,
        characterSelectEnabled: false,
        monsterCorpsesEnabled: false,
      },
      runtime,
      {},
      always,
    ),
    undefined,
  );
});
