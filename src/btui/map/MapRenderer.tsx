import { MapZone } from "../../models/MapZone";
import { MapMarker } from "../../models/Quest";
import RealmOverviewMap from "./RealmOverviewMap";
import SingleZoneMap from "./SingleZoneMap";

interface MapRendererProps {
  showRealmOverview: boolean;
  showingFrontiers: boolean;
  playerInfo: any;
  overviewRealm?: number;
  overviewFrontiersOnly?: boolean;
  currentMap: MapZone | undefined;
  allZones: MapZone[];
  mapMarkersToDraw: MapMarker[];
  mapTransform: { x: number; y: number; scale: number };
  isDragging: boolean;
  onSelectMap: (map: MapZone) => void;
  onSelectMarker: (marker: MapMarker) => void;
  dragDistance: number;
  handleMouseDown: (e: React.MouseEvent) => void;
  handleMouseMove: (e: React.MouseEvent) => void;
  handleMouseUp: () => void;
  handleMouseLeave: () => void;
  handleWheel: (e: React.WheelEvent) => void;
  setMapTransform: React.Dispatch<
    React.SetStateAction<{ x: number; y: number; scale: number }>
  >;
  animateMapTo?: (target: { x: number; y: number; scale: number }) => void;
  innerTransformRef?: React.RefObject<HTMLDivElement | null>;
  showAreaRegions: boolean;
  showAreaLabels: boolean;
  groupTownMarkers: boolean;
  showTownNames: boolean;
  showKeepNames: boolean;
  showDungeonNames: boolean;
  selectedQuest: any;
  heatmapMarkers: MapMarker[];
  focusedMarkerId?: string | null;
  connectedZones: {
    north: MapZone[];
    south: MapZone[];
    west: MapZone[];
    east: MapZone[];
  };
  onPingToGroup?: (ping: {
    zoneId: number;
    x: number;
    y: number;
    z?: number;
    clientX?: number;
    clientY?: number;
    menuX?: number;
    menuY?: number;
  }) => void;
  highlightedNamedPolygonIds?: string[];
  onClearSelection?: () => void;
}

const MapRenderer: React.FC<MapRendererProps> = ({
  showRealmOverview,
  showingFrontiers,
  playerInfo,
  overviewRealm,
  overviewFrontiersOnly,
  currentMap,
  allZones,
  mapMarkersToDraw,
  mapTransform,
  isDragging,
  onSelectMap,
  onSelectMarker,
  dragDistance,
  handleMouseDown,
  handleMouseMove,
  handleMouseUp,
  handleMouseLeave,
  handleWheel,
  setMapTransform,
  animateMapTo,
  innerTransformRef,
  showAreaRegions,
  showAreaLabels,
  groupTownMarkers,
  showTownNames,
  showKeepNames,
  showDungeonNames,
  selectedQuest,
  heatmapMarkers,
  focusedMarkerId,
  connectedZones,
  onPingToGroup,
  highlightedNamedPolygonIds,
  onClearSelection,
}) => {
  if (showRealmOverview || showingFrontiers) {
    return (
      <RealmOverviewMap
        showingFrontiers={showingFrontiers}
        playerInfo={playerInfo}
        overviewRealm={overviewRealm}
        overviewFrontiersOnly={overviewFrontiersOnly}
        allZones={allZones}
        mapMarkersToDraw={mapMarkersToDraw}
        showTownNames={showTownNames}
        showKeepNames={showKeepNames}
        showDungeonNames={showDungeonNames}
        currentMap={currentMap}
        mapTransform={mapTransform}
        isDragging={isDragging}
        onSelectMap={onSelectMap}
        onSelectMarker={onSelectMarker}
        dragDistance={dragDistance}
        handleMouseDown={handleMouseDown}
        handleMouseMove={handleMouseMove}
        handleMouseUp={handleMouseUp}
        handleMouseLeave={handleMouseLeave}
        handleWheel={handleWheel}
        setMapTransform={setMapTransform}
        animateMapTo={animateMapTo}
        innerTransformRef={innerTransformRef}
        focusedMarkerId={focusedMarkerId}
        onPingToGroup={onPingToGroup}
        onClearSelection={onClearSelection}
      />
    );
  }

  return (
    <SingleZoneMap
      currentMap={currentMap}
      showAreaRegions={showAreaRegions}
      showAreaLabels={showAreaLabels}
      groupTownMarkers={groupTownMarkers}
      showTownNames={showTownNames}
      showKeepNames={showKeepNames}
      showDungeonNames={showDungeonNames}
      mapMarkersToDraw={mapMarkersToDraw}
      onSelectMarker={onSelectMarker}
      selectedQuest={selectedQuest}
      heatmapMarkers={heatmapMarkers}
      focusedMarkerId={focusedMarkerId}
      connectedZones={connectedZones}
      onSelectMap={onSelectMap}
      showRealmOverview={showRealmOverview}
      showingFrontiers={showingFrontiers}
      playerInfo={playerInfo}
      onPingToGroup={onPingToGroup}
      highlightedNamedPolygonIds={highlightedNamedPolygonIds}
      mapTransform={mapTransform}
      isDragging={isDragging}
      dragDistance={dragDistance}
      onClearSelection={onClearSelection}
      handleMouseDown={handleMouseDown}
      handleMouseMove={handleMouseMove}
      handleMouseUp={handleMouseUp}
      handleMouseLeave={handleMouseLeave}
      handleWheel={handleWheel}
      innerTransformRef={innerTransformRef}
      onResetZoom={() => {
        const reset = { x: 0, y: 0, scale: 1 };
        if (animateMapTo) {
          animateMapTo(reset);
        } else {
          setMapTransform(reset);
        }
      }}
    />
  );
};

export default MapRenderer;
