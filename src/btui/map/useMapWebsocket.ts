import { useState, useCallback, useRef, useEffect } from "react";
import { invoke } from "@tauri-apps/api/core";
import { useListen } from "../../hooks/useListen";
import { MessageType } from "../../websockets/MessageType";
import { MapMarker } from "../../models/Quest";
import { MapMarkerType } from "../components/MapMarker";

const MAP_OBJECT_STORAGE_KEY = "allmapobjects";

const readCachedMapObjects = (): MapMarker[] => {
  try {
    const raw = localStorage.getItem(MAP_OBJECT_STORAGE_KEY);
    if (!raw) return [];
    const parsed = JSON.parse(raw);
    const markers = Array.isArray(parsed) ? parsed : [];
    if (markers.length > 0) {
      console.log("[BTMap] cached map objects", {
        total: markers.length,
        classTrainers: markers.filter(
          (marker) => marker.type === MapMarkerType.ClassTrainer,
        ),
      });
    }
    return markers;
  } catch {
    return [];
  }
};

const writeCachedMapObjects = (markers: MapMarker[]) => {
  try {
    const worldMarkers = markers.filter(
      (marker) =>
        marker.type !== MapMarkerType.MainPlayer &&
        marker.type !== MapMarkerType.GroupMember &&
        marker.type !== MapMarkerType.EmptyLot &&
        marker.type !== MapMarkerType.MapPing,
    );
    if (worldMarkers.length > 0) {
      localStorage.setItem(
        MAP_OBJECT_STORAGE_KEY,
        JSON.stringify(worldMarkers),
      );
    }
  } catch {
    // Map markers are a convenience cache; storage failures should never break the map.
  }
};

const isExpiredMapPing = (marker: MapMarker) =>
  marker.type === MapMarkerType.MapPing &&
  typeof marker.metadata?.expiresAt === "string" &&
  Date.parse(marker.metadata.expiresAt) <= Date.now();

