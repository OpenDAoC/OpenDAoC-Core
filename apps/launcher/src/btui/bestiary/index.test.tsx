import {
  act,
  fireEvent,
  render,
  screen,
  waitFor,
  within,
} from "@testing-library/react";
import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { MessageType } from "../../websockets/MessageType";
import type { BestiaryBook } from "../api/bestiary";
import { MOCK_BESTIARY, mockHabitats } from "./mockBestiary";

const hoisted = vi.hoisted(() => ({
  get: vi.fn(),
  habitats: vi.fn(),
  openWindow: vi.fn(),
  message: undefined as undefined | ((event: any) => void),
}));

vi.mock("../components/BTUIWindow", () => ({
  default: ({ children }: { children: React.ReactNode }) => (
    <div>{children}</div>
  ),
}));
vi.mock("../../http/http", async (importOriginal) => ({
  ...(await importOriginal<typeof import("../../http/http")>()),
  httpGet: hoisted.get,
  isBTUIRuntime: true,
}));
vi.mock("../api/bestiary", async (importOriginal) => ({
  ...(await importOriginal<typeof import("../api/bestiary")>()),
  getBestiaryHabitats: hoisted.habitats,
}));
vi.mock("../../hooks/useListen", () => ({
  useListen: (_key: string, callback: (event: any) => void) => {
    hoisted.message = callback;
  },
}));
vi.mock("../../websockets/handlers/OpenWindowHandler", () => ({
  openWindow: hoisted.openWindow,
}));
vi.mock("../map/useZoneMapImage", () => ({
  useZoneMapImage: () => undefined,
}));

import BestiaryWindow from "./index";

const withoutFrog: BestiaryBook = {
  ...MOCK_BESTIARY,
  discovered: 3,
  species: MOCK_BESTIARY.species.filter((s) => s.name !== "giant frog"),
};

function renderWindow() {
  const client = new QueryClient({
    defaultOptions: { queries: { retry: false } },
  });
  return render(
    <QueryClientProvider client={client}>
      <BestiaryWindow />
    </QueryClientProvider>,
  );
}

const speciesNames = () =>
  screen
    .getAllByTestId("bestiary-species")
    .map((row) => row.getAttribute("data-name"));

beforeEach(() => {
  hoisted.get.mockReset();
  hoisted.habitats.mockReset();
  hoisted.habitats.mockImplementation(async (name: string) => {
    const data = mockHabitats(name);
    return data
      ? { success: true, data }
      : { success: false, error: "Dig one up to see where it lives." };
  });
  hoisted.openWindow.mockReset();
  HTMLCanvasElement.prototype.getContext = vi.fn(() => null) as any;
});

