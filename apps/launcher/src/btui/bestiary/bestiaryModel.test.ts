import { describe, expect, it } from "vitest";
import {
  DEFAULT_FILTERS,
  filterSpecies,
  formatDiscovered,
  formatLevels,
  inLevelBand,
  newlyDiscovered,
  orderZones,
  unknownCount,
  zonePercent,
} from "./bestiaryModel";
import {
  bestiaryCreaturePayload,
  itemSearchPayload,
  readBestiaryCreaturePayload,
  readItemSearchPayload,
} from "./bestiaryLinks";
import { MOCK_BESTIARY } from "./mockBestiary";

const book = MOCK_BESTIARY;
const names = (rows: { name: string }[]) => rows.map((r) => r.name);

describe("bestiary filters", () => {
  it("lists every named species by name by default", () => {
    expect(names(filterSpecies(book, DEFAULT_FILTERS))).toEqual([
      "badger",
      "giant frog",
      "hill cat",
      "wild sow",
    ]);
  });

  it("filters by zone, discovered state and level band", () => {
    expect(names(filterSpecies(book, { ...DEFAULT_FILTERS, zone: 1 }))).toEqual(
      ["hill cat"],
    );
    expect(
      names(filterSpecies(book, { ...DEFAULT_FILTERS, status: "tome" })),
    ).toEqual(["wild sow"]);
    expect(
      names(filterSpecies(book, { ...DEFAULT_FILTERS, status: "discovered" })),
    ).toEqual(["badger", "giant frog", "hill cat"]);
    expect(
      names(filterSpecies(book, { ...DEFAULT_FILTERS, level: "11-20" })),
    ).toEqual(["hill cat"]);
  });

  it("searches names and drops", () => {
    expect(
      names(filterSpecies(book, { ...DEFAULT_FILTERS, search: "FROG" })),
    ).toEqual(["giant frog"]);
    expect(
      names(filterSpecies(book, { ...DEFAULT_FILTERS, search: "claw" })),
    ).toEqual(["badger"]);
  });

  it("sorts by level and by most recent discovery", () => {
    expect(
      names(filterSpecies(book, { ...DEFAULT_FILTERS, sort: "level" })),
    ).toEqual(["wild sow", "badger", "giant frog", "hill cat"]);
    // Dated discoveries first (newest first), then undated ones, then tome-only.
    expect(
      names(filterSpecies(book, { ...DEFAULT_FILTERS, sort: "recent" })),
    ).toEqual(["giant frog", "badger", "hill cat", "wild sow"]);
  });

  it("lists no named rows when only undiscovered creatures are asked for", () => {
    expect(
      filterSpecies(book, { ...DEFAULT_FILTERS, status: "unknown" }),
    ).toEqual([]);
  });

  it("level-less species only match any level", () => {
    const named = { ...book.species[0], minLevel: 0, maxLevel: 0 };
    expect(inLevelBand(named, "any")).toBe(true);
    expect(inLevelBand(named, "1-10")).toBe(false);
  });
});

describe("unknown creatures", () => {
  it("counts what is neither dug up nor revealed, per zone or overall", () => {
    expect(unknownCount(book, DEFAULT_FILTERS)).toBe(11 + 0 + 16);
    expect(unknownCount(book, { ...DEFAULT_FILTERS, zone: 4 })).toBe(11);
    expect(unknownCount(book, { ...DEFAULT_FILTERS, zone: 0 })).toBe(0);
  });

  it("hides the count when a filter needs names or levels", () => {
    expect(unknownCount(book, { ...DEFAULT_FILTERS, search: "rat" })).toBe(0);
    expect(unknownCount(book, { ...DEFAULT_FILTERS, level: "1-10" })).toBe(0);
    expect(
      unknownCount(book, { ...DEFAULT_FILTERS, status: "discovered" }),
    ).toBe(0);
  });
});

describe("zones", () => {
  it("puts the current zone first, then the rest by name", () => {
    expect(orderZones(book).map((z) => z.name)).toEqual([
      "West Downs",
      "Camelot Hills",
      "Salisbury Plains",
    ]);
  });

  it("measures progress by species dug up", () => {
    expect(zonePercent(book.zones[0])).toBe(21);
    expect(zonePercent({ ...book.zones[0], total: 0 })).toBe(0);
  });
});

describe("formatting", () => {
  const now = new Date(2026, 10, 26, 12);

  it("words the discovery date", () => {
    expect(formatDiscovered(null, now)).toBe("Discovered");
    expect(formatDiscovered(new Date(2026, 10, 26, 1).toISOString(), now)).toBe(
      "Discovered today",
    );
    expect(
      formatDiscovered(new Date(2026, 10, 25, 23).toISOString(), now),
    ).toBe("Discovered yesterday");
    expect(formatDiscovered(new Date(2026, 10, 20).toISOString(), now)).toBe(
      "Discovered 6 days ago",
    );
    expect(formatDiscovered(new Date(2026, 8, 3).toISOString(), now)).toBe(
      "Discovered 3 Sep 2026",
    );
  });

  it("words level ranges", () => {
    expect(formatLevels(4, 4)).toBe("Level 4");
    expect(formatLevels(2, 9)).toBe("Levels 2–9");
    expect(formatLevels(0, 0)).toBe("");
  });

  it("spots species dug up since the last load", () => {
    const before = {
      ...book,
      species: book.species.filter((s) => s.name !== "giant frog"),
    };
    expect(newlyDiscovered(before, book)).toEqual(["giant frog"]);
    expect(newlyDiscovered(undefined, book)).toEqual([]);
    expect(newlyDiscovered(book, book)).toEqual([]);
  });
});

describe("links to other windows", () => {
  it("round-trips the map creature payload", () => {
    const payload = bestiaryCreaturePayload({ zoneId: 4, name: "badger" });
    expect(readBestiaryCreaturePayload(payload)).toEqual({
      zoneId: 4,
      name: "badger",
    });
    expect(readBestiaryCreaturePayload({ sharedQuestId: 3 })).toBeNull();
    expect(
      readBestiaryCreaturePayload({ bestiaryCreature: { zoneId: "x" } }),
    ).toBeNull();
  });

  it("round-trips the item search payload", () => {
    expect(readItemSearchPayload(itemSearchPayload("frog leg"))).toBe(
      "frog leg",
    );
    expect(readItemSearchPayload({ itemSearch: "  " })).toBeNull();
    expect(readItemSearchPayload(null)).toBeNull();
  });
});
