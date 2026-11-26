import { fireEvent, render, waitFor } from "@testing-library/react";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { discoverArea, getExplorationPolygons, getMapFog } from "../api/player";
import type { MapZone } from "../../models/MapZone";
import FogOfWarOverlay, { TERRITORY_HOVER_EVENT } from "./FogOfWarOverlay";
import { invalidateExplorationPolygonsCache } from "./exploration";
import {
  clearMapFogCache,
  fetchMapFog,
  getShownFog,
  regionPath,
} from "./mapFog";

vi.mock("../api/player", () => ({
  discoverArea: vi.fn(),
  getExplorationPolygons: vi.fn(),
  getMapFog: vi.fn(),
}));
vi.mock("../components/PlayerInfoProvider", () => ({
  usePlayerInfo: () => ({ playerInfo: { name: "Explorer" } }),
}));
vi.mock("../../hooks/useListen", () => ({ useListen: vi.fn() }));

const map = (ZoneID = 1, ZoneType = "normal") =>
  ({ ZoneID, ZoneType }) as MapZone;
const square = (id: number, x: number) => ({
  id,
  name: "Region " + id,
  kind: "wild",
  x: x + 500,
  y: 500,
  rings: [
    [
      [x, 0],
      [x + 1000, 0],
      [x + 1000, 1000],
      [x, 1000],
    ],
  ] as [number, number][][],
});

describe("map fog regions", () => {
  beforeEach(() => {
    clearMapFogCache();
    vi.mocked(getMapFog).mockReset();
  });

  it("asks for a zone's shapes only once", async () => {
    vi.mocked(getMapFog)
      .mockResolvedValueOnce({
        success: true,
        enabled: true,
        regionCount: 2,
        revealed: [2],
        regions: [square(1, 0), square(2, 1000)],
      })
      .mockResolvedValueOnce({
        success: true,
        enabled: true,
        regionCount: 2,
        revealed: [1, 2],
      });
    const first = await fetchMapFog(7);
    expect(getMapFog).toHaveBeenLastCalledWith(7, true);
    expect([...first!.revealed]).toEqual([2]);
    const second = await fetchMapFog(7);
    expect(getMapFog).toHaveBeenLastCalledWith(7, false);
    expect(second!.regions).toHaveLength(2);
    expect([...second!.revealed]).toEqual([1, 2]);
  });

  it("has no fog where the server has none", async () => {
    vi.mocked(getMapFog).mockResolvedValue({ success: true, enabled: false });
    expect((await fetchMapFog(26))!.enabled).toBe(false);
  });

  it("draws every ring so holes stay open", () => {
    const region = square(1, 0);
    region.rings.push([
      [400, 400],
      [600, 400],
      [600, 600],
    ]);
    const d = regionPath(region, (x, y) => ({ x: x / 10, y: y / 10 }));
    expect(d).toBe(
      "M0.0 0.0L100.0 0.0L100.0 100.0L0.0 100.0ZM40.0 40.0L60.0 40.0L60.0 60.0Z",
    );
  });
});

describe("fog of war overlay", () => {
  beforeEach(() => {
    localStorage.clear();
    clearMapFogCache();
    invalidateExplorationPolygonsCache();
    vi.mocked(discoverArea).mockReset();
    vi.mocked(getExplorationPolygons)
      .mockReset()
      .mockResolvedValue({ success: true, polygons: [] });
    vi.mocked(getMapFog).mockReset();
  });

  it("fogs the zone except the revealed regions", async () => {
    vi.mocked(getMapFog).mockResolvedValue({
      success: true,
      enabled: true,
      regionCount: 2,
      revealed: [1],
      regions: [square(1, 0), square(2, 1000)],
    });
    const { container } = render(<FogOfWarOverlay currentMap={map()} />);
    await waitFor(() =>
      expect(container.querySelector("[data-map-fog]")).not.toBeNull(),
    );
    const fog = container.querySelector("[data-map-fog]")!;
    expect(fog.getAttribute("data-fog-revealed")).toBe("1");
    expect(fog.querySelectorAll("mask path")).toHaveLength(1);
    expect(discoverArea).not.toHaveBeenCalled();
  });

  it("shares the shown fog and its bonus with the Exploration tab", async () => {
    vi.mocked(getMapFog).mockResolvedValue({
      success: true,
      enabled: true,
      regionCount: 2,
      revealed: [1, 2],
      regions: [square(1, 0), square(2, 1000)],
      completionRewarded: true,
      bonus: {
        experience: 1000,
        experiencePercent: 40,
        money: 5000,
        moneyText: "50 silver",
      },
    });
    const { unmount } = render(<FogOfWarOverlay currentMap={map(3)} />);
    await waitFor(() => expect(getShownFog()?.zoneId).toBe(3));
    expect(getShownFog()!.completionRewarded).toBe(true);
    expect(getShownFog()!.bonus!.moneyText).toBe("50 silver");
    unmount();
    expect(getShownFog()).toBeNull();
  });

  it("hovers territories and sends their details", async () => {
    vi.mocked(getMapFog).mockResolvedValue({
      success: true,
      enabled: true,
      regionCount: 2,
      revealed: [1],
      regions: [square(1, 0), square(2, 1000)],
      territories: [
        {
          id: 2,
          places: [1, 3],
          nameds: [0, 2],
          threat: [0, 0, 4, 1, 0, 0, 0],
        },
      ],
    });
    const details: any[] = [];
    const listener = (e: Event) => details.push((e as CustomEvent).detail);
    window.addEventListener(TERRITORY_HOVER_EVENT, listener);
    const { container } = render(<FogOfWarOverlay currentMap={map(4)} />);
    await waitFor(() =>
      expect(container.querySelector('[data-territory="2"]')).not.toBeNull(),
    );
    fireEvent.mouseEnter(container.querySelector('[data-territory="2"]')!);
    window.removeEventListener(TERRITORY_HOVER_EVENT, listener);
    const detail = details.find((d) => d);
    expect(detail.name).toBe("Region 2");
    expect(detail.charted).toBe(false);
    expect(detail.places).toEqual({ current: 1, max: 3 });
    expect(detail.nameds).toEqual({ current: 0, max: 2 });
    expect(detail.composition.dominantLabel).toBe("Blue leaning");
    expect(
      container.querySelector('[data-territory-hover="2"]'),
    ).not.toBeNull();
  });

  it("shows no fog in dungeons", async () => {
    const { container } = render(
      <FogOfWarOverlay currentMap={map(129, "dungeon")} />,
    );
    await new Promise((r) => setTimeout(r, 20));
    expect(getMapFog).not.toHaveBeenCalled();
    expect(container.querySelector("[data-map-fog]")).toBeNull();
  });
});
