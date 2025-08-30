import "./../../btui/shared.css";
import "./../../btui/components/tooltip.css";
import "react-toastify/dist/ReactToastify.css";
import { getCurrentWebviewWindow } from "@tauri-apps/api/webviewWindow";
import BTUIWindow from "../components/BTUIWindow";
import { Fragment, useEffect, useMemo, useRef, useState } from "react";
import { MapZone } from "../../models/MapZone";
import { Menu, MenuButton, MenuItem, MenuItems, Transition } from "@headlessui/react";
import UIMapMarker from "../components/MapMarker";
import { MapMarker } from "../../models/Quest";
import { usePlayerInfo } from "../../hooks/usePlayerInfo";
import { WindowType } from "../../util";

// Define the position and scale of a map
interface MapPosition {
    x: number;
    y: number;
}

// Define a region as a collection of zones
interface MapRegion {
    name: string;
    id: number;
    zones: MapZone[];
}

function GameMap() {
    const SIZE = {
        Width: 1000,
        Height: 657,
    };

    const mapContainerRef = useRef<HTMLDivElement>(null);
    // Fixed position for the map - no panning
    const [mapPosition] = useState<MapPosition>({ x: 0, y: 0 });
    const [selectedZone, setSelectedZone] = useState<MapZone | null>(null);
    const [hoveredZone, setHoveredZone] = useState<MapZone | null>(null);
    const [showAllZones, setShowAllZones] = useState(true);
    const [mapMarkers] = useState<MapMarker[]>([]);
    const { playerInfo } = usePlayerInfo();

    // Define the regions and zones
    const regions: MapRegion[] = useMemo(() => {
        const regions: MapRegion[] = [];

        // Realm 1 - Albion
        regions.push({
            name: "Albion",
            id: 1,
            zones: [
                {
                    name: "Avalon Marsh",
                    regionId: 239,
                    id: 9,
                    realm: 1,
                    hasMapFile: true,
                    color: "daoc-green",
                },
                {
                    name: "Black Mtns. North",
                    regionId: 239,
                    id: 3,
                    realm: 1,
                    hasMapFile: true,
                    color: "daoc-green",
                },
                {
                    name: "Black Mtns. South",
                    regionId: 239,
                    id: 2,
                    realm: 1,
                    hasMapFile: true,
                    color: "daoc-green",
                },
                {
                    name: "Camelot Hills",
                    regionId: 239,
                    id: 0,
                    realm: 1,
                    hasMapFile: true,
                    color: "daoc-green",
                },
                {
                    name: "Campacorentin Forest",
                    regionId: 239,
                    id: 8,
                    realm: 1,
                    hasMapFile: true,
                    color: "daoc-green",
                },
                {
                    name: "Cornwall",
                    regionId: 239,
                    id: 6,
                    realm: 1,
                    hasMapFile: true,
                    color: "daoc-green",
                },
                {
                    name: "Dartmoor",
                    regionId: 239,
                    id: 4,
                    realm: 1,
                    hasMapFile: true,
                    color: "daoc-green",
                },
                {
                    name: "Forest Sauvage",
                    regionId: 239,
                    id: 11,
                    realm: 1,
                    hasMapFile: true,
                    color: "daoc-green",
                },
                {
                    name: "Hadrian's Wall",
                    regionId: 239,
                    id: 15,
                    realm: 1,
                    hasMapFile: true,
                    color: "daoc-green",
                },
                {
                    name: "Llyn Barfog",
                    regionId: 239,
                    id: 7,
                    realm: 1,
                    hasMapFile: true,
                    color: "daoc-green",
                },
                {
                    name: "Lyonesse",
                    regionId: 239,
                    id: 10,
                    realm: 1,
                    hasMapFile: true,
                    color: "daoc-green",
                },
                {
                    name: "Pennine Mountains",
                    regionId: 239,
                    id: 14,
                    realm: 1,
                    hasMapFile: true,
                    color: "daoc-green",
                },
                {
                    name: "Salisbury Plains",
                    regionId: 239,
                    id: 1,
                    realm: 1,
                    hasMapFile: true,
                    color: "daoc-green",
                },
                {
                    name: "Snowdonia",
                    regionId: 239,
                    id: 12,
                    realm: 1,
                    hasMapFile: true,
                    color: "daoc-green",
                },
            ],
        });

        // Realm 2 - Midgard
        regions.push({
            name: "Midgard",
            id: 2,
            zones: [
                {
                    name: "East Svealand",
                    regionId: 240,
                    id: 101,
                    realm: 2,
                    hasMapFile: true,
                    color: "daoc-blue",
                },
                {
                    name: "Gotar",
                    regionId: 240,
                    id: 103,
                    realm: 2,
                    hasMapFile: true,
                    color: "daoc-blue",
                },
                {
                    name: "Jamtland Mountains",
                    regionId: 240,
                    id: 113,
                    realm: 2,
                    hasMapFile: true,
                    color: "daoc-blue",
                },
                {
                    name: "Jordheim",
                    regionId: 240,
                    id: 120,
                    realm: 2,
                    hasMapFile: true,
                    color: "daoc-blue",
                },
                {
                    name: "Malmohus",
                    regionId: 240,
                    id: 116,
                    realm: 2,
                    hasMapFile: true,
                    color: "daoc-blue",
                },
                {
                    name: "Muspelheim",
                    regionId: 240,
                    id: 104,
                    realm: 2,
                    hasMapFile: true,
                    color: "daoc-blue",
                },
                {
                    name: "Myrkwood Forest",
                    regionId: 240,
                    id: 105,
                    realm: 2,
                    hasMapFile: true,
                    color: "daoc-blue",
                },
                {
                    name: "Odin's Gate",
                    regionId: 240,
                    id: 115,
                    realm: 2,
                    hasMapFile: true,
                    color: "daoc-blue",
                },
                {
                    name: "Raumarik",
                    regionId: 240,
                    id: 108,
                    realm: 2,
                    hasMapFile: true,
                    color: "daoc-blue",
                },
                {
                    name: "Skona Ravine",
                    regionId: 240,
                    id: 106,
                    realm: 2,
                    hasMapFile: true,
                    color: "daoc-blue",
                },
                {
                    name: "Uppland",
                    regionId: 240,
                    id: 111,
                    realm: 2,
                    hasMapFile: true,
                    color: "daoc-blue",
                },
                {
                    name: "Vale of Mularn",
                    regionId: 240,
                    id: 100,
                    realm: 2,
                    hasMapFile: true,
                    color: "daoc-blue",
                },
                {
                    name: "Vanern Swamp",
                    regionId: 240,
                    id: 107,
                    realm: 2,
                    hasMapFile: true,
                    color: "daoc-blue",
                },
                {
                    name: "West Svealand",
                    regionId: 240,
                    id: 102,
                    realm: 2,
                    hasMapFile: true,
                    color: "daoc-blue",
                },
                {
                    name: "Yggdra Forest",
                    regionId: 240,
                    id: 112,
                    realm: 2,
                    hasMapFile: true,
                    color: "daoc-blue",
                },
            ],
        });

        // Realm 3 - Hibernia
        regions.push({
            name: "Hibernia",
            id: 3,
            zones: [
                {
                    name: "Bog of Cullen",
                    regionId: 241,
                    id: 205,
                    realm: 3,
                    hasMapFile: true,
                    color: "daoc-red",
                },
                {
                    name: "Breifine",
                    regionId: 241,
                    id: 212,
                    realm: 3,
                    hasMapFile: true,
                    color: "daoc-red",
                },
                {
                    name: "Cliffs of Moher",
                    regionId: 241,
                    id: 203,
                    realm: 3,
                    hasMapFile: true,
                    color: "daoc-red",
                },
                {
                    name: "Connacht",
                    regionId: 241,
                    id: 207,
                    realm: 3,
                    hasMapFile: true,
                    color: "daoc-red",
                },
                {
                    name: "Cruachan Gorge",
                    regionId: 241,
                    id: 211,
                    realm: 3,
                    hasMapFile: true,
                    color: "daoc-red",
                },
                {
                    name: "Cursed Forest",
                    regionId: 241,
                    id: 208,
                    realm: 3,
                    hasMapFile: true,
                    color: "daoc-red",
                },
                {
                    name: "Emain Macha",
                    regionId: 241,
                    id: 214,
                    realm: 3,
                    hasMapFile: true,
                    color: "daoc-red",
                },
                {
                    name: "Lough Derg",
                    regionId: 241,
                    id: 200,
                    realm: 3,
                    hasMapFile: true,
                    color: "daoc-red",
                },
                {
                    name: "Lough Gur",
                    regionId: 241,
                    id: 204,
                    realm: 3,
                    hasMapFile: true,
                    color: "daoc-red",
                },
                {
                    name: "Mount Collory",
                    regionId: 241,
                    id: 210,
                    realm: 3,
                    hasMapFile: true,
                    color: "daoc-red",
                },
                {
                    name: "Shannon Estuary",
                    regionId: 241,
                    id: 202,
                    realm: 3,
                    hasMapFile: true,
                    color: "daoc-red",
                },
                {
                    name: "Sheeroe Hills",
                    regionId: 241,
                    id: 216,
                    realm: 3,
                    hasMapFile: true,
                    color: "daoc-red",
                },
                {
                    name: "Silvermine Mts.",
                    regionId: 241,
                    id: 201,
                    realm: 3,
                    hasMapFile: true,
                    color: "daoc-red",
                },
                {
                    name: "Valley of Bri Leith",
                    regionId: 241,
                    id: 206,
                    realm: 3,
                    hasMapFile: true,
                    color: "daoc-red",
                },
            ],
        });

        return regions;
    }, []);

    // Get the current player's region
    const currentRegion = useMemo(() => {
        if (!playerInfo || !playerInfo.realm) return regions[0]; // Default to first region
        return regions.find((r) => r.id === playerInfo.realm) || regions[0];
    }, [playerInfo, regions]);

    // Set the initial selected zone based on player's current zone
    useEffect(() => {
        if (playerInfo && playerInfo.zoneId) {
            const playerZone = currentRegion.zones.find((z) => z.id === playerInfo.zoneId);
            if (playerZone) {
                setSelectedZone(playerZone);
            } else {
                // If player's zone is not found, default to the first zone in the region
                setSelectedZone(currentRegion.zones[0]);
            }
        } else {
            // Default to the first zone in the region if player info is not available
            setSelectedZone(currentRegion.zones[0]);
        }
    }, [playerInfo, currentRegion]);

    // Helper function to get the map file name for a zone
    const getZoneMapFileName = (zone: MapZone): string => {
        if (!zone.hasMapFile) {
            return "zonemissing_2048";
        }
        let zoneIdStr = zone.id.toString();
        if (zone.id < 10) {
            zoneIdStr = "00" + zoneIdStr;
        } else if (zone.id < 100) {
            zoneIdStr = "0" + zoneIdStr;
        }
        return `zone${zoneIdStr}_2048`;
    };

    // Toggle between showing all zones and a single zone
    const toggleZoneView = () => {
        // If we're currently showing all zones and toggling to single zone view,
        // make sure we have a selected zone
        if (showAllZones && !selectedZone && currentRegion.zones.length > 0) {
            setSelectedZone(currentRegion.zones[0]);
        }
        setShowAllZones(!showAllZones);
    };

    // No mouse handlers for dragging since panning is disabled

    // Handle mouse wheel for zooming
    const handleWheel = (e: React.WheelEvent) => {
        e.preventDefault();

        // If wheel is scrolled up (negative deltaY), zoom in to single zone view
        // If wheel is scrolled down (positive deltaY), zoom out to all zones view
        if (e.deltaY > 0) {
            // Zoom out - show all zones
            setShowAllZones(true);
        } else if (e.deltaY < 0 && showAllZones) {
            // Zoom in - if we have a selected zone, show it
            if (selectedZone) {
                setShowAllZones(false);
            }
        }
    };

    // Calculate the position of each zone in the region view
    const getZonePosition = (_zone: MapZone, index: number): { top: number; left: number } => {
        // This is a simplified positioning algorithm
        // In a real implementation, you would want to position zones based on their actual geographical relation

        // For this example, we'll arrange zones in a grid pattern
        const zonesPerRow = 4;
        const row = Math.floor(index / zonesPerRow);
        const col = index % zonesPerRow;

        // Base position for the grid
        const baseLeft = 50;
        const baseTop = 50;

        // Size of each zone in the grid
        const zoneWidth = 150;
        const zoneHeight = 150;

        // Calculate position with some overlap
        return {
            left: baseLeft + col * (zoneWidth * 0.8),
            top: baseTop + row * (zoneHeight * 0.8),
        };
    };

    // Render the zone maps
    const renderZoneMaps = () => {
        if (showAllZones) {
            // Render all zones in the region
            return currentRegion.zones.map((zone, index) => {
                const position = getZonePosition(zone, index);
                const isSelected = selectedZone?.id === zone.id;
                const isHovered = hoveredZone?.id === zone.id;

                return (
                    <div
                        key={zone.id}
                        className={`absolute transition-all duration-200 cursor-pointer ${
                            isSelected ? "z-10" : "z-1"
                        } ${isHovered ? "brightness-110" : ""}`}
                        style={{
                            top: `${position.top}px`,
                            left: `${position.left}px`,
                            width: "150px",
                            height: "150px",
                            border: isSelected
                                ? "2px solid yellow"
                                : "1px solid rgba(255,255,255,0.3)",
                            borderRadius: "5px",
                            overflow: "hidden",
                            transform: `scale(${isSelected ? 1.1 : 1})`,
                            boxShadow: isSelected ? "0 0 10px rgba(255, 255, 0, 0.5)" : "none",
                        }}
                        onClick={() => {
                            setSelectedZone(zone);
                            setShowAllZones(false);
                        }}
                        onMouseEnter={() => setHoveredZone(zone)}
                        onMouseLeave={() => setHoveredZone(null)}
                    >
                        <img
                            src={`/client/maps/${getZoneMapFileName(zone)}.jpg`}
                            alt={zone.name}
                            className="w-full h-full object-cover"
                        />
                        <div className="absolute bottom-0 left-0 right-0 bg-black bg-opacity-70 p-1 text-xs text-white">
                            {zone.name}
                        </div>
                    </div>
                );
            });
        } else {
            // Render only the selected zone
            if (!selectedZone) return null;

            return (
                <div
                    className="absolute"
                    style={{
                        top: "50%",
                        left: "50%",
                        width: "588px",
                        height: "588px",
                        transform: "translate(-50%, -50%)",
                        border: "2px solid rgba(255,255,255,0.3)",
                        borderRadius: "5px",
                        overflow: "hidden",
                    }}
                >
                    <img
                        src={`/client/maps/${getZoneMapFileName(selectedZone)}.jpg`}
                        alt={selectedZone.name}
                        className="w-full h-full object-cover"
                    />

                    {/* Render map markers for the selected zone */}
                    {mapMarkers
                        .filter((marker) => marker.zoneId === selectedZone.id)
                        .map((marker) => (
                            <UIMapMarker
                                key={marker.id}
                                marker={marker}
                                setSelectedMarker={() => {}}
                            />
                        ))}
                </div>
            );
        }
    };

    return (
        <BTUIWindow
            width={SIZE.Width}
            height={SIZE.Height}
            type={WindowType.Journal}
            containerClassName={`bg_152p w-[${SIZE.Width}px] h-[${SIZE.Height}px] w-[1000px] h-[657px]`}
        >
            <div id="mainBTUI">
                <div className="pl-[15px] pr-[15px] select-none pt-[15px] select-none overflow-y-auto text-white text-base flex flex-col justify-start items-start gap-4">
                    <button
                        data-tauri-drag-region
                        className="absolute left-[0px] top-0 w-[20px] h-[20px] cursor-move"
                    ></button>
                    <button
                        onClick={() => getCurrentWebviewWindow().hide()}
                        className="absolute right-[0px] top-0 w-[30px] h-[30px]"
                    ></button>

                    <div className="flex justify-start items-start gap-2 w-full ysabeau">
                        <div className="border border-black border-opacity-50 rounded-md w-full">
                            <div className="flex justify-between items-center px-2 bg-black rounded-t-md">
                                <div className="text-center ysabeauBold text-lg">
                                    {showAllZones
                                        ? `${currentRegion.name} Region`
                                        : selectedZone?.name || "Map"}
                                </div>

                                <Menu as="div" className="relative inline-block text-left z-10">
                                    <div>
                                        <MenuButton className="inline-flex bg-blafck mb-1 pl-2 py-1 w-[200px] text-right justify-end items-center rounded-md text-white focus:outline-none focus-visible:ring-2 focus-visible:ring-white/75">
                                            <div>{currentRegion.name}</div>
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
                                    {/* <Transition
                  key={'transition-frag-gamemap'}
                    as="div"
                    enter="transition ease-out duration-100"
                    enterFrom="transform opacity-0 scale-95"
                    enterTo="transform opacity-100 scale-100"
                    leave="transition ease-in duration-75"
                    leaveFrom="transform opacity-100 scale-100"
                    leaveTo="transform opacity-0 scale-95"
                  > */}
                                    <MenuItems className="data-enter:transition data-enter:ease-out data-enter:duration-100 data-enterFrom:transform data-enterFrom:opacity-0 data-enterFrom:scale-95 absolute left-0 mt-2 w-32 origin-top-left divide-y divide-gray-100 rounded-md bg-neutral-800 border border-2 border-neutral-600 shadow-lg ring-1 ring-black/5 focus:outline-none">
                                        <div className="px-1 py-1 text-white">
                                            {regions.map((region) => (
                                                <MenuItem key={region.name}>
                                                    {({}) => (
                                                        <button
                                                            className="w-full mb-2 text-xs text-left hover:text-yellow-500"
                                                            onClick={() => {
                                                                // Switch to the selected region
                                                                const firstZone = region.zones[0];
                                                                setSelectedZone(firstZone);
                                                                // No need to reset map position as panning is disabled
                                                                setShowAllZones(false); // Show single zone view
                                                            }}
                                                        >
                                                            {region.name}
                                                        </button>
                                                    )}
                                                </MenuItem>
                                            ))}
                                        </div>
                                    </MenuItems>
                                    {/* </Transition> */}
                                </Menu>
                            </div>

                            <div
                                ref={mapContainerRef}
                                className="w-full h-[588px] bg-black relative overflow-hidden"
                                // No mouse event handlers for dragging
                                onWheel={handleWheel}
                            >
                                <div
                                    className="absolute transition-transform duration-100"
                                    style={{
                                        transform: `translate(${mapPosition.x}px, ${mapPosition.y}px)`,
                                        transformOrigin: "0 0",
                                    }}
                                >
                                    {renderZoneMaps()}
                                </div>

                                {/* Map instructions */}
                                <div className="absolute bottom-2 right-2 bg-black bg-opacity-70 p-2 rounded text-xs text-white">
                                    <p>Click on a zone to select it</p>
                                    <p>Use mousewheel to zoom in/out</p>
                                    <button
                                        onClick={toggleZoneView}
                                        className="mt-2 px-2 py-1 bg-gray-700 hover:bg-gray-600 rounded text-white"
                                    >
                                        {showAllZones ? "Show Single Zone" : "Show All Zones"}
                                    </button>
                                </div>
                            </div>
                        </div>
                    </div>
                </div>
            </div>
        </BTUIWindow>
    );
}

export default GameMap;
