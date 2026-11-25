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
}

export function useZoneAtlas(
  zone: number | undefined,
  quests: Quest[] | undefined,
  data?: ExplorationPolygonsResult,
) {
  const [fog, setFog] = useState(
    () => localStorage.getItem("btmap.discoveryFog") !== "off",
  );
  const [selected, select] = useState("");
  const version = useSyncExternalStore(
    subscribeQuestStartDiscoveries,
    getQuestStartDiscoveryVersion,
  );
  const summary = useMemo(() => {
    const cells = new Map<string, Point>();
    const names = new Set<string>();
    let questCount = 0;
    function add(x: number, y: number) {
      const size = 16384;
      const point = {
        x: (Math.floor(x / size) + 0.5) * size,
        y: (Math.floor(y / size) + 0.5) * size,
      };
      cells.set(point.x + "/" + point.y, point);
    }
    if (!data?.tomeUnlocked) {
      for (const quest of quests ?? []) {
        if (quest.playerHas || quest.isFinished) continue;
        const starts = quest.markers?.filter(
          (m) => m.zoneId === zone && m.type === "QuestAccept",
        );
        if (!starts?.length || starts.some((m) => !isMarkerHiddenUntilFound(m)))
          continue;
        questCount++;
        starts.forEach((m) => add(m.x, m.y));
      }
      for (const point of data?.missingNamedAreas ?? []) add(point.x, point.y);
      if (!data?.missingNamedAreas)
        for (const poly of data?.polygons ?? []) {
          for (const missing of poly.progress?.missing ?? []) {
            if (missing.type !== "Named") continue;
            names.add(missing.name);
            add(poly.cx, poly.cy);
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
      cells: [...cells.values()],
    };
  }, [zone, quests, data, version]);
  const entries = data?.bestiary ?? [];
  const mob = entries.find((e) => e.name === selected);
  return {
    ...summary,
    fog,
    toggle() {
      localStorage.setItem("btmap.discoveryFog", fog ? "off" : "on");
      setFog(!fog);
    },
    namedMarkers: data?.namedMarkers,
    entries,
    mob,
    select,
    unlocked: !!data?.tomeUnlocked,
    loaded: !!data?.success,
    // A picked creature replaces the discovery mist with its own heatmap.
    habitats: mob?.habitats ?? [],
    points: mob ? [] : fog ? summary.cells : [],
  };
}
export const AtlasContext = createContext<ReturnType<typeof useZoneAtlas>>({
  namedMarkers: undefined,
  cells: [],
  questCount: 0,
  namedCount: 0,
  fog: true,
  toggle() {},
  entries: [],
  mob: undefined,
  select() {},
  unlocked: false,
  loaded: false,
  habitats: [],
  points: [],
});
