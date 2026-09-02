import { renderHook, act } from "@testing-library/react";
import { beforeEach, describe, expect, it } from "vitest";

import { replaceBTStoreState } from "../hooks/useBTStore";
import {
  effectCell,
  emitEffectsLayout,
  MAX_EFFECTS_EXTENT,
  MAX_EFFECTS_SCALE,
  MIN_EFFECTS_EXTENT,
  normalizeEffectsLayout,
  useEffectsLayout,
  type StatusEffectsLayout,
} from "./effectsLayout";

describe("effects window layout", () => {
  beforeEach(() => {
    replaceBTStoreState({});
  });

  it("starts from the defaults when nothing has been published", () => {
    const { result } = renderHook(() => useEffectsLayout("positive"));

    expect(result.current).toMatchObject({
      orientation: "horizontal",
      maxColumns: 16,
      maxRows: 3,
      scale: 1,
      fillX: "leftToRight",
      fillY: "topToBottom",
      showBounds: false,
    });
  });

  // The settings window and the effect windows are separate surfaces, so a
  // change has to reach a hook that is already mounted elsewhere.
  it("re-lays out an open window when the settings window publishes", () => {
    const { result } = renderHook(() => useEffectsLayout("positive"));

    act(() => {
      emitEffectsLayout("positive", {
        orientation: "vertical",
        maxColumns: 4,
        maxRows: 8,
        scale: 1.5,
        fillX: "leftToRight",
        fillY: "topToBottom",
        showBounds: true,
      });
    });

    expect(result.current).toMatchObject({
      orientation: "vertical",
      maxColumns: 4,
      maxRows: 8,
      scale: 1.5,
      showBounds: true,
    });
  });

  it("keeps the two windows independent of each other", () => {
    const positive = renderHook(() => useEffectsLayout("positive"));
    const negative = renderHook(() => useEffectsLayout("negative"));

    act(() => {
      emitEffectsLayout("negative", {
        orientation: "vertical",
        maxColumns: 2,
        maxRows: 6,
        scale: 0.75,
        fillX: "leftToRight",
        fillY: "topToBottom",
        showBounds: false,
      });
    });

    expect(negative.result.current.maxColumns).toBe(2);
    expect(positive.result.current.maxColumns).toBe(16);
  });

  it("clamps a published layout to the supported range", () => {
    const { result } = renderHook(() => useEffectsLayout("positive"));

    act(() => {
      emitEffectsLayout("positive", {
        orientation: "horizontal",
        maxColumns: 999,
        maxRows: 0,
        scale: 99,
        fillX: "leftToRight",
        fillY: "topToBottom",
        showBounds: false,
      });
    });

    expect(result.current.maxColumns).toBe(MAX_EFFECTS_EXTENT);
    expect(result.current.maxRows).toBe(MIN_EFFECTS_EXTENT);
    expect(result.current.scale).toBe(MAX_EFFECTS_SCALE);
  });
});

// Where each icon lands. The grid is drawn at its full extent in game, so a
// window that fills from the right is one whose icons sit against the right of
// that extent rather than one that is drawn any differently.
describe("effect icon placement", () => {
  const layoutOf = (overrides: Partial<StatusEffectsLayout>) =>
    normalizeEffectsLayout({ maxColumns: 4, maxRows: 2, ...overrides });
  const extent = { columns: 4, rows: 2 };
  const cells = (layout: StatusEffectsLayout, count: number) =>
    Array.from({ length: count }, (_unused, index) =>
      effectCell(layout, extent, index),
    );

  it("fills a row from the left and wraps downwards by default", () => {
    expect(cells(layoutOf({}), 5)).toEqual([
      { column: 1, row: 1 },
      { column: 2, row: 1 },
      { column: 3, row: 1 },
      { column: 4, row: 1 },
      { column: 1, row: 2 },
    ]);
  });

  it("fills a column first when the window is vertical", () => {
    expect(cells(layoutOf({ orientation: "vertical" }), 3)).toEqual([
      { column: 1, row: 1 },
      { column: 1, row: 2 },
      { column: 2, row: 1 },
    ]);
  });

  it("puts the icons against the right of the extent when reversed", () => {
    expect(cells(layoutOf({ fillX: "rightToLeft" }), 5)).toEqual([
      { column: 4, row: 1 },
      { column: 3, row: 1 },
      { column: 2, row: 1 },
      { column: 1, row: 1 },
      { column: 4, row: 2 },
    ]);
  });

  it("grows upwards from the bottom row when reversed", () => {
    expect(cells(layoutOf({ fillY: "bottomToTop" }), 5)).toEqual([
      { column: 1, row: 2 },
      { column: 2, row: 2 },
      { column: 3, row: 2 },
      { column: 4, row: 2 },
      { column: 1, row: 1 },
    ]);
  });

  it("fills from the far corner when both axes are reversed", () => {
    const layout = layoutOf({ fillX: "rightToLeft", fillY: "bottomToTop" });

    expect(cells(layout, 1)).toEqual([{ column: 4, row: 2 }]);
    expect(effectCell(layout, extent, 7)).toEqual({ column: 1, row: 1 });
  });
});
