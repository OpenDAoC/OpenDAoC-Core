import type {
  BestiaryBook,
  BestiaryHabitat,
  BestiaryHabitats,
  BestiaryHome,
  BestiarySpecies,
} from "../api/bestiary";

type MockBook = Omit<BestiaryBook, "species"> & {
  species: (Omit<BestiarySpecies, "homes"> & {
    homes: (BestiaryHome & { habitats: BestiaryHabitat[] })[];
  })[];
};

const spots = (...cells: [number, number, number][]) =>
  cells.map(([x, y, count]) => ({ x, y, count }));

const MOCK: MockBook = {
  currentZoneId: 4,
  discovered: 4,
  zones: [
    {
      id: 4,
      name: "West Downs",
      realm: 1,
      width: 65536,
      height: 65536,
      dungeon: false,
      tome: false,
      total: 14,
      discovered: 3,
      known: 3,
    },
    {
      id: 0,
      name: "Camelot Hills",
      realm: 1,
      width: 65536,
      height: 65536,
      dungeon: false,
      tome: true,
      total: 9,
      discovered: 1,
      known: 9,
    },
    {
      id: 1,
      name: "Salisbury Plains",
      realm: 1,
      width: 65536,
      height: 65536,
      dungeon: false,
      tome: false,
      total: 17,
      discovered: 1,
      known: 1,
    },
  ],
  species: [
    {
      name: "badger",
      discovered: true,
      discoveredAt: new Date(Date.now() - 3 * 864e5).toISOString(),
      minLevel: 2,
      maxLevel: 9,
      homes: [
        {
          zoneId: 4,
          minLevel: 6,
          maxLevel: 9,
          spawns: 11,
          habitats: spots(
            [18432, 26624, 4],
            [22528, 26624, 3],
            [22528, 30720, 2],
            [43008, 47104, 2],
          ),
        },
        {
          zoneId: 0,
          minLevel: 2,
          maxLevel: 4,
          spawns: 6,
          habitats: spots([30720, 14336, 3], [34816, 14336, 3]),
        },
      ],
      drops: ["badger pelt", "Clouded Badger Claw"],
    },
    {
      name: "giant frog",
      discovered: true,
      discoveredAt: new Date().toISOString(),
      minLevel: 8,
      maxLevel: 10,
      homes: [
        {
          zoneId: 4,
          minLevel: 8,
          maxLevel: 10,
          spawns: 7,
          habitats: spots([51200, 38912, 5], [55296, 38912, 2]),
        },
      ],
      drops: ["frog leg"],
    },
    {
      name: "hill cat",
      discovered: true,
      discoveredAt: null,
      minLevel: 11,
      maxLevel: 13,
      homes: [
        {
          zoneId: 4,
          minLevel: 11,
          maxLevel: 12,
          spawns: 5,
          habitats: spots([10240, 55296, 5]),
        },
        {
          zoneId: 1,
          minLevel: 12,
          maxLevel: 13,
          spawns: 4,
          habitats: spots([26624, 10240, 4]),
        },
      ],
      drops: [],
    },
    {
      name: "wild sow",
      discovered: false,
      discoveredAt: null,
      minLevel: 1,
      maxLevel: 3,
      homes: [
        {
          zoneId: 0,
          minLevel: 1,
          maxLevel: 3,
          spawns: 9,
          // Only dug species carry where they live.
          habitats: [],
        },
      ],
      drops: ["sow hide"],
    },
  ],
};

/** Browser-preview data (?mock=1), shaped like GET /bestiary. */
export const MOCK_BESTIARY: BestiaryBook = MOCK;

/** Shaped like GET /bestiary/habitats: only species dug up have them. */
export function mockHabitats(name: string): BestiaryHabitats[] | undefined {
  const species = MOCK.species.find((s) => s.name === name);
  if (!species?.discovered) return undefined;
  return species.homes.map((h) => ({ zoneId: h.zoneId, habitats: h.habitats }));
}
