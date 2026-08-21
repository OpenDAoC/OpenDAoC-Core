import { beforeEach, describe, expect, it, vi } from "vitest";

/**
 * The compass is toggled by an in-game command, which is the only window
 * request that has to be able to put a window away again. The server stamps
 * `Scale` on every OpenWindow it sends, so these cover the case that actually
 * bites: a request that looks like it carries a payload but does not.
 */

const invoke = vi.fn().mockResolvedValue(undefined);

vi.mock("../../runtime", () => ({
  invoke: (...args: unknown[]) => invoke(...args),
}));
vi.mock("../../http/http", () => ({
  isCefInGame: false,
  isLauncherCefMode: false,
  isTauri: true,
}));
vi.mock("../../services/errorReportingService", () => ({
  errorReportingService: { reportError: vi.fn() },
}));
// The compass is shelved, and a shelved window is not opened at all - which
// would make every case below assert nothing. These cover the toggle handling
// itself, which is what the feature comes back to, so they run with it on.
vi.mock("../../btui/ezcompass/compassEnabled", () => ({
  COMPASS_ENABLED: true,
  COMPASS_WINDOW_ALIASES: ["EzCompass", "Compass"],
}));

const { openWindow, showWindowIfInGame } = await import("./OpenWindowHandler");

const extraDataOf = () =>
  invoke.mock.calls[invoke.mock.calls.length - 1]?.[1]?.extraData;

describe("openWindow toggle handling", () => {
  beforeEach(() => {
    invoke.mockClear();
  });

  it("treats an in-game compass command as a toggle despite the server's scale", async () => {
    // What /btcompass actually produces once the router has folded Scale in.
    await openWindow(
      { WindowName: "EzCompass" },
      { scale: 100 },
      {
        forceShow: true,
      },
    );

    expect(extraDataOf()).toBeUndefined();
  });

  it("toggles on the Compass alias too", async () => {
    await openWindow(
      { WindowName: "Compass" },
      { scale: 100 },
      {
        forceShow: true,
      },
    );

    expect(extraDataOf()).toBeUndefined();
  });

  it("still forces the compass open when login auto-open asks for it", async () => {
    await openWindow({ WindowName: "EzCompass" }, undefined, {
      forceShow: true,
    });

    expect(extraDataOf()).toEqual({ forceShow: true });
  });

  it("leaves a real payload alone", async () => {
    await openWindow({ WindowName: "EzCompass" }, { scale: 100, focus: "x" });

    expect(extraDataOf()).toMatchObject({ payload: { focus: "x" } });
  });

  it("does not change how other windows answer a scaled request", async () => {
    await openWindow(
      { WindowName: "Map" },
      { scale: 100 },
      {
        forceShow: true,
      },
    );

    expect(extraDataOf()).toMatchObject({ scale: 100, forceShow: true });
  });

  it("opens a companion window when enabled from the launcher while the game runs", async () => {
    invoke.mockResolvedValueOnce(true).mockResolvedValue(undefined);

    showWindowIfInGame("FloatingUI");

    await vi.waitFor(() =>
      expect(invoke).toHaveBeenNthCalledWith(2, "open_webview_window", {
        dto: { WindowName: "FloatingUI" },
        extraData: { forceShow: true },
      }),
    );
  });
});
