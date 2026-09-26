import {
  useCallback,
  useEffect,
  useMemo,
  useState,
  useSyncExternalStore,
} from "react";
import { getQuestCatalog, getQuests } from "../btui/api/player";
import { usePlayerInfo } from "../btui/components/PlayerInfoProvider";
import { useCharacterChange } from "../btui/hooks/useCharacterChange";
import {
  applyAbandonedQuests,
  getAbandonedQuestsVersion,
  reconcileAbandonedQuests,
  subscribeAbandonedQuests,
} from "../btui/abandonedQuests";
import { getConLevel } from "../util";
import { useQuery, useQueryClient } from "@tanstack/react-query";
import { Quest, QuestProgressUpdate } from "../models/Quest";

export function applyQuestProgressUpdate(
  quests: Quest[] | undefined,
  update: QuestProgressUpdate,
): Quest[] | undefined {
  if (!quests) return quests;

  let questFound = false;
  const updatedQuests = quests.map((quest) => {
    if (quest.id !== update.questId) return quest;

    questFound = true;
    const stepUpdates = new Map(
      (update.steps ?? []).map((step) => [step.stepId, step]),
    );

    return {
      ...quest,
      currentStepId: update.currentStepId,
      isComplete: update.isComplete,
      description: update.description ?? quest.description,
      // Full replacement, not a delta - an empty array is meaningful (this
      // quest currently has no markers) and must not be merged with the old
      // set, which would leave the previous step's cloud on the map.
      markers: update.markers ?? [],
      markersAreAuthoritative: true,
      steps: quest.steps.map((step) => {
        const updatedStep = stepUpdates.get(step.id);
        if (!updatedStep) return step;

        return {
          ...step,
          description:
            updatedStep.stepDisplayText ??
            updatedStep.stepText ??
            step.description,
          current: updatedStep.current,
          max: updatedStep.max,
          isActive: updatedStep.isActive,
          goalGroup: updatedStep.goalGroup ?? step.goalGroup,
          // An OR'd alternative is complete the moment a sibling is done, with
          // its own counter still short, so the server flag wins outright.
          // current >= max only stands in for ungrouped steps on payloads that
          // predate the flag.
          isComplete:
            updatedStep.isComplete ??
            (!(updatedStep.goalGroup ?? step.goalGroup ?? 0) &&
              updatedStep.current >= updatedStep.max),
        };
      }),
    };
  });

  return questFound ? updatedQuests : quests;
}

