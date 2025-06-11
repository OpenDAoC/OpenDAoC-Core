import { useEffect, useState } from 'react';
import { EntityInfluence, getEntityInfluences } from '../btui/api/player';

export function useEntityInfluences() {
  const [entityInfluences, setEntityInfluences] = useState<EntityInfluence[]>([]);
  const [isLoading, setIsLoading] = useState<boolean>(false);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    refetch();
  }, []);

  const refetch = async () => {
    setIsLoading(true);
    setError(null);
    try {
      const response = await getEntityInfluences();
      console.log("entityinfluences", response);
      setEntityInfluences(response?.influences || []);
    } catch (err) {
      console.error("Error fetching entity influences:", err);
      setError(err instanceof Error ? err.message : "Unknown error");
    } finally {
      setIsLoading(false);
    }
  }

  const getInfluence = (entityName: string): EntityInfluence | undefined => {
    return entityInfluences.find((influence) => influence.entityName === entityName);
  }

  return {
    entityInfluences,
    setEntityInfluences,
    getInfluence,
    isLoading,
    error,
    refetchEntityInfluences: refetch
  }
}
