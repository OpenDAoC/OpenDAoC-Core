import { beforeEach, describe, expect, it, vi } from "vitest";

/**
 * Entering the world opens windows from two directions at once: the server
 * sends its own OpenWindow messages, and the launcher auto-opens the player's
 * configured set. For a window whose alias is a toggle — the BTUI menu, the map
 * — the second of those used to arrive as a toggle and put away what the first
 * had just raised, which read as a menu that flashed up during loading and
 * vanished on entering the world.
 */

const invoke = vi.fn().mockResolvedValue(undefined);

vi.mock("../../runtime", () => ({
  invoke: (...args: unknown[]) => invoke(...args),
}));
vi.mock("../../http/http", () => ({
  isCefInGame: false,
  isLauncherCefMode: true,
  isTauri: true,
  setLauncherBtuiPresentation: vi.fn(),
}));
vi.mock("../../services/errorReportingService", () => ({
  errorReportingService: { reportError: vi.fn() },
}));

const { openWindow } = await import("./OpenWindowHandler");

const lastRequest = () =>
  invoke.mock.calls[invoke.mock.calls.length - 1]?.[1] as {
    windowKey: string;
    action: string;
  };

describe("opening a CEF window that is also a toggle", () => {
  beforeEach(() => {
    invoke.mockReset().mockResolvedValue(undefined);
  });

  it("shows rather than toggles when the caller insists", async () => {
    await openWindow({ WindowName: "BTMenu" }, undefined, { forceShow: true });

    expect(lastRequest()).toEqual({ windowKey: "btmenu", action: "show" });
  });

  it("does the same for the map, which is also aliased as a toggle", async () => {
    await openWindow({ WindowName: "Map" }, undefined, { forceShow: true });

    expect(lastRequest()).toEqual({ windowKey: "map", action: "show" });
  });

  // The in-game command has to keep working: pressing the button again with no
  // payload is still how a player puts these windows away.
  it("still toggles a bare request", async () => {
    await openWindow({ WindowName: "BTMenu" });

    expect(lastRequest()).toEqual({ windowKey: "btmenu", action: "toggle" });
  });

  it("opens the player dummy controls as a show request with its bound identity", async () => {
    await openWindow(
      { WindowName: "TrainingDummy" },
      { dummyId: "dummy-a", forceShow: true },
    );
    expect(lastRequest()).toEqual({
      windowKey: "trainingdummy",
      action: "show",
    });
  });

  it("still shows a window that never opted into toggling", async () => {
    await openWindow({ WindowName: "PositiveEffects" }, undefined, {
      forceShow: true,
    });

    expect(lastRequest()).toEqual({
      windowKey: "positiveeffects",
      action: "show",
    });
  });

  it("routes server window requests to Electron when the host is in companion mode", async () => {
    invoke.mockImplementation(async (command: string) => {
      if (command === "get_btui_window_backend") return "companion";
      return undefined;
    });

    await openWindow({ WindowName: "Map" }, undefined, { forceShow: true });
    await openWindow({ WindowName: "PatchNotes" }, undefined, {
      forceShow: true,
    });

    expect(invoke).toHaveBeenNthCalledWith(2, "open_webview_window", {
      dto: { WindowName: "Map" },
      extraData: { forceShow: true },
    });
    expect(invoke).toHaveBeenNthCalledWith(4, "open_webview_window", {
      dto: { WindowName: "PatchNotes" },
      extraData: { forceShow: true },
    });
  });

  it("keeps the saved scout report size while passing through the report", async () => {
    invoke.mockImplementation(async (command: string) =>
      command === "get_btui_window_backend" ? "companion" : undefined,
    );
    const report = { Sightings: [{ PostName: "Outpost" }] };

    await openWindow({ WindowName: "ScoutReport" }, { ...report, scale: 100 });

    expect(invoke).toHaveBeenLastCalledWith("open_webview_window", {
      dto: { WindowName: "ScoutReport" },
      extraData: { payload: report, forceShow: undefined },
    });
  });
});
