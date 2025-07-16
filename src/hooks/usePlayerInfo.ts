import { useEffect, useState } from 'react';
import { getPlayerInfo, PlayerInfo } from '../btui/api/player';

 

//const key = `player_info`

export function usePlayerInfo() {

  const [playerInfo, setPlayerInfo] = useState<PlayerInfo | undefined>(undefined);

  useEffect(() => {
    refetch();
  }, []);
  const refetch = async () => {
    const response = await getPlayerInfo();
    console.log("usePlayerInfo refetch", response);
    if (response.error) {
      setPlayerInfo(undefined);
    } else {
      setPlayerInfo(response);
    }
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
    refetchPlayerInfo: refetch
  }

}