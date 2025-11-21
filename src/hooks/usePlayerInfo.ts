import { useEffect, useState } from "react";
import { getPlayerInfo, PlayerInfo } from "../btui/api/player";
import { useQuery, useQueryClient } from "@tanstack/react-query";
import { useNavigate } from "react-router-dom";
import { getBTToken } from "../main";

//const key = `player_info`

export function usePlayerInfo() {
    const queryClient = useQueryClient();
    const navigate = useNavigate();
    const [hasToken, setHasToken] = useState(false);

    useEffect(() => {
        const checkToken = async () => {
            const token = await getBTToken();
            setHasToken(!!token);
        };
        checkToken();
    }, []);

    const { data: playerInfo, refetch: refetchPlayerInfo } = useQuery({
        queryKey: [`player_info`],
        queryFn: async () => {
            /*
      console.log("jzone useQuery", overridePlayerInfo?.zoneName)
      if (overridePlayerInfo) {
        return overridePlayerInfo;
      }*/
        const token = await getBTToken();
        console.log("Using ma token", token);
            const response = await getPlayerInfo();

            return response;
        },

        enabled: hasToken,
        //reduce stale time to make sure we get most update to date info on player may move this into rust
        staleTime: 30000,
    });

    async function setPlayerInfo(newInfo: PlayerInfo) {
        queryClient.setQueryData(["player_info"], (old: PlayerInfo | undefined) => {
            if (!old) return newInfo;
            return newInfo;
        });
    }

    useEffect(() => {
      console.log("playerInfo changed!", playerInfo);
        if (playerInfo && playerInfo.isValid === false) {
            navigate("/");
        }
    }, [playerInfo, navigate]);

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