export function useGetQuests() {
  const { playerInfo } = usePlayerInfo();
  const queryClient = useQueryClient();
  const {
    data: playerQuests,
    refetch: refetchPlayerQuests,
    isFetching: isFetchingPlayerQuests,
    isFetched: isFetchedPlayerQuests,
  } = useQuery({
    queryKey: [`player_quests`, playerInfo?.name],
    queryFn: async () => {
      const data = await getQuests();
      return normaliseQuests(data);
    },
    staleTime: 10000,
    // playerInfo exists (with isValid: false) the moment the initial
    // player-info REST call resolves, well before the character has actually
    // finished logging in server-side - fetching then can return an empty
    // quest list that then sits fresh (within staleTime) with nothing to
    // prompt another attempt. Progress ticks used to force a full refetch on
    // every tick, which papered over this race by refreshing again moments
    // later; now that ticks apply lightweight deltas instead, the fetch has
    // to wait for a real login before it's worth making.
    enabled: !!playerInfo?.isValid,
  });
  const {
    data: catalogQuests,
    refetch: refetchQuestCatalog,
    isFetching: isFetchingQuestCatalog,
    isFetched: isFetchedQuestCatalog,
  } = useQuery({
    queryKey: [
      `quest_catalog`,
      playerInfo?.name,
      playerInfo?.realm,
      playerInfo?.level,
    ],
    queryFn: async () => {
      const data = await getQuestCatalog();
      return normaliseQuests(data);
    },
    staleTime: 10 * 60 * 1000,
    refetchOnWindowFocus: false,
    enabled: !!playerInfo?.isValid,
  });

  // playerInfo.isValid can lag or hold over from the previous character
  // across a character switch, so it isn't a reliable "safe to fetch" signal
  // for that transition, and the query keys above can end up unchanged too
  // (e.g. switching back to a character with the same name/realm/level).
  // ClientState reaching 4 is reliable - it fires on every login, including
  // switches - so force both refetches there instead of trusting the query
  // keys alone to notice the character changed.
  useCharacterChange(() => {
    void refetchPlayerQuests();
    void refetchQuestCatalog();
  });

  const [error, setError] = useState<string>("");

  // The server can keep reporting an abandoned quest as held for a while, so
  // overlay anything that has been abandoned on top of the fetched list and
  // drop the overlay again as soon as fresh data confirms the abandon.
  const abandonedQuestsVersion = useSyncExternalStore(
    subscribeAbandonedQuests,
    getAbandonedQuestsVersion,
  );

  useEffect(() => {
    if (playerQuests) {
      reconcileAbandonedQuests(playerQuests);
    }
  }, [playerQuests]);
  //   const refetchQuests = async (): Promise<Quest[]> => {
  //     const data = await getQuests();
  //     console.log("[Hooks: getQuests] quests refetch", data);
  //     if (data.error) {
  //       setError(data.error);
  //       console.error(data.error);
  //       return [];
  //     }
  //     for (let quest of data.allQuests) {
  //       if (!quest.position) quest.position = 0;
  //       if (!quest.minLevel) quest.minLevel = 0;

  //       if (playerInfo) {

  //         let con = getConLevel(quest.maxLevel - 1, playerInfo.level)
  //         if (con >= 3) {
  //           quest.nameColor = "daoc-purple";
  //         }
  //     }}}, [playerInfo]);

  const normaliseQuests = (data: any): Quest[] => {
    if (data.error) {
      setError(data.error);
      console.error(data.error);
      return [];
    }
    const quests = data.quests || [];
    for (let quest of quests) {
      if (!quest.position) quest.position = 0;
      if (!quest.minLevel) quest.minLevel = 0;

      if (playerInfo) {
        quest.nameColor = getConLevel(quest.recommendedLevel, playerInfo.level);
      } else {
        console.log("[Hooks: getQuests] No player info");
      }
    }
    quests.sort((a: Quest, b: Quest) => {
      if (a.position !== b.position) {
        return a.position! - b.position!;
      }
      return a.minLevel! - b.minLevel!;
    });

    return quests;
  };

  const quests = useMemo(() => {
    const merged = new Map<number, Quest>();
    for (const quest of catalogQuests ?? []) merged.set(quest.id, quest);
    for (const quest of playerQuests ?? []) merged.set(quest.id, quest);
    const combined = Array.from(merged.values()).sort((a, b) => {
      if ((a.position ?? 0) !== (b.position ?? 0)) {
        return (a.position ?? 0) - (b.position ?? 0);
      }
      return (a.minLevel ?? 0) - (b.minLevel ?? 0);
    });
    return applyAbandonedQuests(combined);
  }, [catalogQuests, playerQuests, abandonedQuestsVersion]);

  const refetchQuests = async () => {
    // The displayed list is a merge of the player's journal and the available
    // catalog. Acceptance moves a quest from one source to the other, so refresh
    // both together whenever the server reports a structural quest change.
    const [playerResult] = await Promise.all([
      refetchPlayerQuests(),
      refetchQuestCatalog(),
    ]);
    return playerResult.data ?? [];
  };

  const updateQuestProgress = useCallback(
    (update: QuestProgressUpdate) => {
      if (!playerInfo?.name) return;

      queryClient.setQueryData<Quest[]>(
        ["player_quests", playerInfo.name],
        (quests) => applyQuestProgressUpdate(quests, update),
      );
    },
    [playerInfo?.name, queryClient],
  );

  /*
  const forceSetQuests = (qqs: Quest[]) => {
    console.log("[Hooks: getQuests] forceSetQuests called");
    cached = qqs;
    setQuests(qqs);
  }*/

  return {
    questsError: error,
    quests,
    refetchQuests,
    refetchPlayerQuests,
    updateQuestProgress,
    isFetching: isFetchingPlayerQuests || isFetchingQuestCatalog,
    isFetched: isFetchedPlayerQuests && isFetchedQuestCatalog,
  };
}
