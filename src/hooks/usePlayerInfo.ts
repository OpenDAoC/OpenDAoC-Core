import { useState } from "react";
import { getPlayerInfo, PlayerInfo } from "../btui/api/player";
import { useQuery } from "@tanstack/react-query";

//const key = `player_info`

export function usePlayerInfo() {
    const [overridePlayerInfo, setOverridePlayerInfo] = useState<PlayerInfo>({
        level: 10,
        realm: 3,
        craftSkill: "Weaponcrafting",
        craftSkillValue: 0,
        craftSkills: [],
        error: "",
        zoneId: 0,
        thidParticipationEffort: 0,
        thidParticipationNextTick: 0,
        inRvr: false,
        currentGameLoopTime: 0,
    });

    const { data: playerInfo, refetch: refetchPlayerInfo } = useQuery(
        [`player_info`],
        async () => {
            if (overridePlayerInfo) {
                return overridePlayerInfo;
            }
            const response = await getPlayerInfo();

            return response;
        },
        {
            enabled: true,
            //reduce stale time to make sure we get most update to date info on player may move this into rust
            staleTime: 30000,
        },
    );

    async function setPlayerInfo(playerInfo: PlayerInfo) {
        setOverridePlayerInfo(playerInfo);
        refetchPlayerInfo();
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
