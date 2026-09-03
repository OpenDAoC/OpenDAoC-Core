import { act, renderHook } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

import { PLAYER_STOPPED_DELAY_MS, usePlayerMoving } from "./usePlayerMoving";

const sample = (x: number, y: number, z = 0) =>
  act(() => {
    window.dispatchEvent(
      new CustomEvent("player-position", {
        detail: { x, y, z, heading: 0 },
      }),
    );
  });

describe("usePlayerMoving", () => {
  beforeEach(() => {
    vi.useFakeTimers();
  });

  afterEach(() => {
    vi.useRealTimers();
  });

  it("reports movement once the coordinates change", () => {
    const { result } = renderHook(() => usePlayerMoving(true));

    sample(100, 100);
    expect(result.current).toBe(false);

    sample(140, 100);
    expect(result.current).toBe(true);
  });

  it("ignores coordinates that hold still", () => {
    const { result } = renderHook(() => usePlayerMoving(true));

    sample(100, 100);
    sample(100, 100);
    expect(result.current).toBe(false);
  });

  it("stops once the coordinates settle", () => {
    const { result } = renderHook(() => usePlayerMoving(true));

    sample(100, 100);
    sample(140, 100);
    expect(result.current).toBe(true);

    sample(140, 100);
    act(() => {
      vi.advanceTimersByTime(PLAYER_STOPPED_DELAY_MS);
    });
    expect(result.current).toBe(false);
  });

  it("stays still while it is disabled", () => {
    const { result } = renderHook(() => usePlayerMoving(false));

    sample(100, 100);
    sample(140, 100);
    expect(result.current).toBe(false);
  });

  it("clears movement when it is turned off mid-run", () => {
    const { result, rerender } = renderHook(
      ({ enabled }) => usePlayerMoving(enabled),
      { initialProps: { enabled: true } },
    );

    sample(100, 100);
    sample(140, 100);
    expect(result.current).toBe(true);

    rerender({ enabled: false });
    expect(result.current).toBe(false);
  });
});
