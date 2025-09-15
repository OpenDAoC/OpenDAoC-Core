//import { useEffect, useState } from "react";
import { getPlayerInfo, PlayerInfo } from "../btui/api/player";
import { useQuery, useQueryClient } from "@tanstack/react-query";

//const key = `player_info`

export function usePlayerInfo() {
    const queryClient = useQueryClient();

    const { data: playerInfo, refetch: refetchPlayerInfo } = useQuery({
        queryKey: [`player_info`],
        queryFn: async () => {
            /*
      console.log("jzone useQuery", overridePlayerInfo?.zoneName)
      if (overridePlayerInfo) {
        return overridePlayerInfo;
      }*/
            const response = await getPlayerInfo();

            return response;
        },

        enabled: true,
        //reduce stale time to make sure we get most update to date info on player may move this into rust
        staleTime: 30000,
    });

    async function setPlayerInfo(newInfo: PlayerInfo) {
        queryClient.setQueryData(["player_info"], (old: PlayerInfo | undefined) => {
            if (!old) return newInfo;
            return newInfo;
        });
    }
    /*
const { error, data: info, refetch } = useQuery(
  [key],
  async() => {
    const response = await getPlayerInfo();
    if (response.error) {
      
    }
    return response;
  },
  {
    staleTime: 10000
  });*/

    return {
        playerInfoError: "",
        setPlayerInfo,
        playerInfo,
        refetchPlayerInfo,
    };
}
