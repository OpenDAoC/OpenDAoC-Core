import { useContext } from "react";
import { AtlasContext } from "./zoneAtlas";
import { Menu, MenuButton, MenuItem, MenuItems } from "@headlessui/react";
import regionData from "../../data/region_data.json";
import { MapZone } from "../../models/MapZone";
import DAoCCheckbox from "../components/DAoCCheckbox";
import {
  isAreaRegionsEnabled,
  MAP_GRID_INTERVAL_STEP,
  MAX_MAP_GRID_INTERVAL,
  MIN_MAP_GRID_INTERVAL,
} from "./MapConstants";
import {
  configurableMarkerTypes,
  defaultMarkerVisibility,
  MarkerVisibilitySettings,
  markerTypeLabels,
} from "./markerSettings";
import { MapMarkerType } from "../components/MapMarker";
import { BTTooltip } from "../design-system";

interface MapControlsProps {
  showingFrontiers: boolean;
  showRealmOverview: boolean;
  playerInfo: any;
  currentMap: MapZone | undefined;
  showQuestsPanel: boolean;
  setShowQuestsPanel: (value: boolean) => void;
  onlyShowMyQuests: boolean;
  setOnlyShowMyQuests: (value: boolean) => void;
  showAllQuests: boolean;
  setShowAllQuests: (value: boolean) => void;
  showMonsterThreat: boolean;
  setShowMonsterThreat: (value: boolean) => void;
  showAreaRegions: boolean;
  setShowAreaRegions: (value: boolean) => void;
  showAreaLabels: boolean;
  setShowAreaLabels: (value: boolean) => void;
  showTownNames: boolean;
  setShowTownNames: (value: boolean) => void;
  showKeepNames: boolean;
  setShowKeepNames: (value: boolean) => void;
  showDungeonNames: boolean;
  setShowDungeonNames: (value: boolean) => void;
  hideGreyNamed: boolean;
  setHideGreyNamed: (value: boolean) => void;
  showGrid: boolean;
  setShowGrid: (value: boolean) => void;
  gridSpacing: number;
  setGridSpacing: (value: number) => void;
  setShowRealmOverview: (value: boolean) => void;
  setOverrideMapZone: (zone: MapZone | undefined) => void;
  onSelectMap: (map: MapZone) => void;
  playerZones: MapZone[];
  centerOverviewOnPlayer: () => void;
  markerVisibility: MarkerVisibilitySettings;
  setMarkerVisibility: (value: MarkerVisibilitySettings) => void;
}

const getRegionNameForMap = (
  map: MapZone | undefined,
  fallbackRegionName: string | undefined,
): string | undefined => {
  if (!map) {
    return fallbackRegionName;
  }

  const regionEntry = Object.values(regionData as Record<string, any>).find(
    (region) =>
      region?.RegionID === map.RegionID ||
      (region?.Zones ?? []).some((zone: any) => zone.ZoneID === map.ZoneID),
  );

  return (
    regionEntry?.RegionName ??
    (map.Realm > 0
      ? (regionData as Record<string, any>)[String(map.Realm)]?.RegionName
      : undefined) ??
    fallbackRegionName
  );
};

const MapSettingSlider = ({
  label,
  value,
  valueLabel,
  min,
  max,
  step,
  onChange,
}: {
  label: string;
  value: number;
  valueLabel: string;
  min: number;
  max: number;
  step: number;
  onChange: (value: number) => void;
}) => (
  <div className="mt-2">
    <div className="mb-1 flex items-center justify-between text-xs text-neutral-400">
      <span>{label}</span>
      <span className="text-btgold">{valueLabel}</span>
    </div>
    <input
      aria-label={label}
      className="btui-roleplay-slider"
      type="range"
      min={min}
      max={max}
      step={step}
      value={value}
      onChange={(event) => onChange(Number(event.currentTarget.value))}
    />
  </div>
);

