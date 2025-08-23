import { useEffect, useState } from "react";
import { getQuests } from "../btui/api/player";
import { usePlayerInfo } from "./usePlayerInfo";
import { getConLevel } from "../util";
import { useQuery } from "@tanstack/react-query";
import { Quest } from "../models/Quest";

export function useGetQuests() {
    const key = `journal_quests`;
    const { data: quests, refetch } = useQuery({
        queryKey: [key],
        queryFn: async () => {
            /*
      const data = await getQuests();
      return data.quests;*/

            return refetchQuests();
        },
        staleTime: 10000,
    });

    const [error, setError] = useState<string>("");

    const { playerInfo } = usePlayerInfo();

    useEffect(() => {
        if (playerInfo) {
            refetch();
        }
    }, [playerInfo]);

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
                let con = getConLevel(quest.maxLevel - 1, playerInfo.level);
                if (con >= 3) {
                    quest.nameColor = "daoc-purple";
                } else if (con === 2) {
                    quest.nameColor = "daoc-red";
                } else if (con === 1) {
                    quest.nameColor = "daoc-orange";
                } else if (con === 0) {
                    quest.nameColor = "daoc-yellow";
                } else if (con === -1) {
                    quest.nameColor = "daoc-blue";
                } else if (con === -2) {
                    quest.nameColor = "daoc-green";
                } else {
                    quest.nameColor = "daoc-gray";
                }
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
    };
}
