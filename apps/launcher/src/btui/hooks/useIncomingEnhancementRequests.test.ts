import { act, renderHook } from "@testing-library/react";
import { afterEach, beforeEach, expect, it, vi } from "vitest";
import { httpGet } from "../../http/http";
import { useIncomingEnhancementRequests } from "./useIncomingEnhancementRequests";

vi.mock("../../http/http", () => ({ httpGet: vi.fn() }));
const mockedGet = vi.mocked(httpGet);

beforeEach(() => {
  vi.useFakeTimers();
  mockedGet.mockReset();
});
afterEach(() => vi.useRealTimers());

it("opens incoming offers after Craft is already open, once per new offer", async () => {
  let pendingRequests: { requestId: string }[] = [];
  mockedGet.mockImplementation(async () => ({
    success: true,
    pendingRequests,
  }));
  const openEnhance = vi.fn();
  const { unmount } = renderHook(() =>
    useIncomingEnhancementRequests(openEnhance),
  );
  await act(async () => {});
  expect(openEnhance).not.toHaveBeenCalled();

  pendingRequests = [{ requestId: "first" }];
  await act(async () => vi.advanceTimersByTimeAsync(2000));
  expect(openEnhance).toHaveBeenCalledTimes(1);

  // Returning to Craft must not make the same offer steal focus again.
  await act(async () => vi.advanceTimersByTimeAsync(4000));
  expect(openEnhance).toHaveBeenCalledTimes(1);
  pendingRequests = [{ requestId: "first" }, { requestId: "second" }];
  await act(async () => vi.advanceTimersByTimeAsync(2000));
  expect(openEnhance).toHaveBeenCalledTimes(2);

  unmount();
  const calls = mockedGet.mock.calls.length;
  await act(async () => vi.advanceTimersByTimeAsync(4000));
  expect(mockedGet).toHaveBeenCalledTimes(calls);
});

it("ignores a response that arrives after the craft window closes", async () => {
  let resolve!: (value: unknown) => void;
  mockedGet.mockImplementation(
    () =>
      new Promise((done) => {
        resolve = done;
      }),
  );
  const openEnhance = vi.fn();
  const { unmount } = renderHook(() =>
    useIncomingEnhancementRequests(openEnhance),
  );
  unmount();
  await act(async () =>
    resolve({ success: true, pendingRequests: [{ requestId: "late" }] }),
  );
  expect(openEnhance).not.toHaveBeenCalled();
});
