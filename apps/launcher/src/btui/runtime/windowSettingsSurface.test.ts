import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

import cefWindowManifest from "./cefWindowManifest.json";
import { SURFACE_GEOMETRY_EVENT } from "./cefSurfaceGeometry";
import {
  openWindowSettingsSurface,
  WINDOW_SETTINGS_KEY,
} from "./windowSettingsSurface";
import { WindowType } from "../../util";

const hostFlags = vi.hoisted(() => ({ isCefInGame: true }));
vi.mock("../../http/http", () => ({
  get isCefInGame() {
    return hostFlags.isCefInGame;
  },
}));

// The manifest is the real one, so the surface's declared size travels with the
// request and this stays honest about what the host is actually asked for.
const manifestEntry = cefWindowManifest.windows.find(
  (entry) => entry.key === WINDOW_SETTINGS_KEY,
)!;

const LINK = {
  label: "Effects Settings",
  windowName: "InGameSettings",
  extraData: { category: "effects" },
};

// Argument positions of btuiHost.requestWindow.
const KEY = 3;
const WIDTH = 4;
const HEIGHT = 5;
const X = 6;
const Y = 7;
const EXTRA_DATA = 8;

describe("opening the window settings surface", () => {
  const requestWindow = vi.fn(() => true);

  beforeEach(() => {
    requestWindow.mockClear();
    hostFlags.isCefInGame = true;
    (window as { btuiHost?: unknown }).btuiHost = { requestWindow };
  });

  afterEach(() => {
    delete (window as { btuiHost?: unknown }).btuiHost;
  });

  it("asks for the manifest's surface, carrying the target", () => {
    expect(openWindowSettingsSurface(WindowType.PositiveEffects)).toBe(true);

    const call = requestWindow.mock.calls[0] as unknown as unknown[];
    expect(call[KEY]).toBe(WINDOW_SETTINGS_KEY);
    expect(call[WIDTH]).toBe(manifestEntry.width);
    expect(call[HEIGHT]).toBe(manifestEntry.height);
    // The key is what opacity and anchors are stored under, so it is the enum
    // name exactly; the title is only ever read by a person.
    expect(JSON.parse(call[EXTRA_DATA] as string)).toEqual({
      windowKey: "PositiveEffects",
      title: "Positive Effects",
    });
  });

  // The effect windows configure their layout elsewhere, and the panel is what
  // answers the right-click that used to lead there.
  it("carries a window's way on to its own richer settings", () => {
    openWindowSettingsSurface(WindowType.PositiveEffects, LINK);

    const call = requestWindow.mock.calls[0] as unknown as unknown[];
    expect(JSON.parse(call[EXTRA_DATA] as string).link).toEqual(LINK);
  });

  // The host folds together repeats of one signature within half a second, so
  // right-clicking two windows in quick succession has to read as two asks.
  it("signs each target differently", () => {
    openWindowSettingsSurface(WindowType.PositiveEffects);
    openWindowSettingsSurface(WindowType.Inventory);

    const [first, second] = requestWindow.mock.calls as unknown as unknown[][];
    expect(first[2]).not.toBe(second[2]);
  });

  // Without geometry the page cannot know where on the screen it is, so there is
  // no click position to hand over — the surface falls back to its manifest spot
  // rather than being placed somewhere arbitrary.
  it("places the surface at the click once the host has said where it is", () => {
    window.dispatchEvent(
      new CustomEvent(SURFACE_GEOMETRY_EVENT, {
        detail: {
          x: 300,
          y: 200,
          width: window.innerWidth,
          height: window.innerHeight,
          viewportWidth: 1920,
          viewportHeight: 1080,
        },
      }),
    );

    openWindowSettingsSurface(WindowType.Inventory, undefined, 20, 10);

    const call = requestWindow.mock.calls[0] as unknown as unknown[];
    expect(call[X]).toBe(320);
    expect(call[Y]).toBe(210);
  });

  it("does nothing outside the game", () => {
    hostFlags.isCefInGame = false;

    expect(openWindowSettingsSurface(WindowType.Inventory)).toBe(false);
    expect(requestWindow).not.toHaveBeenCalled();
  });

  // An older CEF runtime has no way to open a surface on demand, and the caller
  // reads that as "keep using the in-window menu".
  it("reports failure when the runtime cannot open surfaces", () => {
    (window as { btuiHost?: unknown }).btuiHost = {};

    expect(openWindowSettingsSurface(WindowType.Inventory)).toBe(false);
  });
});
