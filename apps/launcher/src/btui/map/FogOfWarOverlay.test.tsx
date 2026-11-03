import { act, render, waitFor } from "@testing-library/react";
import { beforeEach, describe, expect, it, vi } from "vitest";
import {
  discoverArea,
  getExplorationPolygons,
  type ExplorationPolygon,
} from "../api/player";
import type { MapZone } from "../../models/MapZone";
import FogOfWarOverlay, {
  BTMAP_PLAYER_POSITION_EVENT,
} from "./FogOfWarOverlay";
import {
  invalidateExplorationPolygonsCache,
  loadDiscoveredIds,
} from "./exploration";

vi.mock("../api/player", () => ({
  discoverArea: vi.fn(),
  getExplorationPolygons: vi.fn(),
}));
vi.mock("../components/PlayerInfoProvider", () => ({
  usePlayerInfo: () => ({ playerInfo: { name: "Explorer" } }),
}));
vi.mock("../../hooks/useListen", () => ({ useListen: vi.fn() }));

const polygon = (npcId = "area-one"): ExplorationPolygon => ({
  npcId,
  name: npcId,
  discovered: false,
  aggroRange: 100,
  cx: 50,
  cy: 50,
  tooltip: {
    quests: { inRangeCount: 0 },
    monsters: {
      greyCount: 0,
      greenCount: 0,
      blueCount: 0,
      yellowCount: 0,
      orangeCount: 0,
      redCount: 0,
      purpleCount: 0,
    },
  },
  points: [
    { x: 0, y: 0 },
    { x: 100, y: 0 },
    { x: 100, y: 100 },
    { x: 0, y: 100 },
  ],
});
const map = (ZoneID = 1) => ({ ZoneID, ZoneType: "normal" }) as MapZone;
const position = () =>
  act(() => {
    window.dispatchEvent(
      new CustomEvent(BTMAP_PLAYER_POSITION_EVENT, {
        detail: { zoneId: 1, x: 50, y: 50 },
      }),
    );
  });
const deferred = () => {
  let resolve!: (result: { success: boolean }) => void;
  const promise = new Promise<{ success: boolean }>((done) => {
    resolve = done;
  });
  return { promise, resolve };
};

describe("confirmed area discoveries", () => {
  beforeEach(() => {
    localStorage.clear();
    invalidateExplorationPolygonsCache();
    vi.mocked(getExplorationPolygons)
      .mockReset()
      .mockResolvedValue({ success: true, polygons: [polygon()] });
    vi.mocked(discoverArea).mockReset();
  });

  it("keeps fog and local storage unchanged while a discovery is pending or rejected on horseback", async () => {
    const request = deferred();
    vi.mocked(discoverArea).mockReturnValue(request.promise);
    const { container } = render(<FogOfWarOverlay currentMap={map()} />);
    position();
    await waitFor(() => expect(discoverArea).toHaveBeenCalledTimes(1));
    expect(container.querySelectorAll("mask polygon")).toHaveLength(0);
    expect(loadDiscoveredIds(1, "Explorer").size).toBe(0);
    await act(async () => request.resolve({ success: false }));
    expect(container.querySelectorAll("mask polygon")).toHaveLength(0);
    expect(loadDiscoveredIds(1, "Explorer").size).toBe(0);
    position();
    expect(discoverArea).toHaveBeenCalledTimes(1);
  });

  it("reveals and caches a confirmed discovery despite a stale polygon response", async () => {
    vi.mocked(discoverArea).mockResolvedValue({ success: true });
    const { container } = render(<FogOfWarOverlay currentMap={map()} />);
    position();
    await waitFor(() =>
      expect(container.querySelectorAll("mask polygon")).toHaveLength(1),
    );
    expect(loadDiscoveredIds(1, "Explorer").has("area-one")).toBe(true);
    expect(discoverArea).toHaveBeenCalledTimes(1);
  });

  it("allows a later on-foot discovery after a mounted request was rejected", async () => {
    const now = vi.spyOn(Date, "now").mockReturnValue(10_000);
    vi.mocked(discoverArea)
      .mockResolvedValueOnce({ success: false })
      .mockResolvedValueOnce({ success: true });
    const { container } = render(<FogOfWarOverlay currentMap={map()} />);
    position();
    await waitFor(() => expect(discoverArea).toHaveBeenCalledTimes(1));
    await act(async () => {});
    expect(container.querySelectorAll("mask polygon")).toHaveLength(0);
    now.mockReturnValue(14_000);
    position();
    await waitFor(() =>
      expect(container.querySelectorAll("mask polygon")).toHaveLength(1),
    );
    expect(discoverArea).toHaveBeenCalledTimes(2);
  });

  it("claims overlapping polygons once each after confirmation", async () => {
    vi.mocked(getExplorationPolygons).mockResolvedValue({
      success: true,
      polygons: [polygon(), polygon("area-two")],
    });
    vi.mocked(discoverArea).mockResolvedValue({ success: true });
    const { container } = render(<FogOfWarOverlay currentMap={map()} />);
    position();
    await waitFor(() =>
      expect(container.querySelectorAll("mask polygon")).toHaveLength(2),
    );
    expect(discoverArea).toHaveBeenCalledTimes(2);
  });

  it("does not reveal an area when the request fails", async () => {
    vi.spyOn(console, "error").mockImplementation(() => {});
    vi.mocked(discoverArea).mockRejectedValue(new Error("offline"));
    const { container } = render(<FogOfWarOverlay currentMap={map()} />);
    position();
    await waitFor(() => expect(console.error).toHaveBeenCalled());
    expect(container.querySelectorAll("mask polygon")).toHaveLength(0);
    expect(loadDiscoveredIds(1, "Explorer").size).toBe(0);
  });

  it("discards a pending reply after changing zones", async () => {
    const request = deferred();
    vi.mocked(discoverArea).mockReturnValue(request.promise);
    const { container, rerender } = render(
      <FogOfWarOverlay currentMap={map()} />,
    );
    position();
    await waitFor(() => expect(discoverArea).toHaveBeenCalledTimes(1));
    rerender(<FogOfWarOverlay currentMap={map(2)} />);
    await act(async () => request.resolve({ success: true }));
    expect(container.querySelectorAll("mask polygon")).toHaveLength(0);
    expect(loadDiscoveredIds(2, "Explorer").size).toBe(0);
  });

  it("ignores optimistic discoveries saved by the old launcher", async () => {
    localStorage.setItem(
      "fog_disc_zone_explorer_1",
      JSON.stringify(["area-one"]),
    );
    const { container } = render(<FogOfWarOverlay currentMap={map()} />);
    await waitFor(() => expect(getExplorationPolygons).toHaveBeenCalled());
    expect(container.querySelectorAll("mask polygon")).toHaveLength(0);
    expect(loadDiscoveredIds(1, "Explorer").size).toBe(0);
  });
});
