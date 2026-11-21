import { act, render, waitFor } from "@testing-library/react";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { discoverArea, getExplorationPolygons, getMapFog } from "../api/player";
import type { MapZone } from "../../models/MapZone";
import FogOfWarOverlay, {
  BTMAP_PLAYER_POSITION_EVENT,
} from "./FogOfWarOverlay";
import { invalidateExplorationPolygonsCache } from "./exploration";
import {
  FOG_BYTES,
  decodeFogCells,
  fogCellIndex,
  isCellRevealed,
  stampFog,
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

const ZONE = 65536;
const map = (ZoneID = 1, ZoneType = "normal") =>
  ({ ZoneID, ZoneType }) as MapZone;
const toBase64 = (cells: Uint8Array) =>
  btoa(String.fromCharCode(...Array.from(cells)));
const fogReply = (cells = new Uint8Array(FOG_BYTES), enabled = true) => ({
  success: true,
  zoneId: 1,
  gridSize: 128,
  zoneWidth: ZONE,
  zoneHeight: ZONE,
  revealRadius: 4000,
  cells: toBase64(cells),
  enabled,
});
const moveTo = (x: number, y: number, zoneId = 1) =>
  act(() => {
    window.dispatchEvent(
      new CustomEvent(BTMAP_PLAYER_POSITION_EVENT, {
        detail: { zoneId, x, y },
      }),
    );
  });

describe("map fog grid", () => {
  it("decodes the server's bit layout", () => {
    const cells = new Uint8Array(FOG_BYTES);
    cells[0] = 0b0000_0101; // cells 0 and 2
    cells[16] = 0b1000_0000; // cell 135 = (7, 1)
    const decoded = decodeFogCells(toBase64(cells));
    expect(isCellRevealed(decoded, 0)).toBe(true);
    expect(isCellRevealed(decoded, 1)).toBe(false);
    expect(isCellRevealed(decoded, 2)).toBe(true);
    expect(isCellRevealed(decoded, 135)).toBe(true);
  });

  it("reveals the same disc as the server around a cell centre", () => {
    const cells = new Uint8Array(FOG_BYTES);
    const centre = fogCellIndex(32768, 32768, ZONE, ZONE);
    expect(stampFog(cells, centre, ZONE, ZONE, 4000)).toBe(true);
    expect(stampFog(cells, centre, ZONE, ZONE, 4000)).toBe(false);
    let count = 0;
    for (let i = 0; i < 128 * 128; i++) if (isCellRevealed(cells, i)) count++;
    // MapFogTests.Reveal_is_a_disc_around_the_cell_centre checks the same range.
    expect(count).toBeGreaterThanOrEqual(170);
    expect(count).toBeLessThanOrEqual(215);
    expect(isCellRevealed(cells, centre + 7)).toBe(true);
    expect(isCellRevealed(cells, centre + 8)).toBe(false);
  });

  it("ignores positions outside the zone", () => {
    expect(fogCellIndex(-1, 10, ZONE, ZONE)).toBe(-1);
    expect(fogCellIndex(ZONE, 10, ZONE, ZONE)).toBe(-1);
    expect(fogCellIndex(511, 512, ZONE, ZONE)).toBe(128);
  });
});

describe("fog of war overlay", () => {
  beforeEach(() => {
    localStorage.clear();
    invalidateExplorationPolygonsCache();
    vi.mocked(discoverArea).mockReset();
    vi.mocked(getExplorationPolygons)
      .mockReset()
      .mockResolvedValue({ success: true, polygons: [] });
    vi.mocked(getMapFog).mockReset().mockResolvedValue(fogReply());
  });

  it("loads the zone's fog grid and draws the fog layer", async () => {
    const { container } = render(<FogOfWarOverlay currentMap={map()} />);
    await waitFor(() => expect(getMapFog).toHaveBeenCalledWith(1));
    expect(
      container.querySelector('[data-testid="map-fog-layer"]'),
    ).not.toBeNull();
  });

  it("never claims exploration areas from the map", async () => {
    render(<FogOfWarOverlay currentMap={map()} />);
    await waitFor(() => expect(getMapFog).toHaveBeenCalled());
    moveTo(50, 50);
    moveTo(20000, 20000);
    await act(async () => {
      await Promise.resolve();
    });
    expect(discoverArea).not.toHaveBeenCalled();
  });

  it("asks the server again when the window is shown", async () => {
    render(<FogOfWarOverlay currentMap={map()} />);
    await waitFor(() => expect(getMapFog).toHaveBeenCalledTimes(1));
    act(() => {
      document.dispatchEvent(new Event("visibilitychange"));
    });
    await waitFor(() => expect(getMapFog).toHaveBeenCalledTimes(2));
  });

  it("hides the fog when the server keeps none for this player", async () => {
    vi.mocked(getMapFog).mockResolvedValue(
      fogReply(new Uint8Array(FOG_BYTES), false),
    );
    const { container } = render(<FogOfWarOverlay currentMap={map()} />);
    await waitFor(() =>
      expect(
        container.querySelector('[data-testid="map-fog-layer"]'),
      ).toBeNull(),
    );
  });

  it("draws nothing in dungeons", async () => {
    const { container } = render(
      <FogOfWarOverlay currentMap={map(1, "dungeon")} />,
    );
    expect(container.innerHTML).toBe("");
    expect(getMapFog).not.toHaveBeenCalled();
  });
});
