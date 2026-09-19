import { MapZone } from "../../models/MapZone";
import { MapMarker, Quest } from "../../models/Quest";
import RealmOverviewMap from "./RealmOverviewMap";
import SingleZoneMap from "./SingleZoneMap";
import { TownCluster } from "./townClustering";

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
  townClusters: TownCluster[];
  showTownNames: boolean;
  showKeepNames: boolean;
  showDungeonNames: boolean;
  showGrid?: boolean;
  gridSpacing?: number;
  heatmapMarkers: MapMarker[];
  singleTargetQuestMarkers: MapMarker[];
  heatmapQuests: Quest[];
  hoveredHeatmapQuestId?: number;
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
  townClusters,
  showTownNames,
  showKeepNames,
  showDungeonNames,
  showGrid,
  gridSpacing,
  heatmapMarkers,
  singleTargetQuestMarkers,
  heatmapQuests,
  hoveredHeatmapQuestId,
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
      townClusters={townClusters}
      showTownNames={showTownNames}
      showKeepNames={showKeepNames}
      showDungeonNames={showDungeonNames}
      showGrid={showGrid}
      gridSpacing={gridSpacing}
      mapMarkersToDraw={mapMarkersToDraw}
      onSelectMarker={onSelectMarker}
      heatmapMarkers={heatmapMarkers}
      singleTargetQuestMarkers={singleTargetQuestMarkers}
      heatmapQuests={heatmapQuests}
      hoveredHeatmapQuestId={hoveredHeatmapQuestId}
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
