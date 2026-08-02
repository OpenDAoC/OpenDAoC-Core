import {
  useCallback,
  useEffect,
  useMemo,
  useState,
  useSyncExternalStore,
} from "react";
import { getQuestCatalog, getQuests } from "../btui/api/player";
import { usePlayerInfo } from "../btui/components/PlayerInfoProvider";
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
          isComplete:
            updatedStep.isComplete ?? updatedStep.current >= updatedStep.max,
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
    enabled: !!playerInfo,
  });
  const {
    data: catalogQuests,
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
    enabled: !!playerInfo,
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
    const result = await refetchPlayerQuests();
    return result.data ?? [];
  };

  const updateQuestProgress = useCallback(
    (update: QuestProgressUpdate) => {
      if (!playerInfo?.name) return;

      const queryKey = ["player_quests", playerInfo.name];
      const previousQuest = queryClient
        .getQueryData<Quest[]>(queryKey)
        ?.find((quest) => quest.id === update.questId);

      queryClient.setQueryData<Quest[]>(queryKey, (quests) =>
        applyQuestProgressUpdate(quests, update),
      );

      // QuestProgressUpdated never carries marker data - the server relies on
      // the client re-fetching quests/get to pick up the newly active step's
      // goal markers - so trigger that whenever the active step actually
      // changes, not on every minor progress tick within the same step.
      if (
        previousQuest &&
        previousQuest.currentStepId !== update.currentStepId
      ) {
        void refetchPlayerQuests();
      }
    },
    [playerInfo?.name, queryClient, refetchPlayerQuests],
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
