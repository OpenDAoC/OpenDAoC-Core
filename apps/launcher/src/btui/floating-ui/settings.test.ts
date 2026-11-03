import { beforeEach, describe, expect, it } from "vitest";

import { replaceBTStoreState } from "../hooks/useBTStore";
import {
  DEFAULT_FLOATING_UI_STAGGER_MS,
  FLOATING_UI_SIZE,
  getDefaultFloatingUiPosition,
  normalizeFloatingUiPosition,
  readFloatingUiMultiLane,
  readFloatingUiPosition,
  readFloatingUiStaggerMs,
  writeFloatingUiMultiLane,
  writeFloatingUiPosition,
} from "./settings";

// jsdom reports a screen 0 pixels across, which is the one case the default
// cannot be centred on, so anything about centring has to say how big it is.
function withScreenSize(width: number, height: number, run: () => void) {
  const originals = (["width", "height"] as const).map(
    (key) =>
      [key, Object.getOwnPropertyDescriptor(window.screen, key)] as const,
  );
  Object.defineProperty(window.screen, "width", {
    configurable: true,
    value: width,
  });
  Object.defineProperty(window.screen, "height", {
    configurable: true,
    value: height,
  });
  try {
    run();
  } finally {
    for (const [key, descriptor] of originals) {
      if (descriptor) Object.defineProperty(window.screen, key, descriptor);
    }
  }
}

describe("where the floating combat text is drawn", () => {
  beforeEach(() => {
    replaceBTStoreState({});
  });

  it("spaces same-lane combat text by default", () => {
    expect(DEFAULT_FLOATING_UI_STAGGER_MS).toBe(350);
    expect(readFloatingUiStaggerMs()).toBe(350);
  });

  it("spreads combat text over three lanes by default", () => {
    expect(readFloatingUiMultiLane()).toBe(true);
    writeFloatingUiMultiLane(false);
    expect(readFloatingUiMultiLane()).toBe(false);
  });

  // Nothing has been chosen until the player drags the box, and combat text
  // belongs over the character — so a player who never opens the position
  // editor gets it centred rather than off to one side.
  it("starts centred on the screen", () => {
    withScreenSize(1920, 1080, () => {
      expect(getDefaultFloatingUiPosition()).toEqual({
        x: (1920 - FLOATING_UI_SIZE.width) / 2,
        y: (1080 - FLOATING_UI_SIZE.height) / 2,
      });
      expect(readFloatingUiPosition()).toEqual(getDefaultFloatingUiPosition());
    });
  });

  // A screen too small to hold the box would centre it off the top left, where
  // none of the text can be read.
  it("keeps the box on screen when it is bigger than the screen", () => {
    withScreenSize(
      FLOATING_UI_SIZE.width - 200,
      FLOATING_UI_SIZE.height - 100,
      () => {
        expect(getDefaultFloatingUiPosition()).toEqual({ x: 0, y: 0 });
      },
    );
  });

  it("carries a chosen position to the window that draws the text", () => {
    writeFloatingUiPosition({ x: 640, y: 320 });

    expect(readFloatingUiPosition()).toEqual({ x: 640, y: 320 });
  });

  // The position crosses to the bridge as two 16-bit halves of one field, so a
  // number outside that range has to be brought back rather than wrapped.
  it("keeps a position inside what the shared protocol can carry", () => {
    expect(normalizeFloatingUiPosition({ x: -40, y: 99999 })).toEqual({
      x: 0,
      y: 0xffff,
    });
  });

  it("rounds a position read back from a scaled surface", () => {
    expect(normalizeFloatingUiPosition({ x: 310.4, y: 95.6 })).toEqual({
      x: 310,
      y: 96,
    });
  });

  // config.json is written by hand often enough, and a half-written pair must
  // leave the text somewhere it can be seen.
  it("falls back a coordinate at a time", () => {
    expect(
      normalizeFloatingUiPosition({
        x: 200,
        y: undefined as unknown as number,
      }),
    ).toEqual({ x: 200, y: getDefaultFloatingUiPosition().y });
    expect(normalizeFloatingUiPosition(null)).toEqual(
      getDefaultFloatingUiPosition(),
    );
  });
});
