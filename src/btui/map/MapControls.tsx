import { Menu, MenuButton, MenuItem, MenuItems } from "@headlessui/react";
import Tooltip from "rc-tooltip";
import { MapZone } from "../../models/MapZone";
import { isAreaRegionsEnabled } from "./MapConstants";

interface MapControlsProps {
  showingFrontiers: boolean;
  showRealmOverview: boolean;
  playerInfo: any;
  currentMap: MapZone | undefined;
  showQuestsPanel: boolean;
  setShowQuestsPanel: (value: boolean) => void;
  showAreaRegions: boolean;
  setShowAreaRegions: (value: boolean) => void;
  showAreaLabels: boolean;
  setShowAreaLabels: (value: boolean) => void;
  setShowRealmOverview: (value: boolean) => void;
  setOverrideMapZone: (zone: MapZone | undefined) => void;
  onSelectMap: (map: MapZone) => void;
  playerZones: MapZone[];
  centerOverviewOnPlayer: () => void;
}

const MapControls: React.FC<MapControlsProps> = ({
  showingFrontiers,
  showRealmOverview,
  playerInfo,
  currentMap,
  showQuestsPanel,
  setShowQuestsPanel,
  showAreaRegions,
  setShowAreaRegions,
  showAreaLabels,
  setShowAreaLabels,
  setShowRealmOverview,
  setOverrideMapZone,
  onSelectMap,
  playerZones,
  centerOverviewOnPlayer: _centerOverviewOnPlayer,
}) => {
  return (
    <div className="flex justify-between items-center px-2 bg-black rounded-t-md">
      <div className="flex justify-start items-center gap-2">
        {showingFrontiers ? (
          <button
            className="ysabeauBold"
            onClick={() => setShowRealmOverview(true)}
          >
            Frontiers
          </button>
        ) : (
          <>
            <button
              className="ysabeauBold"
              onClick={() => setShowRealmOverview(true)}
            >
              {playerInfo?.regionName}
            </button>
            <div>&gt;</div>
            <button className="whitespace-nowrap">
              {currentMap?.ZoneName}
            </button>
          </>
        )}
      </div>
      <div className="flex justify-end items-center gap-2">
        {isAreaRegionsEnabled && !showRealmOverview && !showingFrontiers && (
          <>
            <Tooltip
              overlayClassName="pop-in pointer-events-none"
              destroyTooltipOnHide={true}
              placement="top"
              trigger={["hover"]}
              overlay={
                <div className="px-2 py-1 bg-black text-white">
                  Toggle Area Boundaries
                </div>
              }
            >
              <button
                onClick={() => setShowAreaRegions(!showAreaRegions)}
                className={`flex items-center gap-1 px-2 py-1 text-xs border border-neutral-800 rounded-md transition-colors ${
                  showAreaRegions
                    ? "bg-neutral-900 text-yellow-500 hover:bg-neutral-700"
                    : "bg-black text-gray-300 hover:bg-neutral-900"
                }`}
                title={
                  showAreaRegions
                    ? "Hide area boundaries"
                    : "Show area boundaries"
                }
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
            </Tooltip>
            <Tooltip
              overlayClassName="pop-in pointer-events-none"
              destroyTooltipOnHide={true}
              placement="top"
              trigger={["hover"]}
              overlay={
                <div className="px-2 py-1 bg-black text-white">
                  Toggle Area Labels
                </div>
              }
            >
              <button
                onClick={() => setShowAreaLabels(!showAreaLabels)}
                className={`flex items-center gap-1 px-2 py-1 text-xs border border-neutral-800 rounded-md transition-colors ${
                  showAreaLabels
                    ? "bg-neutral-900 text-yellow-500 hover:bg-neutral-700"
                    : "bg-black text-gray-300 hover:bg-neutral-900"
                }`}
                title={showAreaLabels ? "Hide area labels" : "Show area labels"}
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
            </Tooltip>
          </>
        )}

        <button
          onClick={() => setShowQuestsPanel(!showQuestsPanel)}
          className={`flex items-center gap-1 px-2 py-1 text-xs border border-neutral-800 rounded-md transition-colors ${
            showQuestsPanel
              ? "bg-neutral-900 text-gray-300 hover:bg-neutral-700"
              : "bg-black text-yellow-500 hover:bg-neutral-900"
          }`}
          title={showQuestsPanel ? "Hide quests panel" : "Show quests panel"}
        >
          {showQuestsPanel ? (
            <>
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
                  d="M18.75 19.5l-7.5-7.5 7.5-7.5m-6 15L5.25 12l7.5-7.5"
                />
              </svg>
              <span className="ysabeauBold">Hide Quests</span>
            </>
          ) : (
            <>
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
                  d="M11.25 4.5l7.5 7.5-7.5 7.5m-6-15l7.5 7.5-7.5 7.5"
                />
              </svg>
              <span className="ysabeauBold">Show Quests</span>
            </>
          )}
        </button>
        <div className="">
          <Menu as="div" className="relative inline-block text-left z-[9999]">
            <div className="inline-flex bg-blafck   mb-1 pl-2 py-1 w-[200px] text-right justify-end items-center rounded-md text-white focus:outline-none focus-visible:ring-2 focus-visible:ring-white/75">
              <button
                className="mr-2"
                onClick={(e) => {
                  e.stopPropagation();
                  e.preventDefault();
                  if (showRealmOverview || showingFrontiers) {
                    // Switch directly to the player's current zone instead of
                    // just panning within the overview.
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
                  className="size-6"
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
              <MenuButton className="min-w-[100px] inline-flex justify-end items-center">
                <div className="whitespace-nowrap">
                  {currentMap?.ZoneName || "Not set"}
                </div>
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
                          <div className="text-yellow-400 font-semibold text-xs px-1 border-b border-neutral-600 pb-1">
                            {categoryName}
                          </div>
                          {categoryName === "Frontiers" && (
                            <MenuItem>
                              {({}) => (
                                <button
                                  className={`w-full mb-pxf px-1 text-xs text-left hover:text-yellow-500`}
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
                                  className={`whitespace-nowrap w-full mb-px px-1 text-xs text-left hover:text-yellow-500`}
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
    </div>
  );
};

export default MapControls;
