import { useEffect, useState } from "react";
import { getPlayerInfo, PlayerInfo } from "../btui/api/player";
import { useQuery, useQueryClient } from "@tanstack/react-query";
import { useNavigate } from "react-router-dom";
import { getBTToken } from "../auth/token";

//const key = `player_info`

export enum AuthStatus {
  NotChecked = 0,
  Valid = 1,
  InValid = 2,
}
export function useDeprecPlayerInfo() {
  const queryClient = useQueryClient();
  const navigate = useNavigate();
  const [hasToken, setHasToken] = useState(false);
  const [authStatus, setAuthStatus] = useState(AuthStatus.NotChecked);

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
      if (!token) {
        console.log("[AUTH] no token found, invalid authstatus");
        setAuthStatus(AuthStatus.InValid);
        const errorInfo: PlayerInfo = {
          isValid: false,
          error: "No token found",
          realm: 0,
          level: 0,
          craftSkill: "BasicCraft",
          craftSkills: [],
          regionName: "",
          zoneName: "",
          zoneId: -1,
          craftSkillValue: 0,
          thidParticipationEffort: 0,
          thidParticipationNextTick: 0,
          inRvr: false,
          currentGameLoopTime: 0,
          allCharactersInfo: [],
          classId: 0,
          className: "",
        };
        return errorInfo;
      }
      console.log("[usePlayerInfo]");
      const response = await getPlayerInfo();

      console.log("hmm got playerinfo..?");
      return response;
    },

    enabled: true,
    //reduce stale time to make sure we get most update to date info on player may move this into rust
    staleTime: 1,
  });

  useEffect(() => {
    if (!playerInfo) return;

    if (playerInfo.error === "No token found") {
      // setAuthStatus(AuthStatus.NotChecked);
      //return;
    }
    console.log("[AUTH] playerInfoo", playerInfo);
    console.log(
      "[AUTH] authStatus changed to ",
      playerInfo?.isValid || playerInfo.zoneName
        ? AuthStatus.Valid
        : AuthStatus.InValid,
    );
    setAuthStatus(
      playerInfo?.isValid || playerInfo.zoneName
        ? AuthStatus.Valid
        : AuthStatus.InValid,
    );
  }, [playerInfo]);

  async function setPlayerInfo(newInfo: PlayerInfo) {
    queryClient.setQueryData(["player_info"], (old: PlayerInfo | undefined) => {
      if (!old) return newInfo;
      return newInfo;
    });
  }

  /*
  useEffect(() => {
    console.log("playerInfoRedirect: playerInfo changed!", playerInfo);
    if ((playerInfo && playerInfo.isValid === false) || !playerInfo) {
      console.log("playerInfoRedirect: Navigating to login from " + window.location.pathname);
      navigate("/?redirect=" + window.location.pathname);
    }
  }, [playerInfo, navigate]);*/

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

    authStatus,
  };
}
