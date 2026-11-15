import {
  useCallback,
  useEffect,
  useLayoutEffect,
  useMemo,
  useRef,
  useState,
} from "react";
import { Quest, MapMarker } from "../../models/Quest";
import { QuestCategory } from "../journal";
import { MapZone } from "../../models/MapZone";
import { getQuestMapMarkers } from "../api/player";
import { MapMarkerType } from "../components/MapMarker";
import { getConLevel, isValidZoneId } from "../../util";
import { isAreaTaskQuest } from "../questState";
import { useCharacterChange } from "../hooks/useCharacterChange";
import { isQuestAbandoned } from "../abandonedQuests";
import {
  discoverQuestStarts,
  loadQuestStartDiscoveries,
} from "./questMarkerDiscovery";

interface UseQuestLogicProps {
  quests: Quest[] | undefined;
  isFetched?: boolean;
  onlyShowMyQuests: boolean;
  playerInfo: any;
  playerMarker: MapMarker | undefined;
  realmXZones: MapZone[];
  currentMapZoneId?: number;
  setOverrideMapZone: (zone: MapZone | undefined) => void;
}

// Toggled heatmaps outlive the map window. A companion window is destroyed
// when the player closes it (the in-game CEF window is only hidden), so the
// toggles are kept per character in localStorage and read back on reopen.
const HEATMAP_STORAGE_PREFIX = "btuiMapHeatmaps:";

export const getHeatmapStorageKey = (playerName?: string) => {
  const normalized =
    typeof playerName === "string" ? playerName.trim().toLowerCase() : "";
  return normalized
    ? `${HEATMAP_STORAGE_PREFIX}${encodeURIComponent(normalized)}`
    : null;
};

const readStoredHeatmapQuestIds = (key: string | null): number[] => {
  if (!key) return [];
  try {
    const parsed = JSON.parse(localStorage.getItem(key) ?? "[]");
    return Array.isArray(parsed)
      ? parsed.filter((id): id is number => Number.isInteger(id))
      : [];
  } catch {
    return [];
  }
};

const writeStoredHeatmapQuestIds = (key: string, questIds: number[]) => {
  try {
    if (questIds.length) localStorage.setItem(key, JSON.stringify(questIds));
    else localStorage.removeItem(key);
  } catch {
    // Best effort: the toggles just won't survive a window close.
  }
};

interface QuestMarkerSourceVersion {
  signature: string;
  version: number;
  generation: number;
  authoritative: boolean;
  requestStarted: boolean;
  failed: boolean;
}

// A marker response has no server revision. Tie it to the exact quest state
// that requested it, so an older response cannot replace a newer live update.
export class QuestMarkerRequestTracker {
  private nextVersion = 0;
  private generation = 0;
  private versions = new Map<number, QuestMarkerSourceVersion>();
  private scope: string | undefined;
  private hasScope = false;

  private createSource(
    signature: string,
    authoritative: boolean,
  ): QuestMarkerSourceVersion {
    return {
      signature,
      version: ++this.nextVersion,
      generation: this.generation,
      authoritative,
      requestStarted: false,
      failed: false,
    };
  }

  // Quest ids are only unique within a character. The map stays mounted across
  // character swaps, so rejecting an old login generation must happen before a
  // delayed response can write its markers into the new character's cache.
  setScope(scope: string | undefined) {
    if (this.hasScope && this.scope === scope) return;
    this.scope = scope;
    this.hasScope = true;
    this.invalidateLoginScope();
  }

  // ClientState == 4 fires for every login, including same-name relogins. It
  // is authoritative even while playerInfo is still reporting the old player.
  invalidateLoginScope() {
    this.generation++;
    this.versions.clear();
  }

  observe(questId: number, signature: string, authoritative: boolean) {
    const existing = this.versions.get(questId);
    if (
      existing &&
      existing.signature === signature &&
      existing.authoritative === authoritative
    ) {
      return existing;
    }

    const source = this.createSource(signature, authoritative);
    this.versions.set(questId, source);
    return source;
  }

