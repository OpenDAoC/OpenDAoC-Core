import assert from "node:assert/strict";
import test from "node:test";
import { createLauncherVisibilityController } from "./launcher-visibility.ts";

function createFakeLauncher() {
  const calls: string[] = [];
  let minimized = false;
  let destroyed = false;
  return {
    calls,
    setMinimized(value: boolean) {
      minimized = value;
    },
    setDestroyed(value: boolean) {
      destroyed = value;
    },
    isDestroyed: () => destroyed,
    isMinimized: () => minimized,
    setSkipTaskbar: (skip: boolean) => calls.push(`taskbar:${skip}`),
    restore: () => {
      minimized = false;
      calls.push("restore");
    },
    show: () => calls.push("show"),
    hide: () => calls.push("hide"),
    focus: () => calls.push("focus"),
  };
}

test("game exit restores and focuses a launcher hidden for the game", () => {
  const launcher = createFakeLauncher();
  const controller = createLauncherVisibilityController({
    getLauncher: () => launcher,
  });

  controller.updateForGameActivity("running");
  assert.deepEqual(launcher.calls, ["taskbar:true", "hide"]);

  launcher.calls.length = 0;
  controller.updateForGameActivity("stopped");
  assert.deepEqual(launcher.calls, ["taskbar:false", "show", "focus"]);
});

test("tray opening works during gameplay and closing again remains a tray hide", () => {
  const launcher = createFakeLauncher();
  const controller = createLauncherVisibilityController({
    getLauncher: () => launcher,
  });

  controller.updateForGameActivity("running");
  launcher.calls.length = 0;
  controller.showFromTray();
  assert.deepEqual(launcher.calls, ["taskbar:false", "show", "focus"]);

  launcher.calls.length = 0;
  controller.hideForGame();
  assert.deepEqual(launcher.calls, ["taskbar:true", "hide"]);

  launcher.calls.length = 0;
  controller.updateForGameActivity("stopped");
  assert.deepEqual(launcher.calls, ["taskbar:false", "show", "focus"]);
});

test("a minimized launcher is restored before it is focused", () => {
  const launcher = createFakeLauncher();
  launcher.setMinimized(true);
  const controller = createLauncherVisibilityController({
    getLauncher: () => launcher,
  });

  controller.showFromTray();
  assert.deepEqual(launcher.calls, [
    "taskbar:false",
    "restore",
    "show",
    "focus",
  ]);
});

test("noHideForGame leaves the launcher on screen while the game runs", () => {
  const launcher = createFakeLauncher();
  const controller = createLauncherVisibilityController({
    getLauncher: () => launcher,
    noHideForGame: true,
  });

  controller.updateForGameActivity("running");
  assert.deepEqual(launcher.calls, []);

  controller.updateForGameActivity("stopped");
  assert.deepEqual(launcher.calls, []);
});
