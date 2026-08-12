import { render } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

import { PlayerInfoProvider } from "./PlayerInfoProvider";
import { MessageType } from "../../websockets/MessageType";

// A surface the launcher opened in game, which is the only kind that waits for
// a player at all.
vi.mock("../../http/http", () => ({ isCefInGame: true }));

const relayCefRealtimeCommand = vi.hoisted(() => vi.fn(async () => undefined));
vi.mock("../../services/cefRealtimeBridge", () => ({
  relayCefRealtimeCommand,
  shouldProxyCefRealtime: true,
}));

vi.mock("../../services/playerInfoSource", () => ({
  fetchSharedPlayerInfo: vi.fn(async () => undefined),
  getCachedPlayerInfo: vi.fn(() => undefined),
  setSharedPlayerInfo: vi.fn(),
}));

vi.mock("../../settings/playerSettings", () => ({
  subscribePlayerSettingChanges: () => () => {},
}));

vi.mock("../map/exploration", () => ({
  clearExplorationPolygonsCache: vi.fn(),
}));

// The provider hears server pushes through this, so the test drives the pushes
// by holding on to the handler it registers.
const pushHandlers = vi.hoisted(() => [] as ((payload: unknown) => void)[]);
vi.mock("../../hooks/useListen", () => ({
  useListen: (event: string, handler: (payload: unknown) => void) => {
    if (event === "btwebsocketmessage") pushHandlers.push(handler);
  },
}));

const pushMissingPlayer = () => {
  for (const handler of pushHandlers) {
    handler({
      payload: {
        Type: MessageType.PlayerInfo,
        Data: { isValid: false, error: "no player found" },
      },
    });
  }
};

describe("waiting in game for a player who is not there yet", () => {
  beforeEach(() => {
    pushHandlers.length = 0;
    relayCefRealtimeCommand.mockClear();
    window.history.replaceState({}, "", "/btui/map?btuiController=launcher");
    vi.useFakeTimers();
  });

  afterEach(() => {
    vi.useRealTimers();
  });

  const show = () =>
    window.dispatchEvent(
      new CustomEvent("btui-window-visibility-changed", {
        detail: { visible: true },
      }),
    );

  // The CEF host outlives the game. Left unbounded, every surface still up
  // asked the launcher for a player once a second forever, and each answer was
  // another push that started the wait again.
  it("gives up rather than asking the launcher forever", async () => {
    render(
      <PlayerInfoProvider>
        <div />
      </PlayerInfoProvider>,
    );
    show();

    for (let tick = 0; tick < 60; tick += 1) {
      pushMissingPlayer();
      await vi.advanceTimersByTimeAsync(1000);
    }

    expect(relayCefRealtimeCommand.mock.calls.length).toBeLessThanOrEqual(31);
  });

  // Showing the window again is a fresh reason to expect a player, so a wait
  // that was given up on has to start over.
  it("waits again when the window is shown again", async () => {
    render(
      <PlayerInfoProvider>
        <div />
      </PlayerInfoProvider>,
    );
    show();

    for (let tick = 0; tick < 60; tick += 1) {
      pushMissingPlayer();
      await vi.advanceTimersByTimeAsync(1000);
    }
    const asksBefore = relayCefRealtimeCommand.mock.calls.length;

    show();
    pushMissingPlayer();
    await vi.advanceTimersByTimeAsync(1000);

    expect(relayCefRealtimeCommand.mock.calls.length).toBeGreaterThan(
      asksBefore,
    );
  });
});
