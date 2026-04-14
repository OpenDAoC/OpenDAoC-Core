import { useState, useCallback, useRef, useEffect } from "react";
import { invoke } from "@tauri-apps/api/core";
import { useListen } from "../../hooks/useListen";
import { MessageType } from "../../websockets/MessageType";
import { MapMarker } from "../../models/Quest";

export const useMapWebsocket = (
  setEntityInfluences: (data: any) => void,
  refetchQuests: () => Promise<any>,
  setPlayerInfo: (data: any) => void,
) => {
  const [stateMarkers, setStateMarkers] = useState<MapMarker[]>([]);

  // Cache of zone bounds fetched from Rust backend, keyed by zone ID.
  // null means we already fetched and there are no bounds for that zone.
  const zoneBoundsCache = useRef<
    Map<
      number,
      { offsetX: number; offsetY: number; width: number; height: number } | null
    >
  >(new Map());

  const handlebtwebsocketmessage = useCallback(
    async (wspayload: any) => {
      const message = wspayload.payload;

      if (message.Type === MessageType.RefetchQuests) {
        refetchQuests();
      } else if (message.Type === MessageType.UpdateQuestProgress) {
        refetchQuests();
      } else if (message.Type === MessageType.UpdateMapObjects) {
        const markers = message.Data;
        setStateMarkers((prevMarkers) => {
          const next = [...prevMarkers];
          for (const marker of markers) {
            const idx = next.findIndex((m) => m.id === marker.id);
            if (idx === -1) {
              next.push(marker);
            } else {
              const prev = next[idx];
              const zoneChanged = prev.zoneId !== marker.zoneId;
              // On zone change, apply cached bounds immediately in the same
              // state update so the marker renders at correct position on frame 1.
              const fromCache = zoneChanged
                ? zoneBoundsCache.current.get(marker.zoneId)
                : undefined;
              next[idx] = {
                ...prev,
                x: marker.x,
                y: marker.y,
                zoneId: marker.zoneId,
                zoneWidth: marker.zoneWidth,
                zoneHeight: marker.zoneHeight,
                type: marker.type,
                name: marker.name,
                mapAreaX: zoneChanged
                  ? fromCache?.offsetX
                  : (marker.mapAreaX ?? prev.mapAreaX),
                mapAreaY: zoneChanged
                  ? fromCache?.offsetY
                  : (marker.mapAreaY ?? prev.mapAreaY),
                mapAreaWidth: zoneChanged
                  ? fromCache?.width
                  : (marker.mapAreaWidth ?? prev.mapAreaWidth),
                mapAreaHeight: zoneChanged
                  ? fromCache?.height
                  : (marker.mapAreaHeight ?? prev.mapAreaHeight),
              };
            }
          }
          return next;
        });
      } else if (message.Type === MessageType.PlayerInfo) {
        setPlayerInfo(message.Data);
      } else if (message.Type === MessageType.AllMapObjects) {
        const markers = message.Data;
        setStateMarkers((prevMarkers) => {
          const next = [...prevMarkers];
          for (const marker of markers) {
            const idx = next.findIndex((m) => m.id === marker.id);
            if (idx === -1) {
              next.push(marker);
            } else {
              const prev = next[idx];
              const zoneChanged = prev.zoneId !== marker.zoneId;
              const fromCache = zoneChanged
                ? zoneBoundsCache.current.get(marker.zoneId)
                : undefined;
              next[idx] = {
                ...prev,
                x: marker.x,
                y: marker.y,
                zoneId: marker.zoneId,
                zoneWidth: marker.zoneWidth,
                zoneHeight: marker.zoneHeight,
                type: marker.type,
                name: marker.name,
                mapAreaX: zoneChanged
                  ? fromCache?.offsetX
                  : (marker.mapAreaX ?? prev.mapAreaX),
                mapAreaY: zoneChanged
                  ? fromCache?.offsetY
                  : (marker.mapAreaY ?? prev.mapAreaY),
                mapAreaWidth: zoneChanged
                  ? fromCache?.width
                  : (marker.mapAreaWidth ?? prev.mapAreaWidth),
                mapAreaHeight: zoneChanged
                  ? fromCache?.height
                  : (marker.mapAreaHeight ?? prev.mapAreaHeight),
              };
            }
          }
          return next;
        });
      } else if (message.Type === MessageType.EntityInfluences) {
        setEntityInfluences(message.Data);
      }
    },
    [setEntityInfluences, refetchQuests, setPlayerInfo],
  );

  useListen("btwebsocketmessage", handlebtwebsocketmessage);

  // Derive only the two primitives the zone-bounds effect needs.
  // This prevents the effect from running on every position update.
  const playerMarker = stateMarkers.find((m) => m.type === "MainPlayer");
  const playerZoneId = playerMarker?.zoneId;
  const playerHasBounds = playerMarker?.mapAreaWidth != null;

  // When the player enters a new zone that has no bounds yet, fetch them from
  // the Rust cache and patch them onto the player marker.
  useEffect(() => {
    if (!playerZoneId || playerHasBounds) return;

    if (zoneBoundsCache.current.has(playerZoneId)) {
      const cached = zoneBoundsCache.current.get(playerZoneId);
      if (cached) {
        setStateMarkers((prev) =>
          prev.map((m) =>
            m.type === "MainPlayer"
              ? {
                  ...m,
                  mapAreaX: cached.offsetX,
                  mapAreaY: cached.offsetY,
                  mapAreaWidth: cached.width,
                  mapAreaHeight: cached.height,
                }
              : m,
          ),
        );
      }
      return;
    }

    let cancelled = false;
    invoke<{
      zone_id: number;
      offset_x: number;
      offset_y: number;
      width: number;
      height: number;
    } | null>("get_zone_bounds", { zoneId: playerZoneId })
      .then((raw) => {
        if (cancelled) return;
        const bounds = raw
          ? {
              offsetX: raw.offset_x,
              offsetY: raw.offset_y,
              width: raw.width,
              height: raw.height,
            }
          : null;
        zoneBoundsCache.current.set(playerZoneId, bounds);
        if (bounds) {
          setStateMarkers((prev) =>
            prev.map((m) =>
              m.type === "MainPlayer"
                ? {
                    ...m,
                    mapAreaX: bounds.offsetX,
                    mapAreaY: bounds.offsetY,
                    mapAreaWidth: bounds.width,
                    mapAreaHeight: bounds.height,
                  }
                : m,
            ),
          );
        }
      })
      .catch((e) => {
        if (!cancelled) {
          console.warn(
            `[Map] get_zone_bounds failed for zone ${playerZoneId}:`,
            e,
          );
          zoneBoundsCache.current.set(playerZoneId, null);
        }
      });
    return () => {
      cancelled = true;
    };
  }, [playerZoneId, playerHasBounds]);

  return { stateMarkers, setStateMarkers };
};
