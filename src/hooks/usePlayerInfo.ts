import { useEffect, useState } from 'react';
import { getPlayerInfo, PlayerInfo } from '../btui/api/player';
import { listen } from '@tauri-apps/api/event';
import { MessageType } from '../websockets/MessageType';



//const key = `player_info`

export function usePlayerInfo() {

  const [playerInfo, setPlayerInfo] = useState<PlayerInfo | undefined>(undefined);

  useEffect(() => {
    refetch();
    // Set up listener for websocket messages
    const unlisten = listen("websocketmessage", (message: any) => {
      if (message.payload.Type === MessageType.PlayerInfo) {
        console.log("player info update", message.payload.Data);
        setPlayerInfo(message.payload.Data);
      }
    });

    return () => {
      unlisten.then(unlistenFn => unlistenFn());
    };
  }, []);
  const refetch = async () => {
    const response = await getPlayerInfo();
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