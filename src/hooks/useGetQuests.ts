import { useEffect, useState } from "react";
import { getQuests } from "../btui/api/player";
import { usePlayerInfo } from "../btui/components/PlayerInfoProvider";
import { getConLevel } from "../util";
import { useQuery } from "@tanstack/react-query";
import { Quest } from "../models/Quest";

export function useGetQuests() {
  const { playerInfo } = usePlayerInfo();
  const {
    data: quests,
    refetch,
    isFetching,
    isFetched,
  } = useQuery({
    queryKey: [`journal_quests`],
    queryFn: async () => {
      /*
      const data = await getQuests();
      return data.quests;*/

      console.log("useQuery refetch quests");
      return refetchQuests();
    },
    staleTime: 10000,
    enabled: !!playerInfo,
  });
  const [error, setError] = useState<string>("");

  useEffect(() => {
    if (playerInfo) {
      console.log("useEffect refetch quests");
      refetch();
    }
  }, [playerInfo]);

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

  const refetchQuests = async (): Promise<Quest[]> => {
    const data = await getQuests();
    console.log("[Hooks: getQuests] quests refetch", data);
    if (data.error) {
      setError(data.error);
      console.error(data.error);
      return [];
    }
    for (let quest of data.allQuests) {
      if (!quest.position) quest.position = 0;
      if (!quest.minLevel) quest.minLevel = 0;

      if (playerInfo) {
        quest.nameColor = getConLevel(quest.recommendedLevel, playerInfo.level);
        console.log(
          "Quest nameColor",
          quest.nameColor,
          quest.maxLevel,
          playerInfo.level,
        );
      } else {
        console.log("[Hooks: getQuests] No player info");
      }
    }
    data.allQuests.sort((a: Quest, b: Quest) => {
      if (a.position !== b.position) {
        return a.position! - b.position!;
      }
      return a.minLevel! - b.minLevel!;
    });

    return data.allQuests || [];
  };

  /*
  const forceSetQuests = (qqs: Quest[]) => {
    console.log("[Hooks: getQuests] forceSetQuests called");
    cached = qqs;
    setQuests(qqs);
  }*/

  return {
    questsError: error,
    quests,
    refetchQuests: refetch,
    isFetching,
    isFetched,
  };
}
