import { beforeEach, describe, expect, it } from "vitest";

import { replaceBTStoreState } from "../hooks/useBTStore";
import {
  DEFAULT_FLOATING_UI_POSITION,
  normalizeFloatingUiPosition,
  readFloatingUiPosition,
  writeFloatingUiPosition,
} from "./settings";

describe("where the floating combat text is drawn", () => {
  beforeEach(() => {
    replaceBTStoreState({});
  });

  // Nothing has been chosen until the player drags the box, and the default is
  // where the manifest creates the surface — so the text is where it has always
  // been rather than in a corner.
  it("starts where the surface is created", () => {
    expect(readFloatingUiPosition()).toEqual(DEFAULT_FLOATING_UI_POSITION);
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
    ).toEqual({ x: 200, y: DEFAULT_FLOATING_UI_POSITION.y });
    expect(normalizeFloatingUiPosition(null)).toEqual(
      DEFAULT_FLOATING_UI_POSITION,
    );
  });
});
