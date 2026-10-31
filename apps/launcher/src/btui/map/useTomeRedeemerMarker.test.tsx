import { act, renderHook, waitFor } from "@testing-library/react";
import { beforeEach, describe, expect, it, vi } from "vitest";
import type { NamedTomeStatus } from "../api/player";
import { MessageType } from "../../websockets/MessageType";
import {
  getCachedExplorationPolygons,
  subscribeExplorationPolygons,
} from "./exploration";
import {
  buildTomeRedeemerMarker,
  useTomeRedeemerMarker,
} from "./useTomeRedeemerMarker";

const callbacks = vi.hoisted(() => ({
  message: undefined as undefined | ((event: any) => void),
  exploration: undefined as
    | undefined
    | ((zoneId: number, response: any) => void),
}));

vi.mock("../../hooks/useListen", () => ({
  useListen: (_key: string, callback: (event: any) => void) => {
    callbacks.message = callback;
  },
}));
vi.mock("./exploration", () => ({
  getCachedExplorationPolygons: vi.fn(),
  subscribeExplorationPolygons: vi.fn((callback) => {
    callbacks.exploration = callback;
    return vi.fn();
  }),
}));

const ready = {
  loadedZoneId: 200,
  status: "ready" as const,
  current: 5,
  max: 5,
  tomeName: "Tome of the frontier",
  redeemer: {
    objectId: "redeemer",
    name: "Capital NPC",
    zoneId: 201,
    zoneName: "Capital",
    x: 12000,
    y: 34000,
    z: 100,
  },
};
const capital = { loadedZoneId: 201, status: "unavailable" as const };

describe("tome reward markers", () => {
  beforeEach(() => {
    vi.mocked(getCachedExplorationPolygons).mockResolvedValue({
      success: true,
      polygons: [],
    });
  });

  it("uses the redeemer's zone and coordinates, with a stable source-zone ID", () => {
    expect(buildTomeRedeemerMarker(ready)).toMatchObject({
      id: "tome-redeemer-200",
      zoneId: 201,
      x: 12000,
      y: 34000,
      metadata: { tomeZoneId: 200 },
    });
    expect(
      buildTomeRedeemerMarker({ ...ready, status: "redeemed" }),
    ).toBeNull();
    expect(buildTomeRedeemerMarker({ ...ready, redeemer: null })).toBeNull();
  });

  it("keeps the chosen NPC while the counter switches to the NPC's zone", () => {
    const { result, rerender } = renderHook(
      ({ progress }) => useTomeRedeemerMarker(progress, "Player"),
      {
        initialProps: {
          progress: ready as Partial<NamedTomeStatus> & {
            loadedZoneId: number;
          },
        },
      },
    );
    act(() => {
      result.current.focus(ready);
    });
    rerender({ progress: capital });
    expect(result.current.marker?.id).toBe("tome-redeemer-200");

    act(() => {
      callbacks.exploration!(200, { tome: { ...ready, status: "redeemed" } });
    });
    expect(result.current.marker).toBeNull();
    expect(subscribeExplorationPolygons).toHaveBeenCalled();
  });

  it("keeps a tome NPC chosen from the marker browser across zone changes", () => {
    const { result, rerender } = renderHook(
      ({ progress }) => useTomeRedeemerMarker(progress, "Player"),
      {
        initialProps: {
          progress: ready as Partial<NamedTomeStatus> & {
            loadedZoneId: number;
          },
        },
      },
    );
    act(() => {
      result.current.focusMarker(result.current.marker!);
    });
    rerender({ progress: capital });
    expect(result.current.marker?.id).toBe("tome-redeemer-200");
  });

  it("refreshes an automatic marker when its reward is claimed", () => {
    renderHook(() => useTomeRedeemerMarker(ready, "Player"));
    act(() => {
      callbacks.message!({
        payload: {
          Type: MessageType.RefetchExplorationPolygons,
          Data: { zoneId: 200 },
        },
      });
    });
    expect(getCachedExplorationPolygons).toHaveBeenCalledWith(200, {
      force: true,
    });
  });

  it("keeps a cleared location hidden across refreshes until explicitly focused again", () => {
    const { result, rerender } = renderHook(
      ({ progress }) => useTomeRedeemerMarker(progress, "Player"),
      {
        initialProps: { progress: ready },
      },
    );
    act(() => {
      result.current.dismiss(result.current.marker!);
    });
    rerender({ progress: { ...ready } });
    expect(result.current.marker).toBeNull();
    act(() => {
      result.current.focus(ready);
    });
    expect(result.current.marker?.zoneId).toBe(201);
    act(() => {
      result.current.dismiss(result.current.marker!);
    });
    expect(result.current.marker).toBeNull();
  });

  it("drops a focused NPC and previous dismissals on character change", () => {
    const { result, rerender } = renderHook(
      ({ character, progress }) => useTomeRedeemerMarker(progress, character),
      {
        initialProps: {
          character: "First",
          progress: ready as Partial<NamedTomeStatus> & {
            loadedZoneId: number;
          },
        },
      },
    );
    act(() => {
      result.current.focus(ready);
    });
    rerender({ character: "Second", progress: capital });
    expect(result.current.marker).toBeNull();
    rerender({ character: "Second", progress: ready });
    expect(result.current.marker?.zoneId).toBe(201);
  });

  it("refreshes the source zone on redemption even while viewing the capital", async () => {
    const { result, rerender } = renderHook(
      ({ progress }) => useTomeRedeemerMarker(progress, "Player"),
      {
        initialProps: {
          progress: ready as Partial<NamedTomeStatus> & {
            loadedZoneId: number;
          },
        },
      },
    );
    act(() => {
      result.current.focus(ready);
    });
    rerender({ progress: capital });
    act(() => {
      callbacks.message!({
        payload: {
          Type: MessageType.RefetchExplorationPolygons,
          Data: { zoneId: 201 },
        },
      });
    });
    expect(getCachedExplorationPolygons).not.toHaveBeenCalled();
    act(() => {
      callbacks.message!({
        payload: {
          Type: MessageType.RefetchExplorationPolygons,
          Data: { zoneId: 200 },
        },
      });
    });
    await waitFor(() =>
      expect(getCachedExplorationPolygons).toHaveBeenCalledWith(200, {
        force: true,
      }),
    );
  });
});
