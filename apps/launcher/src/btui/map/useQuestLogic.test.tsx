import { act, renderHook, waitFor } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

import type { MapMarker, Quest } from "../../models/Quest";
import { getQuestMapMarkers } from "../api/player";
import { MapMarkerType } from "../components/MapMarker";
import { useQuestLogic } from "./useQuestLogic";

vi.mock("../api/player", () => ({
  getQuestMapMarkers: vi.fn(),
}));

const getQuestMapMarkersMock = vi.mocked(getQuestMapMarkers);

// Heatmap toggles persist in localStorage; keep each test's toggles its own.
beforeEach(() => {
  localStorage.clear();
});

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

const liveQuest = (id: number, markers: MapMarker[]): Quest =>
  ({
    ...quest(),
    id,
    playerHas: true,
    markers,
    markersAreAuthoritative: true,
  }) as Quest;

const heatmapMarker = (
  id: string,
  questId: number,
  zoneId: number,
): MapMarker =>
  ({
    ...marker(id),
    questId,
    zoneId,
    type: MapMarkerType.QuestStepGoal,
  }) as MapMarker;

describe("useQuestLogic marker login lifecycle", () => {
  afterEach(() => {
    vi.restoreAllMocks();
  });

  it("groups available Epic quests in their own category", () => {
    const epicQuest = {
      ...quest(),
      id: 1500000001,
      name: "A Skald's Voice",
      category: "Epic",
      playerHas: false,
      recommendedLevel: 7,
      markers: [{ ...marker("epic-giver"), questId: 1500000001, zoneId: 1 }],
    } as Quest;
    const props = {
      quests: [epicQuest],
      onlyShowMyQuests: false,
      playerInfo: {
        name: "bonedancer",
        level: 20,
        zoneId: 1,
        zoneName: "Mularn",
      },
      playerMarker: undefined,
      realmXZones: [],
      currentMapZoneId: 1,
      setOverrideMapZone: vi.fn(),
    };

    const { result } = renderHook(() => useQuestLogic(props));

    expect(result.current.questCategories).toEqual([
      { name: "Epic", quests: [epicQuest] },
    ]);
  });

  it("previews an in-zone quest without changing enabled heatmaps and restores on leave", async () => {
    const enabledQuest = liveQuest(7, [
      heatmapMarker("enabled", 7, 1),
      { ...heatmapMarker("enabled", 7, 1), x: 30 },
    ]);
    const previewQuest = liveQuest(8, [
      heatmapMarker("preview", 8, 1),
      { ...heatmapMarker("preview", 8, 1), x: 30 },
    ]);
    const props = {
      quests: [enabledQuest, previewQuest],
      onlyShowMyQuests: false,
      playerInfo: { name: "preview-character" },
      playerMarker: undefined,
      realmXZones: [],
      currentMapZoneId: 1,
      setOverrideMapZone: vi.fn(),
    };
    const { result } = renderHook(() => useQuestLogic(props));

    act(() => result.current.toggleQuestHeatmap(enabledQuest));
    await waitFor(() =>
      expect(
        result.current.heatmapMarkers.map((candidate) => candidate.questId),
      ).toEqual([7, 7]),
    );

    act(() => result.current.previewQuestHeatmap(previewQuest));
    await waitFor(() => {
      expect(result.current.heatmapQuestIds).toEqual([7]);
      expect(result.current.hoveredHeatmapQuestId).toBe(8);
      expect(
        result.current.heatmapMarkers.map((candidate) => candidate.questId),
      ).toEqual([7, 7, 8, 8]);
    });

    act(() => result.current.previewQuestHeatmap(undefined));
    await waitFor(() => {
      expect(result.current.hoveredHeatmapQuestId).toBeUndefined();
      expect(result.current.heatmapQuestIds).toEqual([7]);
      expect(
        result.current.heatmapMarkers.map((candidate) => candidate.questId),
      ).toEqual([7, 7]);
    });
  });

  it("renders a one-location quest goal as an exact marker instead of a heatmap", async () => {
    const enabledQuest = liveQuest(7, [heatmapMarker("single", 7, 1)]);
    const props = {
      quests: [enabledQuest],
      onlyShowMyQuests: false,
      playerInfo: { name: "single-target-character" },
      playerMarker: undefined,
      realmXZones: [],
      currentMapZoneId: 1,
      setOverrideMapZone: vi.fn(),
    };
    const { result } = renderHook(() => useQuestLogic(props));

    act(() => result.current.toggleQuestHeatmap(enabledQuest));

    await waitFor(() => {
      expect(result.current.heatmapMarkers).toEqual([]);
      expect(result.current.singleTargetQuestMarkers).toHaveLength(1);
      expect(result.current.singleTargetQuestMarkers[0]).toMatchObject({
        id: "single",
        questId: 7,
        questStepId: 10,
      });
    });
  });

  it("does not preview an out-of-zone quest", async () => {
    const previewQuest = liveQuest(8, [heatmapMarker("elsewhere", 8, 2)]);
    const props = {
      quests: [previewQuest],
      onlyShowMyQuests: false,
      playerInfo: { name: "preview-character" },
      playerMarker: undefined,
      realmXZones: [],
      currentMapZoneId: 1,
      setOverrideMapZone: vi.fn(),
    };
    const { result } = renderHook(() => useQuestLogic(props));

    act(() => result.current.previewQuestHeatmap(previewQuest));
    await waitFor(() =>
      expect(result.current.hoveredHeatmapQuestId).toBeUndefined(),
    );
    expect(result.current.heatmapQuestIds).toEqual([]);
    expect(result.current.heatmapMarkers).toEqual([]);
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

describe("useQuestLogic heatmap release", () => {
  const renderWithHeatmap = (heldQuest: Quest) => {
    const baseProps = {
      onlyShowMyQuests: false,
      playerInfo: { name: "heatmap-character" },
      playerMarker: undefined,
      realmXZones: [],
      currentMapZoneId: 1,
      setOverrideMapZone: vi.fn(),
    };
    const hook = renderHook(
      ({ quests }: { quests: Quest[] }) =>
        useQuestLogic({ ...baseProps, quests }),
      { initialProps: { quests: [heldQuest] } },
    );
    act(() => hook.result.current.toggleQuestHeatmap(heldQuest));
    expect(hook.result.current.heatmapQuestIds).toEqual([heldQuest.id]);
    return hook;
  };

  it("keeps an epic's heatmap when a region port briefly lists it as un-held", () => {
    const epic = {
      ...liveQuest(1500000001, [heatmapMarker("epic", 1500000001, 1)]),
      category: "Epic",
    } as Quest;
    const { result, rerender } = renderWithHeatmap(epic);

    rerender({ quests: [{ ...epic, playerHas: false }] });
    rerender({ quests: [epic] });

    expect(result.current.heatmapQuestIds).toEqual([epic.id]);
  });

  it("drops a finished quest's heatmap", () => {
    const held = liveQuest(7, [heatmapMarker("held", 7, 1)]);
    const { result, rerender } = renderWithHeatmap(held);

    rerender({ quests: [{ ...held, isFinished: true }] });

    expect(result.current.heatmapQuestIds).toEqual([]);
  });
});

describe("useQuestLogic heatmap persistence", () => {
  const held = liveQuest(7, [heatmapMarker("held", 7, 1)]);
  const other = liveQuest(8, [heatmapMarker("other", 8, 1)]);
  const props = (name: string | undefined) => ({
    quests: [held, other],
    onlyShowMyQuests: false,
    playerInfo: name ? { name } : undefined,
    playerMarker: undefined,
    realmXZones: [],
    currentMapZoneId: 1,
    setOverrideMapZone: vi.fn(),
  });

  it("keeps toggled heatmaps when the map window is closed and reopened", () => {
    const first = renderHook(() => useQuestLogic(props("Sidnne")));
    act(() => first.result.current.toggleQuestHeatmap(held));
    // A companion close destroys the window, unmounting the whole map.
    first.unmount();

    const reopened = renderHook(() => useQuestLogic(props("Sidnne")));
    expect(reopened.result.current.heatmapQuestIds).toEqual([held.id]);
  });

  it("restores toggles once the character arrives after the window opens", () => {
    const first = renderHook(() => useQuestLogic(props("Sidnne")));
    act(() => first.result.current.toggleQuestHeatmap(held));
    first.unmount();

    const reopened = renderHook(
      ({ name }: { name?: string }) => useQuestLogic(props(name)),
      { initialProps: { name: undefined as string | undefined } },
    );
    expect(reopened.result.current.heatmapQuestIds).toEqual([]);
    reopened.rerender({ name: "Sidnne" });
    expect(reopened.result.current.heatmapQuestIds).toEqual([held.id]);
  });

  it("keeps each character's toggles apart", () => {
    const hook = renderHook(
      ({ name }: { name: string }) => useQuestLogic(props(name)),
      { initialProps: { name: "Sidnne" } },
    );
    act(() => hook.result.current.toggleQuestHeatmap(held));
    hook.rerender({ name: "Alt" });
    expect(hook.result.current.heatmapQuestIds).toEqual([]);
    act(() => hook.result.current.toggleQuestHeatmap(other));
    hook.rerender({ name: "Sidnne" });
    expect(hook.result.current.heatmapQuestIds).toEqual([held.id]);
  });

  it("forgets toggles the player cleared", () => {
    const first = renderHook(() => useQuestLogic(props("Sidnne")));
    act(() => first.result.current.toggleQuestHeatmap(held));
    act(() => first.result.current.clearQuestHeatmaps());
    first.unmount();

    const reopened = renderHook(() => useQuestLogic(props("Sidnne")));
    expect(reopened.result.current.heatmapQuestIds).toEqual([]);
  });
});
