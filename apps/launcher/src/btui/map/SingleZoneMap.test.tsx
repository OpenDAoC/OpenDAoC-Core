import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";

import type { MapZone } from "../../models/MapZone";
import type { MapMarker, Quest } from "../../models/Quest";
import SingleZoneMap from "./SingleZoneMap";

vi.mock("./FogOfWarOverlay", () => ({
  BTMAP_PLAYER_POSITION_EVENT: "btmap-player-position",
  default: () => <div data-testid="fog-target" />,
}));

vi.mock("../components/MapMarker", async (importOriginal) => ({
  ...(await importOriginal<typeof import("../components/MapMarker")>()),
  default: ({ marker }: { marker: MapMarker }) => (
    <div data-testid={`marker-${marker.id}`} />
  ),
}));

const currentMap = { ZoneID: 1 } as MapZone;
const quest = {
  id: 7,
  name: "Portal objective",
  currentStepId: 1,
  steps: [{ id: 1, current: 2, max: 3, isActive: true }],
} as Quest;
const marker = {
  id: "quest-marker",
  questId: 7,
  questStepId: 1,
  zoneId: 1,
  x: 100,
  y: 100,
  mapAreaX: 0,
  mapAreaY: 0,
  mapAreaWidth: 588,
  mapAreaHeight: 588,
} as MapMarker;

const rect = {
  left: 0,
  top: 0,
  right: 588,
  bottom: 588,
  width: 588,
  height: 588,
  x: 0,
  y: 0,
  toJSON: () => ({}),
} as DOMRect;

const renderMap = (
  onPingToGroup = vi.fn(),
  connectedZones: {
    north: MapZone[];
    south: MapZone[];
    west: MapZone[];
    east: MapZone[];
  } = { north: [], south: [], west: [], east: [] },
  markers: MapMarker[] = [],
) => {
  render(
    <SingleZoneMap
      currentMap={currentMap}
      showAreaRegions={false}
      showAreaLabels={false}
      townClusters={[]}
      showTownNames={false}
      showKeepNames={false}
      showDungeonNames={false}
      mapMarkersToDraw={markers}
      onSelectMarker={vi.fn()}
      heatmapMarkers={[marker]}
      singleTargetQuestMarkers={[]}
      heatmapQuests={[quest]}
      connectedZones={connectedZones}
      onSelectMap={vi.fn()}
      showRealmOverview={false}
      showingFrontiers={false}
      playerInfo={undefined}
      onPingToGroup={onPingToGroup}
      mapTransform={{ x: 0, y: 0, scale: 1 }}
      isDragging={false}
      dragDistance={0}
      onClearSelection={vi.fn()}
      handleMouseDown={vi.fn()}
      handleMouseMove={vi.fn()}
      handleMouseUp={vi.fn()}
      handleMouseLeave={vi.fn()}
      handleWheel={vi.fn()}
      onResetZoom={vi.fn()}
    />,
  );
  return onPingToGroup;
};

it("only draws location markers on their own zone map", () => {
  const local = { ...marker, id: "local", type: "SharedLocation" } as MapMarker;
  const capital = { ...local, id: "capital-tome", zoneId: 201 };
  renderMap(vi.fn(), undefined, [local, capital]);
  expect(screen.getByTestId("marker-local")).toBeInTheDocument();
  expect(screen.queryByTestId("marker-capital-tome")).not.toBeInTheDocument();
});

describe("SingleZoneMap connected zone labels", () => {
  it("lays west-edge zone labels out vertically, reading bottom-to-top", () => {
    renderMap(vi.fn(), {
      north: [],
      south: [],
      west: [{ ZoneID: 8, ZoneName: "Campacorentin Forest" } as MapZone],
      east: [],
    });

    const label = screen.getByRole("button", {
      name: "Campacorentin Forest",
    });
    expect(label).toHaveClass("whitespace-nowrap");
    expect(label.firstElementChild).toHaveStyle({
      writingMode: "vertical-rl",
      transform: "rotate(180deg)",
    });
  });

  it("lays east-edge zone labels out vertically, reading top-to-bottom", () => {
    renderMap(vi.fn(), {
      north: [],
      south: [],
      west: [],
      east: [{ ZoneID: 9, ZoneName: "Camelot Hills" } as MapZone],
    });

    const label = screen.getByRole("button", {
      name: "Camelot Hills",
    });
    expect(label).toHaveClass("whitespace-nowrap");
    expect(label.firstElementChild).toHaveStyle({ writingMode: "vertical-rl" });
  });
});

describe("SingleZoneMap portal capture handlers", () => {
  afterEach(() => {
    vi.restoreAllMocks();
  });

  it("ignores right-button portal events but handles physically contained FogOfWar events", async () => {
    const context = {
      createRadialGradient: () => ({ addColorStop: vi.fn() }),
      clearRect: vi.fn(),
      beginPath: vi.fn(),
      arc: vi.fn(),
      fill: vi.fn(),
      getImageData: (_x: number, _y: number, width: number, height: number) => {
        const data = new Uint8ClampedArray(width * height * 4);
        for (let index = 3; index < data.length; index += 4) data[index] = 128;
        return { data } as ImageData;
      },
    };
    vi.spyOn(HTMLCanvasElement.prototype, "getContext").mockImplementation(
      () => context as unknown as CanvasRenderingContext2D,
    );
    vi.spyOn(HTMLElement.prototype, "getBoundingClientRect").mockReturnValue(
      rect,
    );
    const offsetWidth = Object.getOwnPropertyDescriptor(
      HTMLElement.prototype,
      "offsetWidth",
    );
    Object.defineProperty(HTMLElement.prototype, "offsetWidth", {
      configurable: true,
      get: () => 588,
    });

    try {
      const onPingToGroup = renderMap();
      const canvas = document.querySelector(".heatmap-canvas")!;
      fireEvent.mouseMove(canvas.parentElement!, {
        clientX: 100,
        clientY: 100,
      });
      await waitFor(() =>
        expect(screen.getByTestId("quest-heatmap-tooltip")).toHaveTextContent(
          "Portal objective",
        ),
      );

      const tooltip = screen.getByTestId("quest-heatmap-tooltip");
      const mouseDown = new MouseEvent("mousedown", {
        bubbles: true,
        button: 2,
        cancelable: true,
      });
      const contextMenu = new MouseEvent("contextmenu", {
        bubbles: true,
        button: 2,
        cancelable: true,
      });
      fireEvent(tooltip, mouseDown);
      fireEvent(tooltip, contextMenu);

      expect(onPingToGroup).not.toHaveBeenCalled();
      expect(mouseDown.defaultPrevented).toBe(false);
      expect(contextMenu.defaultPrevented).toBe(false);

      const fogMouseDown = new MouseEvent("mousedown", {
        bubbles: true,
        button: 2,
        cancelable: true,
        clientX: 100,
        clientY: 100,
      });
      fireEvent(screen.getByTestId("fog-target"), fogMouseDown);

      expect(onPingToGroup).toHaveBeenCalledOnce();
      expect(fogMouseDown.defaultPrevented).toBe(true);
    } finally {
      if (offsetWidth) {
        Object.defineProperty(
          HTMLElement.prototype,
          "offsetWidth",
          offsetWidth,
        );
      }
    }
  });
});
