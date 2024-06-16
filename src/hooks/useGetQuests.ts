import { useEffect, useState } from 'react'
import { getPlayerInfo, getQuests } from '../btui/api/player';

let cached: Quest[] = [];
export function useGetQuests() {

  const [quests, setQuests] = useState<Quest[]>(cached);
  const [error, setError] = useState<string>("");
  useEffect(() => {
    refetch();
  }, []);

  const refetch = async () => {
    const data = await getQuests();
    console.log("quests refetch", data);
    if (data.error) {
      setError(data.error);
      setQuests([]);
      console.error(data.error);
      return;
    }
    cached = data.quests;
    console.log("ewww", cached);
    setQuests(cached);
  }

  const forceSetQuests = (qqs: Quest[]) => {
    console.log("forceSetQuests called");
    cached = qqs;
    setQuests(qqs);
  }

  return {
    questsError: error,
    quests,
    refetchQuests: refetch,
    forceSetQuests
  }

}