import { renderHook, act } from "@testing-library/react";
import { beforeEach, describe, expect, it } from "vitest";

import { replaceBTStoreState } from "./useBTStore";
import {
  noteGroupPendingRequest,
  publishGroupPendingCount,
  useGroupPendingBadge,
} from "./useGroupPendingBadge";

describe("group pending badge", () => {
  beforeEach(() => {
    replaceBTStoreState({});
  });

  it("is dark until a request arrives", () => {
    const { result } = renderHook(() => useGroupPendingBadge(true));

    expect(result.current).toBe(false);
  });

  it("lights on a pushed request", () => {
    const { result } = renderHook(() => useGroupPendingBadge(true));

    act(() => noteGroupPendingRequest());

    expect(result.current).toBe(true);
  });

  // The bug this covers: the badge lit from a push that reaches every surface,
  // but the answer to it happens in the group window alone. A count published
  // there has to reach the menu, which shares no page with it in game.
  it("goes out when the window that answered publishes a count of zero", () => {
    const { result } = renderHook(() => useGroupPendingBadge(true));

    act(() => noteGroupPendingRequest());
    act(() => publishGroupPendingCount(0));

    expect(result.current).toBe(false);
  });

  it("takes the published count over the push's guess", () => {
    const { result } = renderHook(() => useGroupPendingBadge(true));

    act(() => publishGroupPendingCount(3));
    act(() => noteGroupPendingRequest());

    expect(result.current).toBe(true);

    act(() => publishGroupPendingCount(0));

    expect(result.current).toBe(false);
  });

  it("stays dark for a menu with no group button", () => {
    const { result } = renderHook(() => useGroupPendingBadge(false));

    act(() => publishGroupPendingCount(2));

    expect(result.current).toBe(false);
  });
});
