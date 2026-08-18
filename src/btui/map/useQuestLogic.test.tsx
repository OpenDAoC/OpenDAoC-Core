import { act, renderHook, waitFor } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";

import type { MapMarker, Quest } from "../../models/Quest";
import { getQuestMapMarkers } from "../api/player";
import { useQuestLogic } from "./useQuestLogic";

vi.mock("../api/player", () => ({
  getQuestMapMarkers: vi.fn(),
}));

const getQuestMapMarkersMock = vi.mocked(getQuestMapMarkers);

const deferred = <T,>() => {
  let resolve!: (value: T) => void;
  let reject!: (reason?: unknown) => void;
  const promise = new Promise<T>((resolvePromise, rejectPromise) => {
    resolve = resolvePromise;
    reject = rejectPromise;
  });
  return { promise, resolve, reject };
};

const quest = (): Quest =>
  ({
    id: 7,
    name: "Same id and signature",
    currentStepId: 10,
    markers: [],
    steps: [
      {
        id: 10,
        description: "Find the objective",
        current: 0,
        max: 1,
        isActive: true,
      },
    ],
  }) as unknown as Quest;

const marker = (id: string): MapMarker =>
  ({
    id,
    questId: 7,
    questStepId: 10,
    zoneId: 1,
    x: 10,
    y: 20,
  }) as MapMarker;

describe("useQuestLogic marker login lifecycle", () => {
  afterEach(() => {
    vi.restoreAllMocks();
  });

  it("rejects a deferred old response on an authoritative same-name login", async () => {
    const oldRequest = deferred<{ markers: MapMarker[] }>();
    const newRequest = deferred<{ markers: MapMarker[] }>();
    getQuestMapMarkersMock
      .mockReturnValueOnce(oldRequest.promise)
      .mockReturnValueOnce(newRequest.promise);

    const props = {
      quests: [quest()],
      onlyShowMyQuests: false,
      // Keep this deliberately unchanged across the ClientState transition:
      // playerInfo can lag a same-name relogin.
      playerInfo: { name: "same-character" },
      playerMarker: undefined,
      realmXZones: [],
      setOverrideMapZone: vi.fn(),
    };
    const { result } = renderHook(
      (hookProps: typeof props) => useQuestLogic(hookProps),
      { initialProps: props },
    );

    act(() => result.current.onSelectQuest(props.quests[0]));
    await waitFor(() =>
      expect(getQuestMapMarkersMock).toHaveBeenCalledTimes(1),
    );

    act(() => {
      window.dispatchEvent(
        new CustomEvent("clientstateupdate", { detail: { payload: 4 } }),
      );
    });
    // Keep the exact same quest query value: TanStack structural sharing can
    // preserve it through a same-name relogin, so login generation must rerun
    // the effect rather than relying on a query identity change.
    await waitFor(() =>
      expect(getQuestMapMarkersMock).toHaveBeenCalledTimes(2),
    );

    await act(async () => oldRequest.resolve({ markers: [marker("old")] }));
    expect(result.current.questMapMarkers).toEqual([]);

    await act(async () => newRequest.resolve({ markers: [marker("new")] }));
    await waitFor(() =>
      expect(result.current.questMapMarkers).toEqual([marker("new")]),
    );
  });
});