const MapControls: React.FC<MapControlsProps> = ({
  showingFrontiers,
  showRealmOverview,
  playerInfo,
  currentMap,
  showQuestsPanel,
  setShowQuestsPanel,
  onlyShowMyQuests,
  setOnlyShowMyQuests,
  showAllQuests,
  setShowAllQuests,
  showMonsterThreat,
  setShowMonsterThreat,
  showAreaRegions,
  setShowAreaRegions,
  showAreaLabels,
  setShowAreaLabels,
  showTownNames,
  setShowTownNames,
  showKeepNames,
  setShowKeepNames,
  showDungeonNames,
  setShowDungeonNames,
  hideGreyNamed,
  setHideGreyNamed,
  showGrid,
  setShowGrid,
  gridSpacing,
  setGridSpacing,
  setShowRealmOverview,
  setOverrideMapZone,
  onSelectMap,
  playerZones,
  centerOverviewOnPlayer: _centerOverviewOnPlayer,
  markerVisibility,
  setMarkerVisibility,
}) => {
  const setMarkerTypeVisible = (type: MapMarkerType, visible: boolean) => {
    setMarkerVisibility({
      ...markerVisibility,
      [type]: visible,
    });
  };
  const isMarkerTypeVisible = (type: MapMarkerType) =>
    markerVisibility[type] ?? defaultMarkerVisibility[type] ?? true;
  const currentMapRegionName = getRegionNameForMap(
    currentMap,
    playerInfo?.regionName,
  );
  const areAllMarkersVisible = configurableMarkerTypes.every((type) =>
    isMarkerTypeVisible(type),
  );
  const setAllMarkersVisible = (visible: boolean) => {
    setMarkerVisibility(
      configurableMarkerTypes.reduce<MarkerVisibilitySettings>(
        (settings, type) => {
          settings[type] = visible;
          return settings;
        },
        {},
      ),
    );
  };

  const atlas = useContext(AtlasContext);
  return (
    <>
      <div className="flex h-[34px] items-center justify-between border-b border-neutral-800 bg-black px-3">
        <div className="flex items-center gap-1.5 translate-x-[5px]">
          {showingFrontiers ? (
            <button
              className="ysabeauBold text-sm text-btgold transition-[filter]"
              onClick={() => setShowRealmOverview(true)}
            >
              Frontiers
            </button>
          ) : (
            <>
              <button
                className="ysabeauBold text-sm text-btgold transition-[filter]"
                onClick={() => setShowRealmOverview(true)}
              >
                {currentMapRegionName}
              </button>
              <span className="text-neutral-600 text-xs">›</span>
              <button className="text-sm text-neutral-300 hover:text-white transition-colors whitespace-nowrap">
                {currentMap?.ZoneName}
              </button>
            </>
          )}
        </div>
        <div className="flex items-center gap-1.5 pr-[15px]">
          <button
            title="Discovery fog"
            aria-label="Discovery fog"
            aria-pressed={atlas.fog}
            onClick={atlas.toggle}
            className={`rounded-md border px-2 py-1 ${atlas.fog ? "border-violet-400/60 bg-violet-950 text-violet-200" : "border-neutral-700 text-neutral-400"}`}
          >
            <svg
              width="16"
              height="16"
              viewBox="0 0 24 24"
              fill="none"
              stroke="currentColor"
              strokeWidth="1.6"
              strokeLinecap="round"
            >
              <path d="M5 13a4 4 0 0 1 .8-7.9 6 6 0 0 1 11.4 1.2A3.5 3.5 0 0 1 19 13M3 16h14m-10 4h14" />
            </svg>
          </button>
          <BTTooltip
            tooltip={showQuestsPanel ? "Hide Quest Panel" : "Show Quest Panel"}
          >
            <button
              onClick={() => setShowQuestsPanel(!showQuestsPanel)}
              className="flex items-center px-2 py-1 text-xs border border-neutral-800 rounded-md bg-black text-gray-300 hover:bg-neutral-900 transition-colors"
            >
              <svg
                xmlns="http://www.w3.org/2000/svg"
                fill="none"
                viewBox="0 0 24 24"
                strokeWidth={1.5}
                stroke="currentColor"
                className="w-4 h-4"
              >
                <path
                  strokeLinecap="round"
                  strokeLinejoin="round"
                  d={
                    showQuestsPanel
                      ? "m18.75 4.5-7.5 7.5 7.5 7.5m-6-15L5.25 12l7.5 7.5"
                      : "m5.25 4.5 7.5 7.5-7.5 7.5m6-15 7.5 7.5-7.5 7.5"
                  }
                />
              </svg>
            </button>
          </BTTooltip>
          {isAreaRegionsEnabled && !showRealmOverview && !showingFrontiers && (
            <>
              <BTTooltip
                tooltip={
                  showAreaRegions
                    ? "Hide area boundaries"
                    : "Show area boundaries"
                }
              >
                <button
                  onClick={() => setShowAreaRegions(!showAreaRegions)}
                  className={`flex items-center gap-1 px-2 py-1 text-xs border border-neutral-800 rounded-md transition-colors ${
                    showAreaRegions
                      ? "bg-neutral-900 text-btgold hover:bg-neutral-700"
                      : "bg-black text-gray-300 hover:bg-neutral-900"
                  }`}
                >
                  <svg
                    xmlns="http://www.w3.org/2000/svg"
                    fill="none"
                    viewBox="0 0 24 24"
                    strokeWidth={1.5}
                    stroke="currentColor"
                    className="w-4 h-4"
                  >
                    <path
                      strokeLinecap="round"
                      strokeLinejoin="round"
                      d="M9 6.75V15m6-6v8.25m.503 3.498 4.875-2.437c.381-.19.622-.58.622-1.006V4.82c0-.836-.88-1.38-1.628-1.006l-3.869 1.934c-.317.159-.69.159-1.006 0L9.503 3.252a1.125 1.125 0 0 0-1.006 0L3.622 5.689C3.24 5.88 3 6.27 3 6.695V19.18c0 .836.88 1.38 1.628 1.006l3.869-1.934c.317-.159.69-.159 1.006 0l4.994 2.497c.317.158.69.158 1.006 0Z"
                    />
                  </svg>
                </button>
              </BTTooltip>
              <BTTooltip
                tooltip={
                  showAreaLabels ? "Hide area labels" : "Show area labels"
                }
              >
                <button
                  onClick={() => setShowAreaLabels(!showAreaLabels)}
                  className={`flex items-center gap-1 px-2 py-1 text-xs border border-neutral-800 rounded-md transition-colors ${
                    showAreaLabels
                      ? "bg-neutral-900 text-btgold hover:bg-neutral-700"
                      : "bg-black text-gray-300 hover:bg-neutral-900"
                  }`}
                >
                  <svg
                    xmlns="http://www.w3.org/2000/svg"
                    fill="none"
                    viewBox="0 0 24 24"
                    strokeWidth={1.5}
                    stroke="currentColor"
                    className="w-4 h-4"
                  >
                    <path
                      strokeLinecap="round"
                      strokeLinejoin="round"
                      d="M9.568 3H5.25A2.25 2.25 0 0 0 3 5.25v4.318c0 .597.237 1.17.659 1.591l9.581 9.581c.699.699 1.78.872 2.607.33a18.095 18.095 0 0 0 5.223-5.223c.542-.827.369-1.908-.33-2.607L11.16 3.66A2.25 2.25 0 0 0 9.568 3Z"
                    />
                    <path
                      strokeLinecap="round"
                      strokeLinejoin="round"
                      d="M6 6h.008v.008H6V6Z"
                    />
                  </svg>
                </button>
              </BTTooltip>
            </>
          )}

          <Menu as="div" className="relative inline-block text-left z-[10000]">
            <div className="inline-flex items-center justify-end gap-1 text-white translate-y-[2px]">
              <button
                className="flex items-center text-neutral-400 hover:text-white transition-colors"
                onClick={(e) => {
                  e.stopPropagation();
                  e.preventDefault();
                  if (showRealmOverview || showingFrontiers) {
                    const playerZone = playerZones.find(
                      (z) => z.ZoneID === playerInfo?.zoneId,
                    );
                    if (playerZone) {
                      onSelectMap(playerZone);
                    } else {
                      setOverrideMapZone(undefined);
                      setShowRealmOverview(false);
                    }
                  } else {
                    setOverrideMapZone(undefined);
                  }
                }}
              >
                <svg
                  xmlns="http://www.w3.org/2000/svg"
                  fill="none"
                  viewBox="0 0 24 24"
                  strokeWidth={1}
                  stroke="currentColor"
                  className="size-5"
                >
                  <path
                    strokeLinecap="round"
                    strokeLinejoin="round"
                    d="M15 10.5a3 3 0 1 1-6 0 3 3 0 0 1 6 0Z"
                  />
                  <path
                    strokeLinecap="round"
                    strokeLinejoin="round"
                    d="M19.5 10.5c0 7.142-7.5 11.25-7.5 11.25S4.5 17.642 4.5 10.5a7.5 7.5 0 1 1 15 0Z"
                  />
                </svg>
              </button>
              <MenuButton className="inline-flex items-center gap-0.5 text-sm leading-none text-neutral-200 hover:text-white transition-colors">
                <span className="whitespace-nowrap">
                  {currentMap?.ZoneName || "Not set"}
                </span>
                <svg
                  xmlns="http://www.w3.org/2000/svg"
                  fill="none"
                  viewBox="0 0 24 24"
                  strokeWidth={1.5}
                  stroke="currentColor"
                  className="ml-1 w-4 h-4"
                >
                  <path
                    strokeLinecap="round"
                    strokeLinejoin="round"
                    d="m19.5 8.25-7.5 7.5-7.5-7.5"
                  />
                </svg>
              </MenuButton>
            </div>
            <MenuItems
              className={`absolute ${showQuestsPanel ? "left-0" : "right-0"} mt-2 w-[400px] h-[350px] overflow-y-hidden origin-top-right divide-y divide-gray-100 rounded-md bg-neutral-800 border border-2 border-neutral-600 shadow-lg ring-1 ring-black/5 focus:outline-none`}
            >
              <div className="px-1 py-1 text-white flex justify-start items-start">
                {(() => {
                  const categories = {
                    "Main Land": playerZones.filter(
                      (zone) => zone.ZoneType === "normal" || !zone.ZoneType,
                    ),
                    Frontiers: playerZones.filter(
                      (zone) => zone.ZoneType === "frontiers",
                    ),
                    "Capital City": playerZones.filter(
                      (zone) => zone.ZoneType === "capital",
                    ),
                    Dungeons: playerZones.filter(
                      (zone) => zone.ZoneType === "dungeon",
                    ),
                  };

                  return Object.entries(categories).map(
                    ([categoryName, zones]) => {
                      if (zones.length === 0) return null;

                      return (
                        <div key={categoryName} className="mb-2 w-[120px]">
                          <div className="text-btgold font-semibold text-xs px-1 border-b border-neutral-600 pb-1">
                            {categoryName}
                          </div>
                          {categoryName === "Frontiers" && (
                            <MenuItem>
                              {({}) => (
                                <button
                                  className="w-full mb-px px-1 text-xs text-left hover-text-btgold"
                                  onClick={() =>
                                    onSelectMap({
                                      ZoneID: 0,
                                      ZoneName: "Overview",
                                      Realm: playerInfo?.realm || 0,
                                      OffsetX: 0,
                                      OffsetY: 0,
                                      RegionID: 0,
                                      ZoneType: "frontiers",
                                    })
                                  }
                                >
                                  Overview
                                </button>
                              )}
                            </MenuItem>
                          )}
                          {zones.map((map: MapZone) => (
                            <MenuItem key={map.ZoneName}>
                              {({}) => (
                                <button
                                  className="whitespace-nowrap w-full mb-px px-1 text-xs text-left hover-text-btgold"
                                  onClick={() => onSelectMap(map)}
                                >
                                  {map.ZoneName}
                                </button>
                              )}
                            </MenuItem>
                          ))}
                        </div>
                      );
                    },
                  );
                })()}
              </div>
            </MenuItems>
          </Menu>
        </div>
      </div>
      <Menu as="div" className="absolute bottom-2 left-2 z-[9999]">
        <BTTooltip tooltip="Map settings">
          <MenuButton
            className="settings-icon-button"
            aria-label="Map settings"
          >
            <svg
              xmlns="http://www.w3.org/2000/svg"
              fill="none"
              viewBox="0 0 24 24"
              strokeWidth={1.5}
              stroke="currentColor"
              className="size-3.5 text-[#9c9590]"
            >
              <path
                strokeLinecap="round"
                strokeLinejoin="round"
                d="M9.594 3.94c.09-.542.56-.94 1.11-.94h2.593c.55 0 1.02.398 1.11.94l.213 1.281c.063.374.313.686.652.855.08.04.159.083.237.127.325.183.72.2 1.04.006l1.102-.661a1.125 1.125 0 0 1 1.45.262l1.296 2.244c.25.433.162.982-.21 1.316l-.966.87c-.28.252-.395.638-.335 1.01a6.806 6.806 0 0 1 0 1.5c-.06.372.055.758.335 1.01l.966.87c.372.334.46.883.21 1.316l-1.296 2.244a1.125 1.125 0 0 1-1.45.262l-1.102-.661c-.32-.194-.715-.177-1.04.006a6.5 6.5 0 0 1-.237.127c-.339.169-.589.481-.652.855l-.213 1.281c-.09.542-.56.94-1.11.94h-2.594c-.55 0-1.019-.398-1.11-.94l-.213-1.281c-.063-.374-.313-.686-.652-.855a6.5 6.5 0 0 1-.237-.127c-.325-.183-.72-.2-1.04-.006l-1.102.661a1.125 1.125 0 0 1-1.45-.262l-1.296-2.244a1.125 1.125 0 0 1 .21-1.316l.966-.87c.28-.252.395-.638.335-1.01a6.806 6.806 0 0 1 0-1.5c.06-.372-.055-.758-.335-1.01l-.966-.87a1.125 1.125 0 0 1-.21-1.316L4.9 5.81a1.125 1.125 0 0 1 1.45-.262l1.102.661c.32.194.715.177 1.04-.006.078-.044.157-.087.237-.127.339-.169.589-.481.652-.855l.213-1.281Z"
              />
              <path
                strokeLinecap="round"
                strokeLinejoin="round"
                d="M15 12a3 3 0 1 1-6 0 3 3 0 0 1 6 0Z"
              />
            </svg>
          </MenuButton>
        </BTTooltip>
        <MenuItems className="absolute left-0 bottom-10 w-[330px] max-h-[460px] overflow-y-auto origin-bottom-left rounded-md bg-neutral-900 border-2 border-neutral-600 shadow-lg ring-1 ring-black/5 focus:outline-none p-3 text-white">
          <div className="pb-2 border-b border-neutral-800">
            <DAoCCheckbox
              key={`quests-${showQuestsPanel}`}
              defaultValue={showQuestsPanel}
              onToggled={setShowQuestsPanel}
              containerClassName="text-sm"
            >
              <span className="ysabeauBold">Show Quests Panel</span>
            </DAoCCheckbox>
            <DAoCCheckbox
              key={`my-quests-${onlyShowMyQuests}`}
              defaultValue={onlyShowMyQuests}
              onToggled={setOnlyShowMyQuests}
              containerClassName="mt-2 text-sm"
            >
              <span className="ysabeauBold">Only Show My Quests</span>
            </DAoCCheckbox>
            <DAoCCheckbox
              key={`all-quests-${showAllQuests}`}
              defaultValue={showAllQuests}
              onToggled={setShowAllQuests}
              containerClassName="mt-2 text-sm"
            >
              <span className="ysabeauBold">Show All Quests (Grey)</span>
            </DAoCCheckbox>
            <DAoCCheckbox
              key={`monster-threat-${showMonsterThreat}`}
              defaultValue={showMonsterThreat}
              onToggled={setShowMonsterThreat}
              containerClassName="mt-2 text-sm"
            >
              <span className="ysabeauBold">Show Monster Threat</span>
            </DAoCCheckbox>
            <DAoCCheckbox
              key={`grey-named-${hideGreyNamed}`}
              defaultValue={hideGreyNamed}
              onToggled={setHideGreyNamed}
              containerClassName="mt-2 text-sm"
            >
              <span className="ysabeauBold">Hide Grey Named</span>
            </DAoCCheckbox>
            <DAoCCheckbox
              key={`town-names-${showTownNames}`}
              defaultValue={showTownNames}
              onToggled={setShowTownNames}
              containerClassName="mt-2 text-sm"
            >
              <span className="ysabeauBold">Show Town Names</span>
            </DAoCCheckbox>
            <DAoCCheckbox
              key={`keep-names-${showKeepNames}`}
              defaultValue={showKeepNames}
              onToggled={setShowKeepNames}
              containerClassName="mt-2 text-sm"
            >
              <span className="ysabeauBold">Show Keep Names</span>
            </DAoCCheckbox>
            <DAoCCheckbox
              key={`dungeon-names-${showDungeonNames}`}
              defaultValue={showDungeonNames}
              onToggled={setShowDungeonNames}
              containerClassName="mt-2 text-sm"
            >
              <span className="ysabeauBold">Show Dungeon Names</span>
            </DAoCCheckbox>
            <DAoCCheckbox
              key={`grid-${showGrid}`}
              defaultValue={showGrid}
              onToggled={setShowGrid}
              containerClassName="mt-2 text-sm"
            >
              <span className="ysabeauBold">Show Grid</span>
            </DAoCCheckbox>
            {showGrid && (
              <div className="mt-1 pl-6">
                <MapSettingSlider
                  label="Grid Spacing"
                  value={gridSpacing}
                  valueLabel={`${Math.round(gridSpacing / 1000)}k`}
                  min={MIN_MAP_GRID_INTERVAL}
                  max={MAX_MAP_GRID_INTERVAL}
                  step={MAP_GRID_INTERVAL_STEP}
                  onChange={setGridSpacing}
                />
              </div>
            )}
          </div>
          <div className="pt-2">
            <div className="mb-2 flex items-center justify-between gap-2">
              <div className="ysabeauBold text-xs uppercase text-neutral-400">
                Markers
              </div>
              <button
                className="border border-neutral-700 bg-black px-2 py-0.5 text-xs text-btgold hover:bg-neutral-800"
                onClick={() => setAllMarkersVisible(!areAllMarkersVisible)}
              >
                {areAllMarkersVisible ? "Hide All" : "Show All"}
              </button>
            </div>
            <div className="grid grid-cols-2 gap-x-3 gap-y-2">
              {configurableMarkerTypes.map((type) => (
                <DAoCCheckbox
                  key={`${type}-${isMarkerTypeVisible(type)}`}
                  defaultValue={isMarkerTypeVisible(type)}
                  onToggled={(visible) => setMarkerTypeVisible(type, visible)}
                  containerClassName="text-xs min-w-0"
                >
                  <span className="truncate">{markerTypeLabels[type]}</span>
                </DAoCCheckbox>
              ))}
            </div>
          </div>
        </MenuItems>
      </Menu>
    </>
  );
};

export default MapControls;
