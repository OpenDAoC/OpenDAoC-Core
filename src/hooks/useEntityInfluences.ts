import { useEffect, useState, useCallback } from "react";
import { EntityInfluence, getEntityInfluences } from "../btui/api/player";

export function useEntityInfluences() {
    const [entityInfluences, setEntityInfluences] = useState<EntityInfluence[]>([]);
    const [isLoading, setIsLoading] = useState<boolean>(false);
    const [error, setError] = useState<string | null>(null);

    useEffect(() => {
        const fetchData = async () => {
            setIsLoading(true);
            setError(null);
            try {
                const response = await getEntityInfluences();
                setEntityInfluences(response?.influences || []);
            } catch (err) {
                console.error("[EntInflu] Error fetching entity influences:", err);
                setError(err instanceof Error ? err.message : "Unknown error");
            } finally {
                setIsLoading(false);
            }
        };

        fetchData();
    }, []);

    const refetchEntityInfluences = useCallback(async () => {
        setIsLoading(true);
        setError(null);
        try {
            const response = await getEntityInfluences();
            setEntityInfluences(response?.influences || []);
        } catch (err) {
            console.error("[EntInflu] Error fetching entity influences:", err);
            setError(err instanceof Error ? err.message : "Unknown error");
        } finally {
            setIsLoading(false);
        }
    }, []);

    const getInfluence = useCallback(
        (entityName: string): EntityInfluence | undefined => {
            return entityInfluences.find((influence) => influence.entityName === entityName);
        },
        [entityInfluences],
    );

    return {
        entityInfluences,
        setEntityInfluences,
        getInfluence,
        isLoading,
        error,
        refetchEntityInfluences,
    };
}
