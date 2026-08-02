import { act, renderHook } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { httpGet } from "../http/http";
import { SERVER_STATUS_POLL_MS, useServerStatus } from "./useServerStatus";

vi.mock("../http/http", () => ({
  httpGet: vi.fn(),
}));

const httpGetMock = vi.mocked(httpGet);

describe("useServerStatus", () => {
  beforeEach(() => {
    vi.useFakeTimers();
    httpGetMock.mockReset();
    httpGetMock.mockResolvedValue({ status: "Online", Total: 42 });
  });

  afterEach(() => {
    vi.useRealTimers();
  });

  it("polls every 30 seconds outside the game and stops while in-game", async () => {
    const { rerender, result } = renderHook(
      ({ isPlayerInGame }) => useServerStatus(isPlayerInGame),
      { initialProps: { isPlayerInGame: false } },
    );

    await act(async () => Promise.resolve());
    expect(httpGetMock).toHaveBeenCalledTimes(1);
    expect(result.current.serverStats).toMatchObject({
      status: "Online",
      Total: 42,
      loaded: true,
    });

    await act(async () => {
      await vi.advanceTimersByTimeAsync(SERVER_STATUS_POLL_MS);
    });
    expect(httpGetMock).toHaveBeenCalledTimes(2);

    rerender({ isPlayerInGame: true });
    await act(async () => {
      await vi.advanceTimersByTimeAsync(SERVER_STATUS_POLL_MS * 2);
    });
    expect(httpGetMock).toHaveBeenCalledTimes(2);

    rerender({ isPlayerInGame: false });
    await act(async () => Promise.resolve());
    expect(httpGetMock).toHaveBeenCalledTimes(3);
  });
});
