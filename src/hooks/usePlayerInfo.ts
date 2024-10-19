import { getPlayerInfo } from '../btui/api/player';
import { useQuery } from '@tanstack/react-query';

export class PlayerInfo {
  realm!: number;
  level!: number;
  craftSkill!: string;
}

const key = `player_info`

export function usePlayerInfo() {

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
    });



  return {
    playerInfoError: error,
    playerInfo: info,
    refetchPlayerInfo: refetch
  }

}