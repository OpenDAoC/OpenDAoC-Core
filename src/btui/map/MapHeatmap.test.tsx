import {
  act,
  fireEvent,
  render,
  screen,
  waitFor,
} from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";

import type { MapZone } from "../../models/MapZone";
import type { MapMarker, Quest } from "../../models/Quest";
import MapHeatmap from "./MapHeatmap";

const currentMap = { ZoneID: 1 } as MapZone;
const quest = {
  id: 7,
  name: "Polygon objective",
  currentStepId: 1,
  steps: [
    {
      id: 1,
      description: "Capture the first objective",
      current: 2,
      max: 3,
      isActive: true,
    },
  ],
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

const alphaImageData = (width: number, height: number) => {
  const data = new Uint8ClampedArray(width * height * 4);
  for (let index = 3; index < data.length; index += 4) data[index] = 128;
  return { data } as ImageData;
};

describe("MapHeatmap shared hover surface", () => {
  afterEach(() => {
    vi.useRealTimers();
    vi.restoreAllMocks();
  });

  it("samples a heatmap beneath a FogOfWar hit layer and keeps its portal reachable", async () => {
    const getImageData = vi.fn(
      (_x: number, _y: number, width: number, height: number) =>
        alphaImageData(width, height),
    );
    const context = {
      createRadialGradient: () => ({ addColorStop: vi.fn() }),
      clearRect: vi.fn(),
      beginPath: vi.fn(),
      arc: vi.fn(),
      fill: vi.fn(),
      getImageData,
    };
    vi.spyOn(HTMLCanvasElement.prototype, "getContext").mockImplementation(
      () => context as unknown as CanvasRenderingContext2D,
    );
    vi.spyOn(
      HTMLCanvasElement.prototype,
      "getBoundingClientRect",
    ).mockReturnValue({
      left: 0,
      top: 0,
      right: 588,
      bottom: 588,
      width: 588,
      height: 588,
      x: 0,
      y: 0,
      toJSON: () => ({}),
    } as DOMRect);

    const mapWheelHandler = vi.fn();
    const mapMouseDownHandler = vi.fn();
    const mapPointerDownHandler = vi.fn();
    const mapClickHandler = vi.fn();
    const mapContextMenuHandler = vi.fn();

    const { rerender } = render(
      <div
        data-testid="map-surface"
        onWheel={(event) => {
          mapWheelHandler(event);
          event.preventDefault();
        }}
        onMouseDown={(event) => {
          mapMouseDownHandler(event);
          event.preventDefault();
        }}
        onPointerDown={mapPointerDownHandler}
        onClick={mapClickHandler}
        onContextMenu={(event) => {
          mapContextMenuHandler(event);
          event.preventDefault();
        }}
      >
        <MapHeatmap
          currentMap={currentMap}
          markers={[marker]}
          quests={[quest]}
        />
        <svg>
          <polygon data-testid="fog-polygon" points="0,0 588,0 588,588" />
        </svg>
      </div>,
    );

    // The polygon receives the pointer event, but its shared map container
    // samples the heatmap too instead of requiring the canvas to be topmost.
    fireEvent.mouseMove(screen.getByTestId("fog-polygon"), {
      clientX: 100,
      clientY: 100,
    });
    await waitFor(() =>
      expect(screen.getByTestId("quest-heatmap-tooltip")).toHaveTextContent(
        "Polygon objective",
      ),
    );
    expect(screen.getByTestId("quest-heatmap-tooltip")).toHaveTextContent(
      "Capture the first objective",
    );

    rerender(
      <div
        data-testid="map-surface"
        onWheel={(event) => {
          mapWheelHandler(event);
          event.preventDefault();
        }}
        onMouseDown={(event) => {
          mapMouseDownHandler(event);
          event.preventDefault();
        }}
        onPointerDown={mapPointerDownHandler}
        onClick={mapClickHandler}
        onContextMenu={(event) => {
          mapContextMenuHandler(event);
          event.preventDefault();
        }}
      >
        <MapHeatmap
          currentMap={currentMap}
          markers={[{ ...marker, questStepId: 2 }]}
          quests={[
            {
              ...quest,
              currentStepId: 2,
              steps: [
                {
                  id: 2,
                  description: "Open the second objective",
                  current: 2,
                  max: 3,
                  isActive: true,
                },
              ],
            } as Quest,
          ]}
        />
        <svg>
          <polygon data-testid="fog-polygon" points="0,0 588,0 588,588" />
        </svg>
      </div>,
    );
    await waitFor(() =>
      expect(screen.getByTestId("quest-heatmap-tooltip")).toHaveTextContent(
        "Open the second objective",
      ),
    );
    expect(screen.getByTestId("quest-heatmap-tooltip")).not.toHaveTextContent(
      "Capture the first objective",
    );

    const tooltip = screen.getByTestId("quest-heatmap-tooltip");
    expect(tooltip).toHaveClass(
      "ysabeau",
      "text-[13px]",
      "leading-[16px]",
      "text-neutral-300",
    );
    expect(tooltip).not.toHaveClass("font-mono", "text-xs");
    expect(screen.getByText("Quest objectives")).toHaveClass(
      "uppercase",
      "leading-none",
      "tracking-[0.14em]",
      "text-neutral-500",
    );
    expect(screen.getByText("2/3")).toHaveClass("text-neutral-400");
    expect(tooltip.style.left).toBe("110px");
    const rasterReadsBeforeHover = getImageData.mock.calls.length;
    fireEvent.mouseMove(screen.getByTestId("fog-polygon"), {
      clientX: 200,
      clientY: 200,
    });
    expect(tooltip.style.left).toBe("110px");
    expect(getImageData).toHaveBeenCalledTimes(rasterReadsBeforeHover);

    vi.useFakeTimers();
    fireEvent.mouseLeave(screen.getByTestId("map-surface"));
    fireEvent.mouseEnter(tooltip);

    // The portal is physically in document.body but remains in the map's React
    // tree. Its interaction events must not reach map handlers, whose wheel,
    // mouse, and context-menu behavior can prevent defaults or start a drag.
    const wheelEvent = new WheelEvent("wheel", {
      bubbles: true,
      cancelable: true,
      deltaY: 120,
    });
    fireEvent(tooltip, wheelEvent);
    fireEvent.mouseDown(tooltip, { button: 0 });
    fireEvent.pointerDown(tooltip);
    fireEvent.click(tooltip);
    fireEvent.contextMenu(tooltip);

    expect(mapWheelHandler).not.toHaveBeenCalled();
    expect(mapMouseDownHandler).not.toHaveBeenCalled();
    expect(mapPointerDownHandler).not.toHaveBeenCalled();
    expect(mapClickHandler).not.toHaveBeenCalled();
    expect(mapContextMenuHandler).not.toHaveBeenCalled();
    expect(wheelEvent.defaultPrevented).toBe(false);

    act(() => vi.advanceTimersByTime(400));
    expect(screen.getByTestId("quest-heatmap-tooltip")).toBeInTheDocument();

    fireEvent.mouseLeave(tooltip);
    act(() => vi.advanceTimersByTime(400));
    expect(
      screen.queryByTestId("quest-heatmap-tooltip"),
    ).not.toBeInTheDocument();
  });

  it("keeps normal heatmaps red, previews in cool blue, and restores red on leave", () => {
    const addColorStops: string[] = [];
    const context = {
      createRadialGradient: () => ({
        addColorStop: (_position: number, color: string) =>
          addColorStops.push(color),
      }),
      clearRect: vi.fn(),
      beginPath: vi.fn(),
      arc: vi.fn(),
      fill: vi.fn(),
      getImageData: (_x: number, _y: number, width: number, height: number) =>
        alphaImageData(width, height),
    };
    vi.spyOn(HTMLCanvasElement.prototype, "getContext").mockImplementation(
      () => context as unknown as CanvasRenderingContext2D,
    );

    const markers = [marker, { ...marker, id: "other", questId: 8, x: 200 }];
    const quests = [quest, { ...quest, id: 8, name: "Other objective" }];
    const redStops = ["rgba(155, 0, 0, 0.5)", "rgba(155, 0, 0, 0)"];
    const { rerender } = render(
      <div>
        <MapHeatmap currentMap={currentMap} markers={markers} quests={quests} />
      </div>,
    );

    expect(addColorStops.length).toBeGreaterThan(0);
    expect(addColorStops.every((color) => redStops.includes(color))).toBe(true);

    addColorStops.length = 0;
    rerender(
      <div>
        <MapHeatmap
          currentMap={currentMap}
          markers={markers}
          quests={quests}
          highlightedQuestId={8}
        />
      </div>,
    );

    expect(addColorStops).toEqual(
      expect.arrayContaining([
        "rgba(155, 0, 0, 0.28)",
        "rgba(155, 0, 0, 0)",
        "rgba(104, 196, 220, 0.72)",
        "rgba(104, 196, 220, 0)",
      ]),
    );
    expect(addColorStops).not.toContain("rgba(185, 28, 28, 0.72)");
    expect(document.querySelector("canvas")?.dataset.highlightedQuestId).toBe(
      "8",
    );

    addColorStops.length = 0;
    rerender(
      <div>
        <MapHeatmap currentMap={currentMap} markers={markers} quests={quests} />
      </div>,
    );

    expect(addColorStops.length).toBeGreaterThan(0);
    expect(addColorStops.every((color) => redStops.includes(color))).toBe(true);
    expect(document.querySelector("canvas")?.dataset.highlightedQuestId).toBe(
      undefined,
    );
  });

  it("reclamps a frozen portal when same-count quest text becomes wider", async () => {
    const getImageData = vi.fn(
      (_x: number, _y: number, width: number, height: number) =>
        alphaImageData(width, height),
    );
    const context = {
      createRadialGradient: () => ({ addColorStop: vi.fn() }),
      clearRect: vi.fn(),
      beginPath: vi.fn(),
      arc: vi.fn(),
      fill: vi.fn(),
      getImageData,
    };
    vi.spyOn(HTMLCanvasElement.prototype, "getContext").mockImplementation(
      () => context as unknown as CanvasRenderingContext2D,
    );
    vi.spyOn(
      HTMLCanvasElement.prototype,
      "getBoundingClientRect",
    ).mockReturnValue({
      left: 0,
      top: 0,
      right: 588,
      bottom: 588,
      width: 588,
      height: 588,
      x: 0,
      y: 0,
      toJSON: () => ({}),
    } as DOMRect);
    vi.spyOn(
      HTMLDivElement.prototype,
      "getBoundingClientRect",
    ).mockImplementation(function (this: HTMLDivElement) {
      const isLongTooltip = this.textContent?.includes("A very long") ?? false;
      return {
        left: 0,
        top: 0,
        right: isLongTooltip ? 450 : 40,
        bottom: 40,
        width: isLongTooltip ? 450 : 40,
        height: 40,
        x: 0,
        y: 0,
        toJSON: () => ({}),
      } as DOMRect;
    });
    const originalInnerWidth = Object.getOwnPropertyDescriptor(
      window,
      "innerWidth",
    );
    Object.defineProperty(window, "innerWidth", {
      configurable: true,
      value: 520,
    });

    try {
      const { rerender } = render(
        <div data-testid="map-surface">
          <MapHeatmap
            currentMap={currentMap}
            markers={[marker]}
            quests={[{ ...quest, name: "Short" }]}
          />
        </div>,
      );
      fireEvent.mouseMove(screen.getByTestId("map-surface"), {
        clientX: 500,
        clientY: 100,
      });
      await waitFor(() =>
        expect(screen.getByTestId("quest-heatmap-tooltip").style.left).toBe(
          "472px",
        ),
      );

      rerender(
        <div data-testid="map-surface">
          <MapHeatmap
            currentMap={currentMap}
            markers={[marker]}
            quests={[{ ...quest, name: "A very long same-count objective" }]}
          />
        </div>,
      );

      await waitFor(() =>
        expect(screen.getByTestId("quest-heatmap-tooltip").style.left).toBe(
          "62px",
        ),
      );
    } finally {
      if (originalInnerWidth) {
        Object.defineProperty(window, "innerWidth", originalInnerWidth);
      }
    }
  });
});