describe("Bestiary window", () => {
  it("loads GET /bestiary and lists species, zones and the first entry", async () => {
    hoisted.get.mockResolvedValue({ success: true, data: MOCK_BESTIARY });
    renderWindow();

    await waitFor(() => expect(speciesNames()).toHaveLength(4));
    expect(hoisted.get).toHaveBeenCalledWith("bestiary");
    expect(screen.getByTestId("bestiary-total")).toHaveTextContent(
      "4 creatures discovered",
    );
    expect(screen.getByTestId("bestiary-zone-4")).toHaveTextContent("3/14");
    expect(screen.getByTestId("bestiary-zone-4")).toHaveTextContent(
      "You are here",
    );
    expect(screen.getByTestId("bestiary-zone-0")).toHaveTextContent("Tome");
    expect(screen.getByTestId("bestiary-unknown-count")).toHaveTextContent(
      "27 undiscovered creatures in these zones",
    );

    const detail = screen.getByTestId("bestiary-detail");
    expect(detail).toHaveTextContent("badger");
    expect(detail).toHaveTextContent("Levels 2–9");
    expect(detail).toHaveTextContent("Discovered 3 days ago");
    expect(within(detail).getAllByTestId("bestiary-home")).toHaveLength(2);
  });

  it("draws undiscovered creatures of one zone as silhouettes without names", async () => {
    hoisted.get.mockResolvedValue({ success: true, data: MOCK_BESTIARY });
    renderWindow();
    await waitFor(() => screen.getByTestId("bestiary-zone-4"));

    fireEvent.click(screen.getByTestId("bestiary-zone-4"));

    expect(speciesNames()).toEqual(["badger", "giant frog", "hill cat"]);
    const silhouettes = screen.getAllByTestId("bestiary-silhouette");
    expect(silhouettes).toHaveLength(11);
    expect(silhouettes[0]).toHaveTextContent("");

    fireEvent.click(silhouettes[2]);
    expect(screen.getByTestId("bestiary-detail")).toHaveTextContent(
      "Something in West Downs still eludes you",
    );
  });

  it("names a tome-revealed species as revealed, not discovered", async () => {
    hoisted.get.mockResolvedValue({ success: true, data: MOCK_BESTIARY });
    renderWindow();
    await waitFor(() => expect(speciesNames()).toHaveLength(4));

    fireEvent.click(
      screen
        .getAllByTestId("bestiary-species")
        .find((row) => row.getAttribute("data-name") === "wild sow")!,
    );
    expect(screen.getByTestId("bestiary-detail")).toHaveTextContent(
      "Revealed by the Tome of Camelot Hills",
    );
    // A tome names it but does not show where it lives.
    expect(screen.getByTestId("bestiary-unlocated")).toHaveTextContent(
      "Dig one up to see where it lives.",
    );
    expect(screen.queryByText("Show on map")).toBeNull();
    expect(screen.queryByTestId("habitat-preview")).toBeNull();
    expect(hoisted.habitats).not.toHaveBeenCalledWith("wild sow");
  });

  it("fetches where a dug species lives only when it is picked", async () => {
    hoisted.get.mockResolvedValue({ success: true, data: MOCK_BESTIARY });
    renderWindow();
    await waitFor(() => screen.getByTestId("habitat-preview"));
    const picked =
      screen.getByTestId("bestiary-detail").firstElementChild!.textContent!;
    await waitFor(() => expect(hoisted.habitats).toHaveBeenCalledWith(picked));
    expect(hoisted.habitats).toHaveBeenCalledTimes(1);
  });

  it("links drops to the item database and habitats to the map", async () => {
    hoisted.get.mockResolvedValue({ success: true, data: MOCK_BESTIARY });
    renderWindow();
    await waitFor(() => screen.getAllByTestId("bestiary-drop"));

    fireEvent.click(screen.getByText("Clouded Badger Claw"));
    expect(hoisted.openWindow).toHaveBeenCalledWith(
      { WindowName: "Items" },
      { itemSearch: "Clouded Badger Claw" },
      { forceShow: true },
    );

    fireEvent.click(screen.getByText("Camelot Hills", { selector: "div" }));
    fireEvent.click(screen.getByText("Show on map"));
    expect(hoisted.openWindow).toHaveBeenLastCalledWith(
      { WindowName: "Map" },
      { bestiaryCreature: { zoneId: 0, name: "badger" } },
      { forceShow: true },
    );
  });

  it("refetches on the server's dig push and selects the new species", async () => {
    hoisted.get.mockResolvedValueOnce({ success: true, data: withoutFrog });
    renderWindow();
    await waitFor(() => expect(speciesNames()).toHaveLength(3));

    hoisted.get.mockResolvedValueOnce({ success: true, data: MOCK_BESTIARY });
    act(() => {
      hoisted.message!({
        payload: {
          Type: MessageType.RefetchExplorationPolygons,
          Data: { zoneId: 4 },
        },
      });
    });

    await waitFor(() => expect(speciesNames()).toHaveLength(4));
    expect(hoisted.get).toHaveBeenCalledTimes(2);
    const frog = screen
      .getAllByTestId("bestiary-species")
      .find((row) => row.getAttribute("data-name") === "giant frog")!;
    expect(frog).toHaveTextContent("New");
    expect(screen.getByTestId("bestiary-detail")).toHaveTextContent(
      "giant frog",
    );
    expect(screen.getByTestId("bestiary-total")).toHaveTextContent(
      "4 creatures discovered",
    );
  });

  it("ignores unrelated pushes", async () => {
    hoisted.get.mockResolvedValue({ success: true, data: MOCK_BESTIARY });
    renderWindow();
    await waitFor(() => expect(speciesNames()).toHaveLength(4));

    act(() => {
      hoisted.message!({ payload: { Type: MessageType.RefetchQuests } });
    });
    expect(hoisted.get).toHaveBeenCalledTimes(1);
  });

  it("explains an empty bestiary", async () => {
    hoisted.get.mockResolvedValue({
      success: true,
      data: { currentZoneId: null, discovered: 0, zones: [], species: [] },
    });
    renderWindow();
    await waitFor(() =>
      expect(screen.getByText(/Your bestiary is empty/)).toBeInTheDocument(),
    );
  });

  it("shows the server's error", async () => {
    hoisted.get.mockResolvedValue({
      success: false,
      error: "This character has no bestiary.",
    });
    renderWindow();
    await waitFor(() =>
      expect(
        screen.getByText("This character has no bestiary."),
      ).toBeInTheDocument(),
    );
  });
});
