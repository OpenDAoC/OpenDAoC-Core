import { useEffect, useState } from 'react'
import { getPlayerInfo } from '../btui/api/player';

export class PlayerInfo {
  realm!: number;
  level!: number;
}
let cached: PlayerInfo | undefined = undefined;
export function usePlayerInfo() {

  const [info, setInfo] = useState<PlayerInfo | undefined>(cached);
  const [error, setError] = useState<string>("");
  useEffect(() => {
    refetch();
  }, []);

  const refetch = async () => {
    const data = await getPlayerInfo();
    if (data.error) {
      setError(data.error);
      setInfo(undefined);
      console.error(data.error);
      return;
    }
    setInfo(data);
    cached = data;
  }

  return {
    playerInfoError: error,
    playerInfo: info,
    refetchPlayerInfo: refetch
  }

}