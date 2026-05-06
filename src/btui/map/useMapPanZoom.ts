import { useState, useEffect, useMemo, useRef } from "react";
import regionData from "../../data/region_data.json";
import { MapMarkerType } from "../components/MapMarker";
import { MapMarker } from "../../models/Quest";

const MIN_MAP_SCALE = 0.1;
const MAX_MAP_SCALE = 5;

interface UseMapPanZoomProps {
  showRealmOverview: boolean;
  showingFrontiers: boolean;
  playerInfo: any;
  stateMarkers: MapMarker[];
  allZones: any[];
  initialTransform?: { x: number; y: number; scale: number };
}

export const useMapPanZoom = ({
  showRealmOverview,
  showingFrontiers,
  playerInfo,
  stateMarkers,
  allZones,
  initialTransform,
}: UseMapPanZoomProps) => {
  const defaultTransform = useMemo(
    () =>
      showRealmOverview || showingFrontiers
        ? { x: -413, y: 262, scale: 0.176 }
        : { x: 0, y: 0, scale: 1 },
    [showRealmOverview, showingFrontiers],
  );
  const [mapTransform, setMapTransform] = useState(
    initialTransform ?? defaultTransform,
  );
  const [isDragging, setIsDragging] = useState(false);
  const [dragStart, setDragStart] = useState({ x: 0, y: 0 });
  const [dragDistance, setDragDistance] = useState(0);
  const prevShowRealmOverviewRef = useRef(false);
  const restoredInitialTransformRef = useRef(!!initialTransform);

  const handleMouseDown = (e: React.MouseEvent) => {
    setIsDragging(true);
    setDragStart({ x: e.clientX, y: e.clientY });
    setDragDistance(0);
  };

  const handleMouseMove = (e: React.MouseEvent) => {
    if (!isDragging) return;

    const dx = e.clientX - dragStart.x;
    const dy = e.clientY - dragStart.y;

    setDragDistance((prev) => prev + Math.sqrt(dx * dx + dy * dy));

    setMapTransform((prev) => ({
      ...prev,
      x: prev.x + dx,
      y: prev.y + dy,
    }));

    setDragStart({ x: e.clientX, y: e.clientY });
  };

  const handleMouseUp = () => {
    setIsDragging(false);
  };

  const handleMouseLeave = () => {
    setIsDragging(false);
  };

  const handleWheel = (e: React.WheelEvent) => {
    if (!e.shiftKey || (!showRealmOverview && !showingFrontiers)) {
      return;
    }

    e.preventDefault();

    const rect = (e.currentTarget as HTMLElement).getBoundingClientRect();
    if (!rect) return;

    const mouseX = e.clientX - rect.left;
    const mouseY = e.clientY - rect.top;

    const zoomFactor = e.deltaY > 0 ? 0.9 : 1.1;

    const newScale = Math.max(
      MIN_MAP_SCALE,
      Math.min(MAX_MAP_SCALE, mapTransform.scale * zoomFactor),
    );

    const scaleChange = newScale / mapTransform.scale;
    const newX = mouseX - (mouseX - mapTransform.x) * scaleChange;
    const newY = mouseY - (mouseY - mapTransform.y) * scaleChange;

    setMapTransform({
      x: newX,
      y: newY,
      scale: newScale,
    });
  };

  const centerOverviewOnPlayer = () => {
    if (!showRealmOverview && !showingFrontiers) return;
    if (!playerInfo?.realm) return;

    const baseScale = 588 / 8;
    const zoneSize = 588;
    const padding = 0;

    const realmToShow = playerInfo.regionName
      ? Number(
          Object.keys(regionData).find(
            (key) =>
              (regionData[key as keyof typeof regionData] as any).RegionName ===
              playerInfo.regionName,
          ),
        ) || playerInfo.realm
      : playerInfo.realm;
    const playerRegion =
      regionData[realmToShow.toString() as keyof typeof regionData];
    const playerRegionData = playerRegion?.Zones;
    const zonesToShow = showingFrontiers ? allZones : playerRegionData;
    if (!zonesToShow || zonesToShow.length === 0) return;

    const minX = Math.min(...zonesToShow.map((zone: any) => zone.OffsetX));
    const minY = Math.min(...zonesToShow.map((zone: any) => zone.OffsetY));

    const transformX = (x: number) => padding + (x - minX) * baseScale;
    const transformY = (y: number) => padding + (y - minY) * baseScale;

    const transform = (zone: any) => {
      let x = transformX(zone.OffsetX);
      let y = transformY(zone.OffsetY);

      if (showingFrontiers && zone.Realm === 1) {
        x = x - 100;
      }
      if (showingFrontiers && zone.Realm === 2) {
        x = x + 200;
        y = y - 4000;
      }
      if (showingFrontiers && zone.Realm === 3) {
        x = x + 3200;
      }
      if (showingFrontiers && zone.ZoneName === "Thidranki") {
        x = x - 700;
        y = y - 3500;
      }
      return { x, y };
    };

    const playerMarker =
      stateMarkers.find(
        (m) =>
          m.type === MapMarkerType.MainPlayer && m.zoneId === playerInfo.zoneId,
      ) ?? stateMarkers.find((m) => m.type === MapMarkerType.MainPlayer);
    if (!playerMarker) return;

    const playerZone =
      (zonesToShow as any[]).find((z) => z.ZoneID === playerMarker.zoneId) ??
      allZones.find((z) => z.ZoneID === playerMarker.zoneId);
    if (!playerZone) return;

    const { x: zoneLeft, y: zoneTop } = transform(playerZone);
    const relativeX =
      playerMarker.x /
      (playerMarker.zoneWidth && playerMarker.zoneWidth > 0
        ? playerMarker.zoneWidth
        : 65536);
    const relativeY =
      playerMarker.y /
      (playerMarker.zoneHeight && playerMarker.zoneHeight > 0
        ? playerMarker.zoneHeight
        : 65536);
    const playerPosX = zoneLeft + relativeX * zoneSize;
    const playerPosY = zoneTop + relativeY * zoneSize;

    setMapTransform((prev) => ({
      scale: Math.min(1, prev.scale * 1.25),
      x: 588 / 2 - playerPosX * Math.min(1, prev.scale * 1.25),
      y: 588 / 2 - playerPosY * Math.min(1, prev.scale * 1.25),
    }));
  };

  // Center the map when realm overview is enabled
  useEffect(() => {
    const wasShowing = prevShowRealmOverviewRef.current;
    prevShowRealmOverviewRef.current = showRealmOverview;

    if (restoredInitialTransformRef.current) {
      restoredInitialTransformRef.current = false;
      return;
    }

    if (wasShowing || !showRealmOverview || !playerInfo?.realm) return;

    const realmToShow = playerInfo.regionName
      ? Number(
          Object.keys(regionData).find(
            (key) =>
              (regionData[key as keyof typeof regionData] as any).RegionName ===
              playerInfo.regionName,
          ),
        ) || playerInfo.realm
      : playerInfo.realm;
    const playerRegion =
      regionData[realmToShow.toString() as keyof typeof regionData];
    if (!playerRegion) return;

    const playerRegionData = playerRegion.Zones;

    const minX = Math.min(...playerRegionData.map((zone: any) => zone.OffsetX));
    const maxX = Math.max(...playerRegionData.map((zone: any) => zone.OffsetX));
    const minY = Math.min(...playerRegionData.map((zone: any) => zone.OffsetY));
    const maxY = Math.max(...playerRegionData.map((zone: any) => zone.OffsetY));

    const baseScale = 588 / 8;
    const zoneSize = 588;

    const contentWidth = (maxX - minX) * baseScale + zoneSize;
    const contentHeight = (maxY - minY) * baseScale + zoneSize;

    const baseFitScale =
      Math.min(588 / contentWidth, 588 / contentHeight) * 0.85;

    const fitScale = Math.min(1, baseFitScale * 1.35);

    const playerMarker =
      stateMarkers.find(
        (m) =>
          m.type === MapMarkerType.MainPlayer && m.zoneId === playerInfo.zoneId,
      ) ?? stateMarkers.find((m) => m.type === MapMarkerType.MainPlayer);

    if (playerMarker) {
      const playerZone = playerRegionData.find(
        (z: any) => z.ZoneID === playerMarker.zoneId,
      );

      if (playerZone) {
        const zoneLeft = (playerZone.OffsetX - minX) * baseScale;
        const zoneTop = (playerZone.OffsetY - minY) * baseScale;

        const relativeX =
          playerMarker.x /
          (playerMarker.zoneWidth && playerMarker.zoneWidth > 0
            ? playerMarker.zoneWidth
            : 65536);
        const relativeY =
          playerMarker.y /
          (playerMarker.zoneHeight && playerMarker.zoneHeight > 0
            ? playerMarker.zoneHeight
            : 65536);

        const playerPosX = zoneLeft + relativeX * zoneSize;
        const playerPosY = zoneTop + relativeY * zoneSize;

        const x = 588 / 2 - playerPosX * fitScale;
        const y = 588 / 2 - playerPosY * fitScale;

        setMapTransform({ x, y, scale: fitScale });
        return;
      }
    }

    const x = (588 - contentWidth * fitScale) / 2;
    const y = (588 - contentHeight * fitScale) / 2;
    setMapTransform({ x, y, scale: fitScale });
  }, [showRealmOverview, playerInfo?.realm, playerInfo?.zoneId, stateMarkers]);

  return {
    mapTransform,
    setMapTransform,
    isDragging,
    dragDistance,
    handleMouseDown,
    handleMouseMove,
    handleMouseUp,
    handleMouseLeave,
    handleWheel,
    centerOverviewOnPlayer,
    defaultTransform,
  };
};
