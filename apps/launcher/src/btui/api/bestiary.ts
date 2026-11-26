import { httpGet } from "../../http/http";

/** A habitat cell centre (zone units) and how many of the species spawn there. */
export interface BestiaryHabitat {
  x: number;
  y: number;
  count: number;
}

export interface BestiaryHome {
  zoneId: number;
  minLevel: number;
  maxLevel: number;
  spawns: number;
}

export interface BestiarySpecies {
  name: string;
  /** Dug up by this character; otherwise only revealed by a zone Tome. */
  discovered: boolean;
  /** ISO 8601 UTC; null for discoveries made before dates were kept. */
  discoveredAt: string | null;
  minLevel: number;
  maxLevel: number;
  homes: BestiaryHome[];
  drops: string[];
}

export interface BestiaryZone {
  id: number;
  name: string;
  realm: number;
  width: number;
  height: number;
  dungeon: boolean;
  /** The account holds this zone's Tome: every species here is named. */
  tome: boolean;
  total: number;
  /** Species of this zone the character dug up. */
  discovered: number;
  /** Species of this zone that are named (dug up or revealed by the tome). */
  known: number;
}

export interface BestiaryBook {
  currentZoneId: number | null;
  discovered: number;
  zones: BestiaryZone[];
  species: BestiarySpecies[];
}

export interface BestiaryResult {
  success: boolean;
  error?: string;
  data?: BestiaryBook;
}

export const getBestiary = async (): Promise<BestiaryResult> =>
  await httpGet("bestiary");

/** Where a species lives in one zone (GET /bestiary/habitats). */
export interface BestiaryHabitats {
  zoneId: number;
  habitats: BestiaryHabitat[];
}

export interface BestiaryHabitatsResult {
  success: boolean;
  error?: string;
  data?: BestiaryHabitats[];
}

/** Only for a species the character dug up: a Tome names a species but never shows where it lives. */
export const getBestiaryHabitats = async (
  name: string,
): Promise<BestiaryHabitatsResult> =>
  await httpGet(`bestiary/habitats?name=${encodeURIComponent(name)}`);