export const useMapWebsocket = (
  setEntityInfluences: (data: any) => void,
  refetchQuests: () => Promise<any>,
  setPlayerInfo: (data: any) => void,
) => {
  const [stateMarkers, setStateMarkers] =
    useState<MapMarker[]>(readCachedMapObjects);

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
        const markers = Array.isArray(message.Data)
          ? (message.Data as MapMarker[])
          : [];
        console.log("[BTMap] UpdateMapObjects", {
          total: markers.length,
          classTrainers: markers.filter(
            (marker) => marker.type === MapMarkerType.ClassTrainer,
          ),
        });
        setStateMarkers((prevMarkers) => {
          const isPlayerPositionUpdate = markers.some(
            (marker) => marker.type === MapMarkerType.MainPlayer,
          );
          const next = prevMarkers.filter(
            (marker) =>
              !isExpiredMapPing(marker) &&
              (!isPlayerPositionUpdate ||
                marker.type !== MapMarkerType.GroupMember),
          );
          for (const marker of markers) {
            const idx = next.findIndex((m) => m.id === marker.id);
            if (idx === -1) {
              next.push(marker);
            } else {
              const prev = next[idx];
              const zoneChanged = prev.zoneId !== marker.zoneId;
              // On zone change, apply cached bounds immediately in the same
              // state update so the marker renders at correct position on frame 1.
              const fromCache =
                zoneChanged && marker.zoneId != null
                  ? zoneBoundsCache.current.get(marker.zoneId)
                  : undefined;
              next[idx] = {
                ...prev,
                x: marker.x,
                y: marker.y,
                heading: marker.heading ?? prev.heading,
                zoneId: marker.zoneId,
                zoneWidth: marker.zoneWidth,
                zoneHeight: marker.zoneHeight,
                type: marker.type,
                name: marker.name,
                objectId: marker.objectId ?? prev.objectId,
                metadata: marker.metadata ?? prev.metadata,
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
          writeCachedMapObjects(next);
          return next;
        });
      } else if (message.Type === MessageType.PlayerInfo) {
        setPlayerInfo(message.Data);
      } else if (message.Type === MessageType.AllMapObjects) {
        const markers = Array.isArray(message.Data)
          ? (message.Data as MapMarker[])
          : [];
        console.log("[BTMap] AllMapObjects", {
          total: markers.length,
          byType: markers.reduce<Record<string, number>>((counts, marker) => {
            counts[marker.type] = (counts[marker.type] || 0) + 1;
            return counts;
          }, {}),
          classTrainers: markers.filter(
            (marker) => marker.type === MapMarkerType.ClassTrainer,
          ),
        });
        if (markers.length === 0) {
          return;
        }

        // Stamp any zone bounds that are already in our cache so the markers
        // carry correct coordinates from the very first render.
        const markersWithCachedBounds = markers.map((m) => {
          if (m.mapAreaWidth != null && m.mapAreaWidth > 0) return m;
          if (m.zoneId == null) return m;
          const cached = zoneBoundsCache.current.get(m.zoneId);
          if (!cached) return m;
          return {
            ...m,
            mapAreaX: cached.offsetX,
            mapAreaY: cached.offsetY,
            mapAreaWidth: cached.width,
            mapAreaHeight: cached.height,
          };
        });

        setStateMarkers((prevMarkers) => {
          const playerMarkers = prevMarkers.filter(
            (marker) =>
              marker.type === MapMarkerType.MainPlayer ||
              marker.type === MapMarkerType.GroupMember,
          );
          const next = [...playerMarkers, ...markersWithCachedBounds];
          writeCachedMapObjects(next);
          return next;
        });

        // For zones whose bounds aren't cached yet, fetch them and patch the
        // markers in state once the Rust call resolves.
        const uncachedZoneIds = [
          ...new Set(
            markers
              .map((m) => m.zoneId)
              .filter(
                (id): id is number =>
                  id != null && !zoneBoundsCache.current.has(id),
              ),
          ),
        ];

        for (const zoneId of uncachedZoneIds) {
          invoke<{
            zone_id: number;
            offset_x: number;
            offset_y: number;
            width: number;
            height: number;
          } | null>("get_zone_bounds", { zoneId })
            .then((raw) => {
              const bounds =
                raw && raw.width > 0
                  ? {
                      offsetX: raw.offset_x,
                      offsetY: raw.offset_y,
                      width: raw.width,
                      height: raw.height,
                    }
                  : null;
              zoneBoundsCache.current.set(zoneId, bounds);
              if (bounds) {
                setStateMarkers((prev) => {
                  const next = prev.map((m) => {
                    if (m.zoneId !== zoneId) return m;
                    if (m.mapAreaWidth != null && m.mapAreaWidth > 0) return m;
                    return {
                      ...m,
                      mapAreaX: bounds.offsetX,
                      mapAreaY: bounds.offsetY,
                      mapAreaWidth: bounds.width,
                      mapAreaHeight: bounds.height,
                    };
                  });
                  writeCachedMapObjects(next);
                  return next;
                });
              }
            })
            .catch(() => {
              zoneBoundsCache.current.set(zoneId, null);
            });
        }
      } else if (message.Type === MessageType.EntityInfluences) {
        setEntityInfluences(message.Data);
      }
    },
    [setEntityInfluences, refetchQuests, setPlayerInfo],
  );

  useListen("btwebsocketmessage", handlebtwebsocketmessage);

  useEffect(() => {
    const interval = window.setInterval(() => {
      setStateMarkers((prevMarkers) => {
        const next = prevMarkers.filter((marker) => !isExpiredMapPing(marker));
        return next.length === prevMarkers.length ? prevMarkers : next;
      });
    }, 1000);

    return () => window.clearInterval(interval);
  }, []);

  // Derive only the two primitives the zone-bounds effect needs.
  // This prevents the effect from running on every position update.
  const playerMarker = stateMarkers.find(
    (m) => m.type === MapMarkerType.MainPlayer,
  );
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
            m.type === MapMarkerType.MainPlayer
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
              m.type === MapMarkerType.MainPlayer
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
