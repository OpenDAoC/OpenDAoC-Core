import { renderHook, act } from "@testing-library/react";
import { beforeEach, describe, expect, it } from "vitest";

import { replaceBTStoreState } from "../hooks/useBTStore";
import {
  emitEffectsLayout,
  MAX_EFFECTS_EXTENT,
  MAX_EFFECTS_SCALE,
  MIN_EFFECTS_EXTENT,
  useEffectsLayout,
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
        showBounds: false,
      });
    });

    expect(result.current.maxColumns).toBe(MAX_EFFECTS_EXTENT);
    expect(result.current.maxRows).toBe(MIN_EFFECTS_EXTENT);
    expect(result.current.scale).toBe(MAX_EFFECTS_SCALE);
  });
});
