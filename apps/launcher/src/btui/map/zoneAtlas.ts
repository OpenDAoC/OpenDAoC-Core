import { createContext, useMemo, useState, useSyncExternalStore } from "react";
import { Quest } from "../../models/Quest";
import { ExplorationPolygonsResult } from "./exploration";
import {
  getQuestStartDiscoveryVersion,
  isMarkerHiddenUntilFound,
  subscribeQuestStartDiscoveries,
} from "./questMarkerDiscovery";

type Point = { x: number; y: number };
/** A habitat cell centre (zone units) and how many of the species spawn there. */
export type HabitatSpot = Point & { count?: number };
export interface BestiaryEntry {
  name: string;
  habitats: HabitatSpot[];
  drops: string[];
  /** False when only the zone's Tome names it: where it lives shows once one is dug up. */
  located?: boolean;
}

export function useZoneAtlas(
  zone: number | undefined,
  quests: Quest[] | undefined,
  data?: ExplorationPolygonsResult,
) {
  const [selected, select] = useState("");
  const version = useSyncExternalStore(
    subscribeQuestStartDiscoveries,
    getQuestStartDiscoveryVersion,
  );
  const summary = useMemo(() => {
    const names = new Set<string>();
    let questCount = 0;
    if (!data?.tomeUnlocked) {
      for (const quest of quests ?? []) {
        if (quest.playerHas || quest.isFinished) continue;
        const starts = quest.markers?.filter(
          (m) => m.zoneId === zone && m.type === "QuestAccept",
        );
        if (!starts?.length || starts.some((m) => !isMarkerHiddenUntilFound(m)))
          continue;
        questCount++;
      }
      if (!data?.missingNamedAreas)
        for (const poly of data?.polygons ?? []) {
          for (const missing of poly.progress?.missing ?? []) {
            if (missing.type !== "Named") continue;
            names.add(missing.name);
          }
        }
    }
    return {
      questCount,
      namedCount: data?.tomeUnlocked
        ? 0
        : data?.tome
          ? data.tome.max - data.tome.current
          : names.size,
    };
  }, [zone, quests, data, version]);
  const entries = data?.bestiary ?? [];
  const mob = entries.find((e) => e.name === selected);
  return {
    ...summary,
    namedMarkers: data?.namedMarkers,
    entries,
    mob,
    select,
    unlocked: !!data?.tomeUnlocked,
    loaded: !!data?.success,
    habitats: mob?.habitats ?? [],
  };
}
export const AtlasContext = createContext<ReturnType<typeof useZoneAtlas>>({
  namedMarkers: undefined,
  questCount: 0,
  namedCount: 0,
  entries: [],
  mob: undefined,
  select() {},
  unlocked: false,
  loaded: false,
  habitats: [],
});
