import { describe, expect, it } from "vitest";
import type { MapZone } from "../../models/MapZone";
import type { MapMarker } from "../../models/Quest";
import { MapMarkerType } from "../components/MapMarker";
import { applyLivePlayerCoordinates } from "./livePlayerMarker";

const zone = {
  ZoneID: 15,
  ZoneName: "Hadrian's Wall",
  OffsetX: 73,
  OffsetY: 35,
  IsFrontiers: true,
} as MapZone;
const player = {
  id: "player",
  name: "Player",
  type: MapMarkerType.MainPlayer,
  zoneId: 15,
  x: 1,
  y: 2,
} as MapMarker;

describe("applyLivePlayerCoordinates", () => {
  it("converts live region coordinates to frontier zone coordinates", () => {
    const [result] = applyLivePlayerCoordinates([player], [zone], {
      heading: 3273,
      x: 642204,
      y: 307192.28125,
      z: 2946.125,
    });

    expect(result).toMatchObject({
      heading: 3273,
      x: 44188,
      y: 20472.28125,
      z: 2946.125,
    });
  });

  it("keeps the server marker while its zone is stale", () => {
    const [result] = applyLivePlayerCoordinates([player], [zone], {
      heading: 3273,
      x: 10,
      y: 20,
      z: 30,
    });

    expect(result).toBe(player);
  });
});
