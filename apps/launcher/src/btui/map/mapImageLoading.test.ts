import { describe, expect, it } from "vitest";
import { MapZone } from "../../models/MapZone";
import {
  addMapImagePrefetchLinks,
  getAdjacentZoneMapUrls,
  getZoneMapUrl,
} from "./mapImageLoading";

const zone = (ZoneID: number): MapZone => ({
  ZoneID,
  ZoneName: `Zone ${ZoneID}`,
  Realm: 1,
  OffsetX: 0,
  OffsetY: 0,
  RegionID: 1,
});

describe("map image loading", () => {
  it("returns only unique directly connected zone maps", () => {
    expect(
      getAdjacentZoneMapUrls({
        north: [zone(2)],
        south: [zone(3)],
        west: [zone(2)],
        east: [],
      }),
    ).toEqual([getZoneMapUrl(2), getZoneMapUrl(3)]);
  });

  it("adds low-priority image hints without duplicating them", () => {
    const targetDocument = document.implementation.createHTMLDocument();
    const urls = [getZoneMapUrl(2), getZoneMapUrl(3)];

    addMapImagePrefetchLinks(urls, targetDocument);
    addMapImagePrefetchLinks(urls, targetDocument);

    const links = Array.from(
      targetDocument.head.querySelectorAll<HTMLLinkElement>(
        'link[rel="prefetch"][as="image"]',
      ),
    );
    expect(links).toHaveLength(2);
    expect(links.map((link) => link.href)).toEqual(urls);
    expect(
      links.every((link) => link.getAttribute("fetchpriority") === "low"),
    ).toBe(true);
  });
});
