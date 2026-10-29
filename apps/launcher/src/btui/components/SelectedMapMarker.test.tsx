import { fireEvent, render, screen } from "@testing-library/react";
import { describe, expect, it, vi } from "vitest";
import { MapMarkerType } from "./MapMarker";
import SelectedMapMarker from "./SelectedMapMarker";

const marker = {
  id: "location",
  name: "NPC",
  type: MapMarkerType.SharedLocation,
  zoneId: 201,
  x: 100,
  y: 200,
};

describe("location marker details", () => {
  it("labels tome NPCs and lets the player clear their location", () => {
    const onClearLocation = vi.fn();
    const tomeMarker = { ...marker, metadata: { tomeZoneId: 200 } };
    render(
      <SelectedMapMarker
        mapMarker={tomeMarker}
        onClearLocation={onClearLocation}
      />,
    );
    expect(screen.getByText("Tome reward NPC")).toBeInTheDocument();
    expect(screen.queryByText("Shared chat location")).not.toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: "Clear location" }));
    expect(onClearLocation).toHaveBeenCalledWith(tomeMarker);
  });

  it("also lets the player clear shared chat locations", () => {
    const onClearLocation = vi.fn();
    render(
      <SelectedMapMarker
        mapMarker={marker}
        onClearLocation={onClearLocation}
      />,
    );
    fireEvent.click(screen.getByRole("button", { name: "Clear location" }));
    expect(onClearLocation).toHaveBeenCalledWith(marker);
  });

  it("does not offer to clear gravestones", () => {
    render(
      <SelectedMapMarker
        mapMarker={{ ...marker, type: MapMarkerType.Gravestone }}
        onClearLocation={vi.fn()}
      />,
    );
    expect(
      screen.queryByRole("button", { name: "Clear location" }),
    ).not.toBeInTheDocument();
  });
});
