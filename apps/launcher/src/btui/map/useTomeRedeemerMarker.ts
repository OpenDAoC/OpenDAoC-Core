import { useEffect, useMemo, useState } from "react";
import { useListen } from "../../hooks/useListen";
import { MapMarker } from "../../models/Quest";
import { MessageType } from "../../websockets/MessageType";
import type { NamedTomeStatus } from "../api/player";
import { MapMarkerType } from "../components/MapMarker";
import {
  getCachedExplorationPolygons,
  subscribeExplorationPolygons,
} from "./exploration";

type TomeProgress = Partial<NamedTomeStatus> & { loadedZoneId?: number };

export function buildTomeRedeemerMarker(
  progress: TomeProgress,
): MapMarker | null {
  const { redeemer, loadedZoneId, tomeName } = progress;
  if (progress.status !== "ready" || !redeemer || loadedZoneId == null)
    return null;

  return {
    id: `tome-redeemer-${loadedZoneId}`,
    name: `${redeemer.name} (${tomeName ?? "Zone Tome"})`,
    type: MapMarkerType.SharedLocation,
    x: redeemer.x,
    y: redeemer.y,
    z: redeemer.z,
    zoneId: redeemer.zoneId,
    objectId: redeemer.objectId,
    metadata: { zoneName: redeemer.zoneName, tomeZoneId: loadedZoneId },
  };
}

export function useTomeRedeemerMarker(
  progress: TomeProgress,
  characterName?: string,
) {
  // Keep an explicitly focused reward while viewing the NPC's zone, whose own
  // tome progress replaces the source zone's progress in the Named counter.
  const [focused, setFocused] = useState<MapMarker | null>(null);
  const [dismissed, setDismissed] = useState<Set<string>>(() => new Set());
  const candidate = useMemo(
    () => buildTomeRedeemerMarker(progress),
    [progress],
  );
  const marker =
    focused ?? (candidate && !dismissed.has(candidate.id) ? candidate : null);

  useEffect(() => {
    setFocused(null);
    setDismissed(new Set());
  }, [characterName]);

  useEffect(
    () =>
      subscribeExplorationPolygons((zoneId, response) => {
        if (!response.tome) return;
        setFocused((previous) =>
          previous?.metadata?.tomeZoneId === zoneId
            ? buildTomeRedeemerMarker({
                ...response.tome,
                loadedZoneId: zoneId,
              })
            : previous,
        );
      }),
    [],
  );

  useListen("btwebsocketmessage", (event: any) => {
    const message = event.payload;
    const sourceZoneId = marker?.metadata?.tomeZoneId;
    if (
      sourceZoneId == null ||
      message.Type !== MessageType.RefetchExplorationPolygons ||
      message.Data?.zoneId !== sourceZoneId
    )
      return;

    // Redemption can happen while viewing the capital, so its fog overlay
    // will not request the reward's source zone. The shared cache coalesces reads.
    void getCachedExplorationPolygons(sourceZoneId, { force: true }).catch(
      (error) => {
        console.error("[Map] Failed to refresh tome reward marker", error);
      },
    );
  });

  const focusMarker = (nextMarker: MapMarker) => {
    if (nextMarker.metadata?.tomeZoneId == null) return;
    setDismissed((previous) => {
      const next = new Set(previous);
      next.delete(nextMarker.id);
      return next;
    });
    setFocused(nextMarker);
  };

  return {
    marker,
    focusMarker,
    focus: (nextProgress: TomeProgress) => {
      const marker = buildTomeRedeemerMarker(nextProgress);
      if (marker) focusMarker(marker);
      return marker;
    },
    dismiss: (marker: MapMarker) => {
      setDismissed((previous) => new Set(previous).add(marker.id));
      setFocused((previous) => (previous?.id === marker.id ? null : previous));
    },
  };
}