  advance(questId: number, signature: string, authoritative: boolean) {
    let current = this.observe(questId, signature, authoritative);
    // A retry needs a distinct version: a late success from the failed attempt
    // must not be accepted after the player toggles/selects the quest again.
    if (current.failed) {
      current = this.createSource(signature, authoritative);
      this.versions.set(questId, current);
    }
    if (current.authoritative || current.requestStarted) {
      return {
        generation: current.generation,
        version: current.version,
        shouldFetch: false,
      };
    }

    current.requestStarted = true;
    return {
      generation: current.generation,
      version: current.version,
      shouldFetch: true,
    };
  }

  isCurrentFetch(questId: number, generation: number, version: number) {
    const current = this.versions.get(questId);
    return (
      !!current &&
      current.generation === generation &&
      current.version === version &&
      !current.authoritative &&
      current.requestStarted
    );
  }

  failFetch(questId: number, generation: number, version: number) {
    if (!this.isCurrentFetch(questId, generation, version)) return false;

    const current = this.versions.get(questId)!;
    current.requestStarted = false;
    current.failed = true;
    return true;
  }
}

export const useQuestLogic = ({
  quests,
  isFetched = false,
  onlyShowMyQuests,
  playerInfo,
  playerMarker,
  realmXZones,
  currentMapZoneId,
  setOverrideMapZone,
}: UseQuestLogicProps) => {
  const [selectedQuestId, setSelectedQuestId] = useState<number>(-1);
  const [selectedQuestSnapshot, setSelectedQuestSnapshot] = useState<
    Quest | undefined
  >(undefined);
  const [questMarkersByQuestId, setQuestMarkersByQuestId] = useState<
    Record<number, MapMarker[]>
  >({});
  const heatmapStorageKey = getHeatmapStorageKey(playerInfo?.name);
  const [heatmapQuestIds, setHeatmapQuestIds] = useState<number[]>(() =>
    readStoredHeatmapQuestIds(heatmapStorageKey),
  );
  // The character the current toggles belong to. It is adjusted during render,
  // not in an effect, so no commit ever pairs one character's toggles with
  // another's storage key. Until a character is known nothing is written: a
  // window opening before playerInfo arrives must not wipe the stored set.
  const [heatmapOwnerKey, setHeatmapOwnerKey] = useState(heatmapStorageKey);
  if (heatmapStorageKey && heatmapStorageKey !== heatmapOwnerKey) {
    const stored = readStoredHeatmapQuestIds(heatmapStorageKey);
    // Toggles made before the character was known join that character's set;
    // a swap to another character replaces them with that character's own.
    setHeatmapQuestIds((prev) =>
      heatmapOwnerKey
        ? stored
        : [...stored, ...prev.filter((id) => !stored.includes(id))],
    );
    setHeatmapOwnerKey(heatmapStorageKey);
  }
  useEffect(() => {
    if (heatmapOwnerKey)
      writeStoredHeatmapQuestIds(heatmapOwnerKey, heatmapQuestIds);
  }, [heatmapQuestIds, heatmapOwnerKey]);
  // Previewing is deliberately separate from selected/toggled state: list
  // hover must neither navigate the map nor change a player's enabled clouds.
  const [hoveredQuestId, setHoveredQuestId] = useState<number | undefined>();
  const [selectedMarker, setSelectedMarker] = useState<MapMarker | undefined>(
    undefined,
  );
  const [showAllQuests, setShowAllQuests] = useState(false);

  // The catalog carries every quest start in the realm, so the map only draws
  // the ones this character has found. This fires on every position tick, but
  // the scan itself drops the ticks where the player has barely moved.
  useEffect(() => {
    loadQuestStartDiscoveries(playerInfo?.name);

    const playerPosition =
      playerMarker &&
      Number.isFinite(playerMarker.x) &&
      Number.isFinite(playerMarker.y)
        ? {
            zoneId: playerMarker.zoneId,
            x: playerMarker.x,
            y: playerMarker.y,
          }
        : undefined;

    discoverQuestStarts(quests, playerPosition);
  }, [
    quests,
    playerInfo?.name,
    playerMarker?.zoneId,
    playerMarker?.x,
    playerMarker?.y,
  ]);

  const isQuestInZone = (quest: Quest, zoneId?: number) => {
    if (!isValidZoneId(zoneId)) {
      return false;
    }

    if (quest.zoneId === zoneId) {
      return true;
    }

    return quest.markers.some(
      (marker) =>
        marker.type === MapMarkerType.QuestAccept && marker.zoneId === zoneId,
    );
  };

  const getQuestZoneId = (quest: Quest) =>
    quest.markers.find((marker) => marker.zoneId != null)?.zoneId ??
    quest.zoneId;

  const getQuestZoneName = (quest: Quest) => {
    const resolvedZoneId = getQuestZoneId(quest);

    if (resolvedZoneId != null) {
      return (
        realmXZones.find((zone) => zone.ZoneID === resolvedZoneId)?.ZoneName ??
        quest.zone
      );
    }

    return quest.zone;
  };

  const visibleQuests = useMemo(() => {
    if (!quests) {
      return [];
    }

    const playerLevel = playerInfo?.level ?? 0;
    const playerZoneId = playerInfo?.zoneId;
    const currentQuests: Quest[] = [];
    const currentZoneQuests: Quest[] = [];
    const otherQuests: Quest[] = [];
    const addedQuestIds = new Set<number>();

    const addQuest = (target: Quest[], quest: Quest) => {
      if (addedQuestIds.has(quest.id)) {
        return;
      }

      addedQuestIds.add(quest.id);
      target.push({ ...quest });
    };

    for (const quest of quests) {
      const cleanedQuest = { ...quest };
      cleanedQuest.name = cleanedQuest.name.replace("Introduction to ", "");
      cleanedQuest.steps = cleanedQuest.steps.map((step) => ({
        ...step,
        description: step.description.replace("Quest Goal: ", ""),
      }));

      const isCurrentQuest =
        !!cleanedQuest.playerHas && !cleanedQuest.isFinished;
      if (isCurrentQuest) {
        addQuest(currentQuests, cleanedQuest);
        continue;
      }

      if (onlyShowMyQuests) {
        continue;
      }

      if (cleanedQuest.category === "Mob Tasks") {
        continue;
      }

      if (!showAllQuests && cleanedQuest.category !== "Epic") {
        // Hide grey quests based on proper con color calculation
        if (
          getConLevel(cleanedQuest.recommendedLevel, playerLevel) ===
          "daoc-gray"
        ) {
          continue;
        }
      }

      if (isQuestInZone(cleanedQuest, playerZoneId)) {
        addQuest(currentZoneQuests, cleanedQuest);
      } else {
        addQuest(otherQuests, cleanedQuest);
      }
    }

    return [...currentQuests, ...currentZoneQuests, ...otherQuests];
  }, [
    onlyShowMyQuests,
    showAllQuests,
    playerInfo?.level,
    playerInfo?.zoneId,
    quests,
  ]);

  const questCategories = useMemo(() => {
    // Unacquired area tasks ("skull" quests) are found via their map marker, so
    // keep those out of the list. Once acquired, list them with current quests
    // so BTMap can display their live step progress.
    const listedQuests = visibleQuests.filter(
      (quest) => !isAreaTaskQuest(quest) || !!quest.playerHas,
    );

    const activeQuests = listedQuests.filter(
      (quest) => !!quest.playerHas && !quest.isFinished,
    );
    const epicQuests = listedQuests.filter(
      (quest) =>
        !(quest.playerHas && !quest.isFinished) && quest.category === "Epic",
    );
    const currentZoneQuests = listedQuests.filter(
      (quest) =>
        !(quest.playerHas && !quest.isFinished) &&
        quest.category !== "Epic" &&
        isQuestInZone(quest, playerInfo?.zoneId),
    );
    const otherQuests = listedQuests.filter(
      (quest) =>
        !(quest.playerHas && !quest.isFinished) &&
        quest.category !== "Epic" &&
        !isQuestInZone(quest, playerInfo?.zoneId),
    );

    const newCategories: QuestCategory[] = [];

    if (activeQuests.length > 0) {
      // Current quests span the whole realm, so they are grouped by zone with
      // the zone the player is standing in first. The resolved name is written
      // back so the panel can label each group without re-resolving it.
      const playerZoneId = playerInfo?.zoneId;
      const zoneRankByQuestId = new Map<number, number>();
      const zonedActiveQuests = activeQuests.map((quest) => {
        const zone = getQuestZoneName(quest) ?? quest.zone;
        // An unresolved zone can't be grouped with anything, so it goes last.
        zoneRankByQuestId.set(
          quest.id,
          !zone ? 2 : getQuestZoneId(quest) === playerZoneId ? 0 : 1,
        );

        return { ...quest, zone };
      });
      zonedActiveQuests.sort(
        (a, b) =>
          Number(!!b.isTimeTrial) - Number(!!a.isTimeTrial) ||
          (zoneRankByQuestId.get(a.id) ?? 1) -
            (zoneRankByQuestId.get(b.id) ?? 1) ||
          (a.zone ?? "").localeCompare(b.zone ?? ""),
      );

      newCategories.push({
        name: "Current Quests",
        quests: zonedActiveQuests,
      });
    }

    if (epicQuests.length > 0) {
      newCategories.push({
        name: "Epic",
        quests: epicQuests,
      });
    }

    if (currentZoneQuests.length > 0) {
      newCategories.push({
        name: playerInfo?.zoneName
          ? `${playerInfo.zoneName} | Current Zone`
          : "Current Zone",
        quests: currentZoneQuests,
      });
    }

    if (otherQuests.length > 0) {
      const otherQuestCategories = new Map<string, Quest[]>();

      for (const quest of otherQuests) {
        const zoneName = getQuestZoneName(quest) || "Other Quests";
        const existing = otherQuestCategories.get(zoneName);

        if (existing) {
          existing.push(quest);
          continue;
        }

        otherQuestCategories.set(zoneName, [quest]);
      }

      // A quest can resolve to the player's zone by name while its accept
      // marker sits elsewhere, so that group never joins the Current Zone
      // category - lift it to the front instead of leaving it in quest order.
      const playerZoneName = playerInfo?.zoneName;
      const orderedZoneNames = [...otherQuestCategories.keys()].sort(
        (a, b) => Number(b === playerZoneName) - Number(a === playerZoneName),
      );

      for (const name of orderedZoneNames) {
        newCategories.push({
          name,
          quests: otherQuestCategories.get(name) ?? [],
        });
      }
    }

    return newCategories;
  }, [playerInfo?.zoneId, playerInfo?.zoneName, realmXZones, visibleQuests]);

  const selectedQuest: Quest | undefined = useMemo(() => {
    if (selectedQuestId < 0) {
      return undefined;
    }

    return (
      quests?.find((a) => a.id === selectedQuestId) ?? selectedQuestSnapshot
    );
  }, [quests, selectedQuestId, selectedQuestSnapshot]);

  useEffect(() => {
    if (selectedQuestId < 0 || !quests) {
      return;
    }

    const freshSelectedQuest = quests.find(
      (quest) => quest.id === selectedQuestId,
    );
    if (freshSelectedQuest) {
      setSelectedQuestSnapshot(freshSelectedQuest);
    }
  }, [quests, selectedQuestId]);

  // Markers are needed for the quest being read in the detail view and for
  // every quest whose heatmap is toggled on, so they're cached per quest id.
  const questIdsNeedingMarkers = useMemo(() => {
    const ids = new Set<number>();
    if (selectedQuestId > 0) {
      ids.add(selectedQuestId);
    }
    for (const questId of heatmapQuestIds) {
      if (questId > 0) {
        ids.add(questId);
      }
    }
    if (hoveredQuestId && hoveredQuestId > 0) {
      ids.add(hoveredQuestId);
    }
    return [...ids];
  }, [heatmapQuestIds, hoveredQuestId, selectedQuestId]);

  // Markers describe the objectives of the step a quest is on, so a cached set
  // is only good until the player advances that quest. A live progress update
  // also makes its markers authoritative, including a meaningful empty array.
  const getQuestMarkerSourceSignature = (quest: Quest | undefined) => {
    if (!quest) return "missing";

    const stepsSignature = quest.steps
      .map(
        (step) =>
          `${step.id}:${step.current}/${step.max}:${step.isComplete ? 1 : 0}:${step.isActive ? 1 : 0}`,
      )
      .join("|");
    const markersSignature = (quest.markers ?? [])
      .map(
        (marker) =>
          `${marker.id}:${marker.questStepId ?? ""}:${marker.zoneId ?? ""}:${marker.x ?? ""}:${marker.y ?? ""}:${marker.type ?? ""}`,
      )
      .join("|");

    return `${quest.currentStepId}#${stepsSignature}#${quest.markersAreAuthoritative ? "live" : "cached"}#${markersSignature}`;
  };

  const markerRequestTrackerRef = useRef(new QuestMarkerRequestTracker());
  const characterScope = playerInfo?.name ?? "";
  const renderedCharacterScopeRef = useRef(characterScope);
  // Invalidate in render as well as clearing cache in the layout effect below:
  // a delayed promise cannot win in the narrow window before effects flush.
  if (renderedCharacterScopeRef.current !== characterScope) {
    renderedCharacterScopeRef.current = characterScope;
    markerRequestTrackerRef.current.setScope(characterScope);
  }
  const [
    pendingMarkerRequestVersionByQuestId,
    setPendingMarkerRequestVersionByQuestId,
  ] = useState<Record<number, number | undefined>>({});
  // A login can retain every query value by identity, so a separate epoch
  // guarantees the marker effect starts replacement requests for same-name
  // relogins after its synchronous tracker invalidation.
  const [loginGeneration, setLoginGeneration] = useState(0);

  // This is a layout effect so old-character markers never survive to a paint
  // while the permanently-mounted map receives a character-change signal.
  const clearCharacterMarkerState = () => {
    setQuestMarkersByQuestId({});
    setPendingMarkerRequestVersionByQuestId({});
  };

  // ClientState is the authoritative login transition. Invalidate synchronously
  // in its listener so a same-name relogin cannot accept an old promise while
  // playerInfo and the new quest query are still catching up.
  useCharacterChange(() => {
    markerRequestTrackerRef.current.invalidateLoginScope();
    clearCharacterMarkerState();
    setLoginGeneration((generation) => generation + 1);
  });

  useLayoutEffect(() => {
    markerRequestTrackerRef.current.setScope(characterScope);
    clearCharacterMarkerState();
  }, [characterScope]);

  useEffect(() => {
    // Observe all quest updates, not only currently selected/toggled quests:
    // a response that resolves after a quest was hidden must still be stale if
    // that quest received a newer progress or marker replacement in between.
    for (const quest of quests ?? []) {
      markerRequestTrackerRef.current.observe(
        quest.id,
        getQuestMarkerSourceSignature(quest),
        quest.markersAreAuthoritative === true,
      );
    }

    for (const questId of questIdsNeedingMarkers) {
      const quest = quests?.find((candidate) => candidate.id === questId);
      const authoritative = quest?.markersAreAuthoritative === true;
      const { generation, version, shouldFetch } =
        markerRequestTrackerRef.current.advance(
          questId,
          getQuestMarkerSourceSignature(quest),
          authoritative,
        );

      if (!shouldFetch) {
        // A live empty marker replacement must immediately suppress any old
        // fetched cloud, and it invalidates an older response by version.
        setPendingMarkerRequestVersionByQuestId((previous) => {
          if (previous[questId] === undefined) return previous;
          const next = { ...previous };
          delete next[questId];
          return next;
        });
        continue;
      }

      setPendingMarkerRequestVersionByQuestId((previous) => ({
        ...previous,
        [questId]: version,
      }));
      getQuestMapMarkers(questId)
        .then((data) => {
          if (
            !markerRequestTrackerRef.current.isCurrentFetch(
              questId,
              generation,
              version,
            )
          ) {
            return;
          }
          setQuestMarkersByQuestId((previous) => ({
            ...previous,
            [questId]: data?.markers ?? [],
          }));
          setPendingMarkerRequestVersionByQuestId((previous) => {
            if (previous[questId] !== version) return previous;
            const next = { ...previous };
            delete next[questId];
            return next;
          });
        })
        .catch((error) => {
          if (
            !markerRequestTrackerRef.current.failFetch(
              questId,
              generation,
              version,
            )
          ) {
            return;
          }
          console.error("[Map] Error fetching quest markers", error);
          setQuestMarkersByQuestId((previous) => ({
            ...previous,
            [questId]: [],
          }));
          setPendingMarkerRequestVersionByQuestId((previous) => {
            if (previous[questId] !== version) return previous;
            const next = { ...previous };
            delete next[questId];
            return next;
          });
        });
    }
  }, [characterScope, loginGeneration, questIdsNeedingMarkers, quests]);

  const questMapMarkers = useMemo(
    () =>
      selectedQuestId > 0 ? (questMarkersByQuestId[selectedQuestId] ?? []) : [],
    [questMarkersByQuestId, selectedQuestId],
  );

  // Only follow a quest's markers to their zone once per selection, otherwise a
  // heatmap toggle finishing its fetch would yank the map back.
  const navigatedQuestIdRef = useRef<number | null>(null);

  useEffect(() => {
    if (!isFetched || selectedQuestId <= 0 || !selectedQuestSnapshot) {
      return;
    }

    if (quests?.some((quest) => quest.id === selectedQuestId)) {
      return;
    }

    // A completed epic is removed from the refreshed journal. Do not keep
    // showing the old selected snapshot and its finish button after that
    // authoritative removal.
    setSelectedQuestId(-1);
    setSelectedQuestSnapshot(undefined);
    setSelectedMarker(undefined);
    setOverrideMapZone(undefined);
  }, [
    isFetched,
    quests,
    selectedQuestId,
    selectedQuestSnapshot,
    setOverrideMapZone,
  ]);

  useEffect(() => {
    if (selectedQuestId <= 0) {
      return;
    }
    if (navigatedQuestIdRef.current === selectedQuestId) {
      return;
    }

    const marker = questMapMarkers[0];
    if (!marker) {
      return;
    }

    navigatedQuestIdRef.current = selectedQuestId;
    setOverrideMapZone(realmXZones.find((a) => a.ZoneID === marker.zoneId));
  }, [questMapMarkers, realmXZones, selectedQuestId, setOverrideMapZone]);

  const getHeatmapMarkersForQuest = (questId: number) => {
    const quest = quests?.find((candidate) => candidate.id === questId);
    const questScopedMarkers = (quest?.markers ?? []).filter(
      (marker) => marker.type === MapMarkerType.QuestStepGoal,
    );
    if (quest?.markersAreAuthoritative || questScopedMarkers.length > 0) {
      // QuestProgressUpdated replaces markers wholesale. In particular, an
      // empty live set means this quest currently has no red zone.
      return questScopedMarkers.map((marker) => ({ ...marker, questId }));
    }

    // Hide an old fetched cloud while the current quest state is being
    // resolved instead of briefly drawing a previous objective's heatmap.
    if (pendingMarkerRequestVersionByQuestId[questId] !== undefined) {
      return [];
    }

    return (questMarkersByQuestId[questId] ?? []).map((marker) => ({
      ...marker,
      questId,
    }));
  };

  const displayedHeatmapQuestIds = useMemo(
    () =>
      hoveredQuestId && !heatmapQuestIds.includes(hoveredQuestId)
        ? [...heatmapQuestIds, hoveredQuestId]
        : heatmapQuestIds,
    [heatmapQuestIds, hoveredQuestId],
  );

  const displayedQuestGoalMarkers = useMemo(
    () =>
      displayedHeatmapQuestIds
        .flatMap((questId) => getHeatmapMarkersForQuest(questId))
        .filter((marker) => marker.zoneId === currentMapZoneId),
    [
      currentMapZoneId,
      displayedHeatmapQuestIds,
      pendingMarkerRequestVersionByQuestId,
      questMarkersByQuestId,
      quests,
    ],
  );

  const singleTargetQuestMarkers = useMemo(() => {
    const countsByGoal = new Map<string, number>();
    for (const marker of displayedQuestGoalMarkers) {
      const key = `${marker.questId ?? ""}:${marker.questStepId ?? marker.id}`;
      countsByGoal.set(key, (countsByGoal.get(key) ?? 0) + 1);
    }

    return displayedQuestGoalMarkers.filter((marker) => {
      const key = `${marker.questId ?? ""}:${marker.questStepId ?? marker.id}`;
      return countsByGoal.get(key) === 1;
    });
  }, [displayedQuestGoalMarkers]);

  const heatmapMarkers = useMemo(() => {
    const countsByGoal = new Map<string, number>();
    for (const marker of displayedQuestGoalMarkers) {
      const key = `${marker.questId ?? ""}:${marker.questStepId ?? marker.id}`;
      countsByGoal.set(key, (countsByGoal.get(key) ?? 0) + 1);
    }

    return displayedQuestGoalMarkers.filter((marker) => {
      const key = `${marker.questId ?? ""}:${marker.questStepId ?? marker.id}`;
      return (countsByGoal.get(key) ?? 0) > 1;
    });
  }, [displayedQuestGoalMarkers]);

  // Avoid styling changes for a quest with no objective cloud on this map;
  // hovering an out-of-zone row is visually a no-op.
  const hoveredHeatmapQuestId = useMemo(
    () =>
      hoveredQuestId &&
      currentMapZoneId != null &&
      getHeatmapMarkersForQuest(hoveredQuestId).some(
        (marker) => marker.zoneId === currentMapZoneId,
      )
        ? hoveredQuestId
        : undefined,
    [
      currentMapZoneId,
      hoveredQuestId,
      pendingMarkerRequestVersionByQuestId,
      questMarkersByQuestId,
      quests,
    ],
  );

  const heatmapQuests = useMemo(
    () =>
      displayedHeatmapQuestIds.flatMap((questId) => {
        const quest = quests?.find((candidate) => candidate.id === questId);
        return quest ? [quest] : [];
      }),
    [displayedHeatmapQuestIds, quests],
  );

  // A finished or abandoned quest drops its heatmap. playerHas alone is not
  // trusted: a region port can briefly leave a held quest out of the player's
  // journal, so the merged list shows its catalog copy (epics especially, as
  // the catalog always lists them). Quests missing from the list entirely are
  // left alone, since that only means the lists haven't loaded yet.
  useEffect(() => {
    if (!quests?.length || heatmapQuestIds.length === 0) {
      return;
    }

    setHeatmapQuestIds((prev) => {
      const next = prev.filter((questId) => {
        const quest = quests.find((a) => a.id === questId);
        return !quest || (!quest.isFinished && !isQuestAbandoned(questId));
      });
      return next.length === prev.length ? prev : next;
    });
  }, [heatmapQuestIds, quests]);

  const toggleQuestHeatmap = (quest: Quest) => {
    setHeatmapQuestIds((prev) =>
      prev.includes(quest.id)
        ? prev.filter((questId) => questId !== quest.id)
        : [...prev, quest.id],
    );
  };

  const clearQuestHeatmaps = () => {
    setHeatmapQuestIds([]);
  };

  const previewQuestHeatmap = useCallback((quest: Quest | undefined) => {
    setHoveredQuestId(quest?.id);
  }, []);

  const onSelectQuest = (quest: Quest) => {
    setSelectedMarker(undefined);
    navigatedQuestIdRef.current = null;
    setSelectedQuestId(quest.id);
    setSelectedQuestSnapshot(quest);
    if (quest.markers?.length > 0) {
      const playerZoneData = realmXZones.find(
        (a) => a.ZoneID === playerInfo?.zoneId,
      );
      if (quest.markers.some((a) => a.zoneId === playerZoneData?.ZoneID)) {
        setOverrideMapZone(playerZoneData);
      } else {
        const map = realmXZones.find(
          (a) => a.ZoneID === quest.markers[0].zoneId,
        );
        if (map) {
          setOverrideMapZone(map);
        }
      }
    }
  };

  const handleQuestBack = () => {
    setSelectedQuestId(-1);
    setSelectedQuestSnapshot(undefined);
    setSelectedMarker(undefined);
    navigatedQuestIdRef.current = null;
    setOverrideMapZone(undefined);
  };

  return {
    selectedQuestId,
    setSelectedQuestId,
    questMapMarkers,
    singleTargetQuestMarkers,
    heatmapMarkers,
    heatmapQuests,
    heatmapQuestIds,
    hoveredHeatmapQuestId,
    previewQuestHeatmap,
    toggleQuestHeatmap,
    clearQuestHeatmaps,
    selectedMarker,
    setSelectedMarker,
    visibleQuests,
    questCategories,
    selectedQuest,
    onSelectQuest,
    handleQuestBack,
    showAllQuests,
    setShowAllQuests,
  };
};
