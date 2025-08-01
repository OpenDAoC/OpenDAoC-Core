import { useState } from 'react';
import { getPlayerInfo, PlayerInfo } from '../btui/api/player';
import { useQuery } from '@tanstack/react-query';

 

//const key = `player_info`

export function usePlayerInfo() {

  const [overridePlayerInfo, setOverridePlayerInfo] = useState<PlayerInfo | undefined>(undefined);

  const { data: playerInfo, refetch: refetchPlayerInfo , } = useQuery(
    [`player_info`],
    async() => {
      if (overridePlayerInfo) {
        return overridePlayerInfo;
      }
      const response = await getPlayerInfo();
      return response;
    },
    {
      enabled: true,
      staleTime: 120000
    });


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
    refetchPlayerInfo
  }

}