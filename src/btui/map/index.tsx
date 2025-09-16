import "./../shared.css";
import "./../components/tooltip.css";
import { useEntityInfluences } from "../../hooks/useEntityInfluences";
import regionData from "../../data/region_data.json";
import staticMapMarkers from "../../data/static_map_markers.json";

import "react-toastify/dist/ReactToastify.css";
import { getCurrentWebviewWindow } from "@tauri-apps/api/webviewWindow";
import BTUIWindow from "../components/BTUIWindow";
import { useEffect, useMemo, useRef, useState } from "react";
import BoringCheckbox from "../components/BoringCheckbox";
import { useGetQuests } from "../../hooks/useGetQuests";
import { MessageType } from "../../websockets/MessageType";
import DetailedQuest from "../components/DetailedQuest";
import { usePlayerInventory } from "../../hooks/usePlayerInventory";
import { getConLevel, WindowType } from "../../util";
import { QuestCategory } from "../journal";
import { usePlayerInfo } from "../../hooks/usePlayerInfo";
import { MapZone } from "../../models/MapZone";
import { Menu, MenuButton, MenuItem, MenuItems } from "@headlessui/react";
import UIMapMarker, { MapMarkerType } from "../components/MapMarker";
import { MapMarker, Quest, QuestStep } from "../../models/Quest";
import { useInterval } from "../../hooks/useInterval";
import {
    getEchoesOfZone,
    getLootRecommendations,
    LootRecommendation,
    requestDynamicMapUpdate,
    ZoneEchoMob,
} from "../api/player";
import { useListen } from "../../hooks/useListen";
import SelectedMapMarker from "../components/SelectedMapMarker";
import { findCentralZone } from "../utils/findCentralZone";
import { LogicalSize } from "@tauri-apps/api/dpi";
import { isInExecutable } from "../../http/http";
import DetailedQuestNew from "../components/DetailedQuestNew";
import Tooltip from "rc-tooltip";
import { useLocalStorage } from "@uidotdev/usehooks";
import ThidrankiParticipation from "../components/ThidrankiParticipation";

// Lazy loading component for zone images
interface LazyZoneImageProps {
    zoneImageUrl: string;
    zoneName: string;
    className?: string;
    style?: React.CSSProperties;
}

const LazyZoneImage: React.FC<LazyZoneImageProps> = ({ zoneImageUrl, className, style }) => {
    const [isLoaded, setIsLoaded] = useState(false);
    const [isInView, setIsInView] = useState(false);
    const imgRef = useRef<HTMLDivElement>(null);

    useEffect(() => {
        const observer = new IntersectionObserver(
            ([entry]) => {
                if (entry.isIntersecting) {
                    setIsInView(true);
                    observer.disconnect();
                }
            },
            { threshold: 0.1, rootMargin: "100px" }, // Start loading 100px before the element comes into view
        );

        if (imgRef.current) {
            observer.observe(imgRef.current);
        }

        return () => observer.disconnect();
    }, []);

    useEffect(() => {
        if (isInView && !isLoaded) {
            const img = new Image();
            img.onload = () => setIsLoaded(true);
            img.onerror = () => setIsLoaded(true); // Still mark as loaded even if error to prevent infinite loading
            img.src = zoneImageUrl;
        }
    }, [isInView, isLoaded, zoneImageUrl]);

    return (
        <div
            ref={imgRef}
            className={className}
            style={{
                ...style,
                backgroundImage: isLoaded ? `url('${zoneImageUrl}')` : "none",
                backgroundColor: isLoaded ? "transparent" : "#1a1a1a", // Dark placeholder background
            }}
        >
            {!isLoaded && (
                <div className="w-full h-full flex items-center justify-center text-xs text-gray-400">
                    {isInView ? "Loading..." : ""}
                </div>
            )}
        </div>
    );
};

//type RealmXZones = Map<number, Map<number, MapZone>>;

const FULL_SIZE = {
    Width: 1000,
    Height: 657,
};

const ONLY_MAP_SIZE = {
    Width: 610,
    Height: 657,
};
function Map() {
    const { quests, refetchQuests, isFetching, isFetched } = useGetQuests();
    const { setEntityInfluences, getInfluence, refetchEntityInfluences } = useEntityInfluences();
    // Fetch entity influences data when component loads
    useEffect(() => {
        refetchEntityInfluences();
    }, []);
    // const [showingFrontiers, setShowingFrontiers] = useLocalStorage("showingFrontiers", false);

    const [selectedQuestId, setSelectedQuestId] = useState<number>(-1);
    const [showRealmOverview, setShowRealmOverview] = useState(false);

    const [stateMarkers, setStateMarkers] = useState<MapMarker[]>([]);
    const [customRightSide, setCustomRightSide] = useState<string>("");

    //const stateMarkers = useClientStore((state) => state.stateMarkers);
    //const setStateMarkers = useClientStore((state) => state.setStateMarkers);

    console.log("[Map] Wehave quests", quests);
    /*
  const [questCategories, setQuestCategories] = useState<QuestCategory[]>([{
    name: "Test",
    quests: []
  }]);*/
    const [onlyShowMyQuests, setOnlyShowMyQuests] = useState(false);
    const [showQuestsPanel, setShowQuestsPanel] = useState(true);

    useEffect(() => {
        if (isInExecutable()) {
            getCurrentWebviewWindow().setSize(new LogicalSize(windowSize.Width, windowSize.Height));
        }
        /*
if (!showQuestsPanel) {
  getCurrentWebviewWindow().setSize(new LogicalSize(windowSize.Width, windowSize.Height))

} else {

  getCurrentWebviewWindow().setSize(new LogicalSize(windowSize.Width, windowSize.Height))
}*/
    }, [showQuestsPanel]);

    const windowSize = useMemo(() => {
        if (showQuestsPanel) {
            return FULL_SIZE;
        } else {
            return ONLY_MAP_SIZE;
        }
    }, [showQuestsPanel]);

    /*
const visibleCategories = useMemo(() => {

  return questCategories.filter(c => c.quests.some(q => !onlyShowMyQuests || q.playerHas));
}, [onlyShowMyQuests, questCategories]);*/

    const questCategories = useMemo(() => {
        if (quests) {
            for (let quest of quests) {
                quest.name = quest.name.replace("Introduction to ", "");
                for (let step of quest.steps) {
                    step.description = step.description.replace("Quest Goal: ", "");
                }
            }
            let newCategories: QuestCategory[] = [];
            for (let quest of quests) {
                if (onlyShowMyQuests && !quest.playerHas) continue;

                let category = newCategories.find((c) => c.name === quest.category);
                if (!category) {
                    category = {
                        name: quest.category,
                        quests: [],
                    };
                    newCategories.push(category);
                }
                category.quests.push({ ...quest });
            }
            console.log("[Map] newCategories", newCategories);

            return newCategories;
        } else {
            return [];
        }
    }, [quests, onlyShowMyQuests]);

    const onWebsocketMessage = (_message: any) => {};

    /*
const questCategories_old: QuestCategory[] = [
  {
    name: "Introduction",
    icon: (
      <img src="/icon.png" className="w-6 h-6" />
    ),
    quests: [
      {
        name: "Welcome",
        isComplete: true,
        steps: [
          {
            text: "Find Desben",
            isComplete: true,
          },
          {
            text: "Kill 4 Tomte Bastards",
            isComplete: false,
            showProgressBar: true
          },
          {
            text: "Kill Njessi. You need to understand what happens what lorem dipsum happens You need to understand what happens what lorem dipsum happens You need to understand what happens what lorem dipsum happens You need to understand what happens what lorem dipsum happens ",
            isComplete: false,
          }
        ]
      },
      {
        name: "Pick a Craftskill",
        isComplete: false,
        steps: [],
      },
      {
        name: "Enhancing",
        isComplete: false,
        steps: [],
        isLocked: true
      }
    ]
  },
  {
    name: "Journal",
    icon: (
      <svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" strokeWidth={1.5} stroke="rgb(185, 185, 185)" className="size-5">
        <path strokeLinecap="round" strokeLinejoin="round" d="M12 6.042A8.967 8.967 0 0 0 6 3.75c-1.052 0-2.062.18-3 .512v14.25A8.987 8.987 0 0 1 6 18c2.305 0 4.408.867 6 2.292m0-14.25a8.966 8.966 0 0 1 6-2.292c1.052 0 2.062.18 3 .512v14.25A8.987 8.987 0 0 0 18 18a8.967 8.967 0 0 0-6 2.292m0-14.25v14.25" />
      </svg>
    ),
    quests: [
      {
        name: "Explore Lough Derg",
        isComplete: true,
        steps: [
          {
            text: "Talk to Desben",
            isComplete: true,
          },
        ]
      },
      {
        name: "Darkness Falls",
        isComplete: true,
        steps: [
          {
            text: "Talk to Desben",
            isComplete: true,
          },
        ]
      },
    ]
  }
]*/

    const [echoesOfZone, setEchoesOfZone] = useState<ZoneEchoMob[]>([]);
    const [lootRecommendations, setLootRecommendations] = useState<LootRecommendation[]>([]);
    const [lootRecommendationsMapMarkers, setLootRecommendationsMapMarkers] = useState<MapMarker[]>(
        [],
    );

    useEffect(() => {
        if (customRightSide === "echoes") {
            getEchoesOfZone(playerInfo?.zoneId || 0).then((data) => {
                console.log("[Map] echoes of zone", data);
                setEchoesOfZone(data.items);
            });
        }
        if (customRightSide === "loot") {
            getLootRecommendations(playerInfo?.zoneId || 0).then((data) => {
                console.log("[Map] loot recommendations of zone", data);
                setLootRecommendations(data.items);

                let markers = [];
                for (let item of data.items) {
                    let marker: MapMarker = {
                        id: `loot_recommendation_${item.mobName}`,
                        name: item.mobName,
                        type: MapMarkerType.LootRecommendation,
                        x: item.x,
                        y: item.y,
                        metadata: {
                            item: item.item,
                        },
                    };
                    markers.push(marker);
                }
                setLootRecommendationsMapMarkers(markers);
            });
        }
    }, [customRightSide]);

    const { inventoryItems } = usePlayerInventory();
    if (questCategories?.length === 0) {
        //return (<div>loading</div>)
    }
    const heatmapCanvas = useRef<HTMLCanvasElement>(null);

    const heatmapWidth = 588;
    const heatmapHeight = 588;

    const drawHeatmap = () => {
        const canvas = heatmapCanvas.current;
        if (!canvas) {
            console.error("[Map] No heatmap canvas found");
            return;
        }
        const ctx = canvas.getContext("2d");
        if (!ctx) {
            console.error("[Map] No heatmap ctx found");
            return;
        }

        // Clear canvas
        ctx.clearRect(0, 0, canvas.width, canvas.height);

        let markers = quests?.flatMap((a) => a.markers) || [];
        console.log("[Map] heatmap markers for " + currentMap?.name, markers);
        markers = markers.filter(
            (a) =>
                a.zoneId === currentMap?.id &&
                a.type === MapMarkerType.QuestStepGoal &&
                a.id === `quest_step_goal_${selectedQuest?.currentStepId}`,
        );

        console.log("[Map] heatmap markers for 22" + currentMap?.name, markers);
        const points = markers.map((marker) => {
            return {
                x: heatmapWidth * (marker.x / 65536),
                y: heatmapHeight * (marker.y / 65536),
                value: 1,
            };
        });
        const intensity = 0.5;
        const radius = 25;
        const blur = 50;

        // Create off-screen canvas for the heatmap
        const offCanvas = document.createElement("canvas");
        offCanvas.width = heatmapWidth;
        offCanvas.height = heatmapHeight;
        const offCtx = offCanvas.getContext("2d");
        if (!offCtx) {
            console.error("[Map] No offscreen ctx found");
            return;
        }

        for (let i = 0; i < points.length; i++) {
            const point = points[i];
            const centerX = point.x;
            const centerY = point.y;
            const pointIntensity = point.value * intensity;

            // Create radial gradient
            const gradient = offCtx.createRadialGradient(
                centerX,
                centerY,
                0,
                centerX,
                centerY,
                radius,
            );

            // Add color stops - using more intense colors for better visibility
            /*
gradient.addColorStop(0, `rgba(255, 0, 0, ${pointIntensity})`);
gradient.addColorStop(0.7, `rgba(255, 140, 0, ${pointIntensity * 0.8})`);
gradient.addColorStop(1, 'rgba(255, 255, 0, 0)');*/

            gradient.addColorStop(0, `rgba(255, 0, 0, ${pointIntensity})`);
            gradient.addColorStop(1, "rgba(255, 0, 0, 0)");

            // Draw the gradient
            offCtx.fillStyle = gradient;
            offCtx.beginPath();
            offCtx.arc(centerX, centerY, radius, 0, Math.PI * 2);
            offCtx.fill();
        }

        // Apply blur effect if specified
        if (blur > 0) {
            stackBlur(offCtx, 0, 0, heatmapWidth, heatmapWidth, blur);
        }

        // Apply color mapping to create the heatmap effect
        const imageData = offCtx.getImageData(0, 0, heatmapWidth, heatmapWidth);
        const data = imageData.data;

        for (let i = 0; i < data.length; i += 4) {
            const alpha = data[i + 3];
            if (alpha > 0) {
                // Map intensity to color spectrum (blue to red)
                const intensity = alpha / 255;

                // Apply red-only color mapping based on intensity
                // Using different shades of red for the heatmap
                const redValue = 155; // Red is always maximum
                const greenValue = 0; // No green component
                const blueValue = 0; // No blue component
                const opacityValue = Math.floor(255 * intensity); // Opacity based on intensity

                data[i] = redValue;
                data[i + 1] = greenValue;
                data[i + 2] = blueValue;
                data[i + 3] = opacityValue; // Set the alpha channel based on intensity
            }
        }

        // Draw the final heatmap to the visible canvas
        offCtx.putImageData(imageData, 0, 0);
        ctx.drawImage(offCanvas, 0, 0);
    };
    function stackBlur(
        ctx: any,
        x: number,
        y: number,
        width: number,
        height: number,
        radius: number,
    ) {
        if (radius < 1) return;

        const imageData = ctx.getImageData(x, y, width, height);
        const data = imageData.data;

        const div = 2 * radius + 1;
        const radiusPlus1 = radius + 1;

        for (let i = 0; i < 3; i++) {
            // Apply horizontal blur
            for (let y = 0; y < height; y++) {
                let sum = 0;
                const rowOffset = y * width * 4;

                // Initialize sum
                for (let j = -radius; j <= radius; j++) {
                    const xPos = Math.min(width - 1, Math.max(0, j));
                    sum += data[rowOffset + xPos * 4 + i];
                }

                // Blur horizontally
                for (let x = 0; x < width; x++) {
                    const currentPos = rowOffset + x * 4 + i;
                    data[currentPos] = sum / div;

                    // Remove leftmost pixel from sum
                    const removePos = Math.max(0, x - radiusPlus1) * 4 + rowOffset + i;
                    sum -= data[removePos];

                    // Add rightmost pixel to sum
                    const addPos = Math.min(width - 1, x + radius) * 4 + rowOffset + i;
                    sum += data[addPos];
                }
            }

            // Apply vertical blur
            for (let x = 0; x < width; x++) {
                let sum = 0;

                // Initialize sum
                for (let j = -radius; j <= radius; j++) {
                    const yPos = Math.min(height - 1, Math.max(0, j));
                    sum += data[(yPos * width + x) * 4 + i];
                }

                // Blur vertically
                for (let y = 0; y < height; y++) {
                    const currentPos = (y * width + x) * 4 + i;
                    data[currentPos] = sum / div;

                    // Remove topmost pixel from sum
                    const removePos = (Math.max(0, y - radiusPlus1) * width + x) * 4 + i;
                    sum -= data[removePos];

                    // Add bottommost pixel to sum
                    const addPos = (Math.min(height - 1, y + radius) * width + x) * 4 + i;
                    sum += data[addPos];
                }
            }
        }

        ctx.putImageData(imageData, x, y);
    }

    const { playerInfo, setPlayerInfo } = usePlayerInfo();

    const realmXZones: MapZone[] = useMemo(() => {
        const zones: MapZone[] = [];

        const addZone = (
            realm: number,
            zoneId: number,
            regionId: number,
            name: string,
            minLevel: number,
        ) => {
            //const zoneIdStr = zoneId.toString().padStart(3, "0");
            // const mapPath = `wwwroot/client/maps/zone${zoneIdStr}_2048.jpg`;

            let color = "";
            let con = getConLevel(minLevel, playerInfo?.level || 1);
            if (con >= 3) {
                color = "daoc-purple";
            } else if (con === 2) {
                color = "daoc-red";
            } else if (con === 1) {
                color = "daoc-orange";
            } else if (con === 0) {
                color = "daoc-yellow";
            } else if (con === -1) {
                color = "daoc-blue";
            } else if (con === -2) {
                color = "daoc-green";
            } else {
                color = "daoc-gray";
            }
            const zone: MapZone = {
                name,
                id: zoneId,
                realm: realm,
                color,
                hasMapFile: true, // Simulated value, can be adjusted
                regionId: regionId,
            };

            zones.push(zone);
        };
        addZone(0, 299, 238, "Frontiers", 1);
        addZone(0, 299, 238, "Thidranki", 1);

        // Realm 1
        addZone(1, 9, 239, "Avalon Marsh", 1);
        addZone(1, 3, 239, "Black Mtns. North", 4);
        addZone(1, 2, 239, "Black Mtns. South", 1);
        addZone(1, 0, 239, "Camelot Hills", 1);
        addZone(1, 8, 239, "Campacorentin Forest", 1);
        addZone(1, 6, 239, "Cornwall", 12);
        addZone(1, 4, 239, "Dartmoor", 36);
        addZone(1, 11, 239, "Forest Sauvage", 13);
        addZone(1, 15, 239, "Hadrian's Wall", 33);
        addZone(1, 7, 239, "Llyn Barfog", 18);
        addZone(1, 10, 239, "Lyonesse", 32);
        addZone(1, 14, 239, "Pennine Mountains", 37);
        addZone(1, 1, 239, "Salisbury Plains", 5);
        addZone(1, 12, 239, "Snowdonia", 24);
        addZone(1, 26, 239, "Camelot", 1);

        // Realm 2
        addZone(2, 101, 239, "East Svealand", 1);
        addZone(2, 103, 239, "Gotar", 1);
        addZone(2, 113, 239, "Jamtland Mountains", 28);
        addZone(2, 120, 239, "Jordheim", 1);
        addZone(2, 116, 239, "Malmohus", 40);
        addZone(2, 104, 239, "Muspelheim", 20);
        addZone(2, 105, 239, "Myrkwood Forest", 15);
        addZone(2, 115, 239, "Odin's Gate", 25);
        addZone(2, 108, 239, "Raumarik", 43);
        addZone(2, 106, 239, "Skona Ravine", 40);
        addZone(2, 111, 239, "Uppland", 21);
        addZone(2, 100, 239, "Vale of Mularn", 1);
        addZone(2, 107, 239, "Vanern Swamp", 35);
        addZone(2, 102, 239, "West Svealand", 10);
        addZone(2, 112, 239, "Yggdra Forest", 23);
        addZone(2, 126, 239, "Vendo Caverns", 19);
        addZone(2, 125, 239, "Spindelhalla", 35);
        addZone(2, 120, 239, "Jordheim", 19);

        // Realm 3
        addZone(3, 205, 239, "Bog of Cullen", 21);
        addZone(3, 212, 239, "Breifine", 41);
        addZone(3, 203, 239, "Cliffs of Moher", 15);
        addZone(3, 207, 239, "Connacht", 1);
        addZone(3, 211, 239, "Cruachan Gorge", 20);
        addZone(3, 208, 239, "Cursed Forest", 49);
        addZone(3, 214, 239, "Emain Macha", 1);
        addZone(3, 200, 239, "Lough Derg", 1);
        addZone(3, 204, 239, "Lough Gur", 16);
        addZone(3, 210, 239, "Mount Collory", 21);
        addZone(3, 202, 239, "Shannon Estuary", 1);
        addZone(3, 216, 239, "Sheeroe Hills", 39);
        addZone(3, 201, 239, "Silvermine Mts.", 2);
        addZone(3, 206, 239, "Valley of Bri Leith", 10);
        addZone(3, 209, 239, "Tir Na Nog", 10);

        console.log("[Map] Got maps again");
        return zones;
    }, [playerInfo]); // only compute once on mount

    useEffect(() => {
        // let saved = localStorage.getItem("current_map");
        // if (saved) {
        //     let parsed: MapZone = JSON.parse(saved);
        //     onSelectMap(parsed);
        // }
    }, []);

    const [overrideMapZone, setOverrideMapZone] = useState<MapZone | undefined>(undefined);
    const [selectedMarker, setSelectedMarker] = useState<MapMarker | undefined>(undefined);
    const currentMap = useMemo(() => {
        if (overrideMapZone) {
            return overrideMapZone;
        }
        return realmXZones.find((a) => a.id === playerInfo?.zoneId);
    }, [overrideMapZone, playerInfo]);

    const showingFrontiers = currentMap?.name === "Frontiers";
    const selectedQuest: Quest | undefined = useMemo(() => {
        return quests?.find((a) => a.id === selectedQuestId);
    }, [selectedQuestId, quests]);

    const staticBTUIMarkers = useMemo(() => {
        const markers: MapMarker[] = [];
        for (const marker of staticMapMarkers) {
            if (marker.zoneID !== currentMap?.id && !showRealmOverview) continue;
            markers.push({
                id: marker.name,
                name: marker.name,
                type: MapMarkerType.Town,
                x: marker.mapZoneX,
                y: marker.mapZoneY,
                zoneId: marker.zoneID,
                imagePath: marker.image,
            });
        }
        return markers;
    }, [staticMapMarkers, currentMap, showRealmOverview]);
    const [allmapobjects] = useLocalStorage("allmapobjects", null);
    console.log("allmapobjects", allmapobjects);
    const mapMarkersToDraw = useMemo(() => {
        if (!quests) return [];

        console.log("[Map] currentMap changed to " + currentMap?.name + " - " + selectedQuestId);

        let markers: MapMarker[] = [];

        // Only add quest markers if we have a selected quest or no quest is selected
        if (selectedQuestId > 0) {
            // Only show markers for the selected quest
            const selectedQuest = quests.find((q) => q.id === selectedQuestId);
            if (selectedQuest) {
                for (let marker of selectedQuest.markers) {
                    if (marker.zoneId !== currentMap?.id && !showRealmOverview) continue;
                    if (marker.type === MapMarkerType.QuestStepGoal) continue;
                    if (marker.type === MapMarkerType.QuestFinish) {
                        if (!selectedQuest.isComplete || !selectedQuest.playerHas) continue;
                    }
                    markers.push(marker);
                }
            }
        } else {
            // No quest selected, show all quest markers
            console.log("Trying to show markers, currently in map " + currentMap?.name);
            for (let quest of quests) {
                for (let marker of quest.markers) {
                    if (marker.zoneId !== currentMap?.id && !showRealmOverview) continue;
                    if (marker.type === MapMarkerType.QuestStepGoal) continue;
                    if (marker.type === MapMarkerType.QuestFinish) {
                        if (!quest.isComplete || !quest.playerHas) continue;
                    }
                    markers.push(marker);
                }
            }
        }

        // Add state markers (these are not quest-specific)
        for (const marker of stateMarkers) {
            if (marker.zoneId !== currentMap?.id && !showRealmOverview) continue;
            markers.push(marker);
        }

        // Add static markers (towns, etc.)
        markers.push(...staticBTUIMarkers);
        if (allmapobjects) {
            let serverMapMarkers = allmapobjects as MapMarker[];
            if (currentMap?.name === "Frontiers") {
                serverMapMarkers = serverMapMarkers;
            } else {
                serverMapMarkers = serverMapMarkers.filter((a) => a.zoneId === currentMap?.id);
            }
            markers.push(...serverMapMarkers);
        }
        if (lootRecommendationsMapMarkers) {
            markers.push(...lootRecommendationsMapMarkers);
        }

        console.log("[Map] mapMarkersToDraw - stateMarkers", stateMarkers);
        console.log("[Map] mapMarkersToDraw for map " + currentMap?.name, markers);
        console.log("allmapobjects dd", allmapobjects);
        return markers;
    }, [
        quests,
        currentMap,
        selectedQuestId,
        stateMarkers,
        showRealmOverview,
        customRightSide,
        allmapobjects,
        lootRecommendationsMapMarkers,
    ]);

    useEffect(() => {
        drawHeatmap();
    }, [quests, currentMap, selectedQuestId]);

    const getCurrentMapFileName = () => {
        if (!currentMap) {
            console.error("[Map] No current map found");
            return "";
        }
        if (!currentMap.hasMapFile) {
            return "zonemissing_2048";
        }
        let zoneIdStr = currentMap.id.toString();
        if (currentMap.id < 10) {
            zoneIdStr = "00" + zoneIdStr;
        } else if (currentMap.id < 100) {
            zoneIdStr = "0" + zoneIdStr;
        }
        return `zone${zoneIdStr}_2048`;
        //var zoneData = State.RealmXZones[State.PlayerInfo.realm].Where(a => a.Key == CurrentMapZoneId).FirstOrDefault();
    };
    const onSelectMap = (map: MapZone) => {
        console.log("[Map] Selected map", map);
        setOverrideMapZone(map);
        setShowRealmOverview(false);
        setMapTransform(defaultTransform);
        //localStorage.setItem("current_map", JSON.stringify(map));
    };

    const onSelectQuest = (quest: Quest) => {
        // Clear the selected marker when selecting a new quest

        setSelectedMarker(undefined);
        setSelectedQuestId(quest.id);
        if (quest.markers?.length > 0) {
            const playerZoneData = realmXZones.find((a) => a.id === playerInfo?.zoneId);
            if (quest.markers.some((a) => a.zoneId === playerZoneData?.id)) {
                setOverrideMapZone(playerZoneData);
            } else {
                const map = realmXZones.find((a) => a.id === quest.markers[0].zoneId);
                if (map) {
                    setOverrideMapZone(map);
                }
            }
        }
    };

    const onSelectMarker = (marker: MapMarker) => {
        if (marker.questId) {
            setSelectedQuestId(marker.questId);
        } else {
            setSelectedMarker(marker);
        }
    };

    const playerZones = useMemo(() => {
        return realmXZones.filter((a) => a.realm === playerInfo?.realm || a.realm === 0);
    }, [playerInfo?.realm, realmXZones]);

    // Use effect to track component mount state
    const [isMapMounted, setIsMapMounted] = useState(true);

    // Effect to set mounted state to false when component unmounts
    useEffect(() => {
        return () => {
            setIsMapMounted(false);
        };
    }, []);

    // Only run the interval when the map is mounted
    useInterval(
        () => {
            if (isMapMounted) {
                requestDynamicMapUpdate();
            }
        },
        isMapMounted ? 5000 : null,
    );
    const handlebtwebsocketmessage = async (wspayload: any) => {
        console.debug(`[Map] got btwsmsg of ${JSON.stringify(wspayload)}`);
        const message = wspayload.payload;
        console.log(`[Map] Workaround received new message`, message);

        if (message.Type === MessageType.RefetchQuests) {
            console.log("[Map] refetching quests");
            refetchQuests().then((_) => {
                console.log("[Map] Quests successfully refetched!!");
                console.log("[Map] refetched quests", quests);
            });
        } else if (message.Type == MessageType.UpdateQuestProgress) {
            console.log("[Map] updating quest progress", message);
            refetchQuests();
        } else if (message.Type == MessageType.UpdateMapObjects) {
            console.log("[Map] updating map objects", message);
            console.log("[Map] message.Data;", message.Data);

            const markers = message.Data;

            // Use functional update to ensure we always have the latest state
            setStateMarkers((prevMarkers) => {
                console.log(
                    "[Map] update markers currently we have " +
                        prevMarkers.length +
                        " stateMarkers",
                    markers,
                );

                const newStateMarkers = [...prevMarkers];
                for (const marker of markers) {
                    let existingMarker = newStateMarkers.find((m) => m.id === marker.id);
                    if (!existingMarker) {
                        newStateMarkers.push(marker);
                    } else {
                        existingMarker.x = marker.x;
                        existingMarker.y = marker.y;
                        existingMarker.zoneId = marker.zoneId;
                        existingMarker.type = marker.type;
                        existingMarker.name = marker.name;
                    }
                    console.log("[Map] updated marker to " + marker.x + "," + marker.y);
                }
                console.log("[Map] newStateMarkers", newStateMarkers);
                return newStateMarkers;
            });
        } else if (message.Type == MessageType.PlayerInfo) {
            console.debug("[Map] PlayerInfo: ", message.Data);
            setPlayerInfo(message.Data);
            renderMap();
        } else if (message.Type == MessageType.AllMapObjects) {
            console.log("[Map] AllMapObjects", message.Data);
            const markers = message.Data;

            // Use functional update to ensure we always have the latest state
            setStateMarkers((prevMarkers) => {
                console.log("[Map] AllMapObjects - update markers", markers);

                const newStateMarkers = [...prevMarkers];
                for (const marker of markers) {
                    let existingMarker = newStateMarkers.find((m) => m.id === marker.id);
                    if (!existingMarker) {
                        newStateMarkers.push(marker);
                    } else {
                        existingMarker.x = marker.x;
                        existingMarker.y = marker.y;
                        existingMarker.zoneId = marker.zoneId;
                        existingMarker.type = marker.type;
                        existingMarker.name = marker.name;
                    }
                    console.log("[Map] AllMapObjects - updated marker");
                }
                console.log("[Map] AllMapObjects - newStateMarkers", newStateMarkers);
                return newStateMarkers;
            });
        } else if (message.Type == MessageType.EntityInfluences) {
            console.log("[Map] EntityInfluences", message.Data);
            setEntityInfluences(message.Data);
        }
    };
    useListen("btwebsocketmessage", handlebtwebsocketmessage);

    // State for panning and zooming
    const defaultTransform = { x: -413, y: 262, scale: 0.176 };
    const [mapTransform, setMapTransform] = useState(defaultTransform); // Start with 1.5x zoom
    const [isDragging, setIsDragging] = useState(false);
    const [dragStart, setDragStart] = useState({ x: 0, y: 0 });
    const [dragDistance, setDragDistance] = useState(0); // Track total drag distance to distinguish between click and drag
    const mapContainerRef = useRef<HTMLDivElement>(null);

    // Handle mouse down for panning
    const handleMouseDown = (e: React.MouseEvent) => {
        setIsDragging(true);
        setDragStart({ x: e.clientX, y: e.clientY });
        setDragDistance(0); // Reset drag distance on new drag
    };

    // Handle mouse move for panning
    const handleMouseMove = (e: React.MouseEvent) => {
        if (!isDragging) return;

        const dx = e.clientX - dragStart.x;
        const dy = e.clientY - dragStart.y;

        // Update total drag distance
        setDragDistance((prev) => prev + Math.sqrt(dx * dx + dy * dy));

        setMapTransform((prev) => ({
            ...prev,
            x: prev.x + dx,
            y: prev.y + dy,
        }));

        setDragStart({ x: e.clientX, y: e.clientY });
    };

    // Handle mouse up to stop panning
    const handleMouseUp = () => {
        setIsDragging(false);
    };

    // Handle mouse leave to stop panning
    const handleMouseLeave = () => {
        setIsDragging(false);
    };

    // Handle wheel event for zooming
    const handleWheel = (e: React.WheelEvent) => {
        e.preventDefault();

        // Get mouse position relative to the map container
        const rect = mapContainerRef.current?.getBoundingClientRect();
        if (!rect) return;

        const mouseX = e.clientX - rect.left;
        const mouseY = e.clientY - rect.top;

        // Calculate zoom factor (smaller value for smoother zooming)
        const zoomFactor = e.deltaY > 0 ? 0.9 : 1.1;

        //const newScale = Math.max(0.5, Math.min(8, mapTransform.scale * zoomFactor));

        // Limit zoom level between 0.10 and 1
        const newScale = Math.max(0.1, Math.min(1, mapTransform.scale * zoomFactor));

        // Calculate new position to zoom toward mouse cursor
        const scaleChange = newScale / mapTransform.scale;
        const newX = mouseX - (mouseX - mapTransform.x) * scaleChange;
        const newY = mouseY - (mouseY - mapTransform.y) * scaleChange;

        setMapTransform({
            x: newX,
            y: newY,
            scale: newScale,
        });
    };
    const getMarkerWidth = (marker: MapMarker) => {
        if (marker.type === MapMarkerType.MainPlayer) {
            return 100;
        }
        return 50;
    };

    console.log("mapMarkersToDraw", mapMarkersToDraw);
    const renderMap = () => {
        if (showRealmOverview || currentMap?.name === "Frontiers") {
            if (!playerInfo?.realm) {
                return <div>You are realm 0, no map found</div>;
            }
            const playerRegion = regionData[playerInfo.realm.toString() as keyof typeof regionData];

            const playerRegionData = playerRegion.Zones;
            const allZones = Object.values(regionData).flatMap((region) => region.Zones);
            for (let key of Object.keys(regionData)) {
                for (let i = 0; i < regionData[key as keyof typeof regionData].Zones.length; i++) {
                    const rr: any = regionData[key as keyof typeof regionData].Zones[i];
                    rr.Realm = parseInt(key);
                }
            }
            const zonesToShow = showingFrontiers ? allZones : playerRegionData;
            console.log("allZones", allZones.length);
            console.log(JSON.stringify(playerRegionData));
            const centerZone = findCentralZone(zonesToShow);

            // Calculate the scaling factor to fit all zones within the 588x588 container
            // Find min and max coordinates to determine the bounding box
            const minX = Math.min(...zonesToShow.map((zone) => zone.OffsetX));
            const maxX = Math.max(...zonesToShow.map((zone) => zone.OffsetX));
            const minY = Math.min(...zonesToShow.map((zone) => zone.OffsetY));
            const maxY = Math.max(...zonesToShow.map((zone) => zone.OffsetY));

            //Zone blocks Odin's Gate transformed to 3247.5, 1792.5   offsets: 72, 70
            console.log(`minX ${minX}, maxX ${maxX}, minY ${minY}, maxY ${maxY}`, mapTransform);
            // Add padding to ensure zones aren't at the very edge
            const padding = 0;
            const contentWidth = maxX - minX;
            const contentHeight = maxY - minY;

            // Calculate scale factors for both dimensions and use the smaller one to maintain aspect ratio
            const scaleX = Math.floor((588 - padding * 2) / contentWidth);
            const scaleY = Math.floor((588 - padding * 2) / contentHeight);
            scaleX + scaleY;
            //const baseScale = Math.min(scaleX, scaleY);
            const baseScale = 588 / 8;

            // Function to transform zone coordinates to pixel positions, accounting for panning and zooming
            //const transformX = (x: number) => padding + (x - minX) * baseScale;
            //const transformY = (y: number) => padding + (y - minY) * baseScale;
            const transformX = (x: number) => padding + (x - minX) * baseScale;
            const transformY = (y: number) => padding + (y - minY) * baseScale;

            const transform = (zone: any) => {
                let x = transformX(zone.OffsetX);
                let y = transformY(zone.OffsetY);
                if (showingFrontiers && zone.Realm === 1) {
                    x = x - 100;
                    //  y = y - 100;
                }
                if (showingFrontiers && zone.Realm === 2) {
                    x = x + 200;
                    y = y - 4000;
                }
                if (showingFrontiers && zone.Realm === 3) {
                    x = x + 3200;
                    // y = y - 100;
                }
                if (showingFrontiers && zone.ZoneName === "Thidranki") {
                    x = x - 900;
                    y = y - 4000;
                }
                return { x, y };
            };

            return (
                <div
                    ref={mapContainerRef}
                    className="w-[588px] h-[588px] overflow-hidden cursor-grab"
                    style={{ position: "relative" }}
                    onMouseDown={handleMouseDown}
                    onMouseMove={handleMouseMove}
                    onMouseUp={handleMouseUp}
                    onMouseLeave={handleMouseLeave}
                    onWheel={handleWheel}
                >
                    {/* Map container with transform for panning and zooming */}
                    <div
                        className="absolute bg-transparent"
                        style={{
                            width: "100%",
                            height: "100%",
                            transform: `translate(${mapTransform.x}px, ${mapTransform.y}px) scale(${mapTransform.scale})`,
                            transformOrigin: "0 0",
                            transition: isDragging ? "none" : "transform 0.1s ease-out",
                            cursor: isDragging ? "grabbing" : "grab",
                        }}
                    >
                        {/* Removed connection lines between zones */}

                        {/* Draw zone images */}

                        {zonesToShow.map((zone: any) => {
                            if (showingFrontiers && !zone.IsFrontiers) {
                                return null;
                            }
                            let transformZone = transform(zone);
                            let x = transformZone.x;
                            let y = transformZone.y;
                            console.log(
                                `Zone blocks ${zone.ZoneName} transformed to ${transformZone.x}, ${transformZone.y}   offsets: ${zone.OffsetX}, ${zone.OffsetY}`,
                            );

                            const isCenter = zone.ZoneID === centerZone?.ZoneID;
                            isCenter;
                            // Format zone ID for image URL the same way getCurrentMapFileName does
                            let zoneIdStr = zone.ZoneID.toString();
                            if (zone.ZoneID < 10) {
                                zoneIdStr = "00" + zoneIdStr;
                            } else if (zone.ZoneID < 100) {
                                zoneIdStr = "0" + zoneIdStr;
                            }
                            const zoneImageUrl = `/client/maps/zone${zoneIdStr}_2048.jpg`;

                            // Calculate size based on scale to maintain relative proportions
                            // const zoneSize = Math.max(60, baseScale * 8); // Minimum size of 60px, scales with map
                            const zoneSize = 588;
                            return (
                                <div
                                    key={zone.ZoneID}
                                    className="absolute overflow-hidden cursor-pointer transition-all hover:brightness-110"
                                    style={{
                                        left: `${x}px`,
                                        top: `${y}px`,
                                        width: `${zoneSize}px`,
                                        height: `${zoneSize}px`,
                                        zIndex: 0, //isCenter ? 10 : 5,
                                        border: "none",
                                        outline: "none",
                                    }}
                                    title={zone.ZoneName}
                                    onClick={(e) => {
                                        e.stopPropagation(); // Prevent triggering parent's event handlers

                                        // Only trigger zone selection if the drag distance is small (indicating a click, not a drag)
                                        if (dragDistance < 5) {
                                            onSelectMap({
                                                id: zone.ZoneID,
                                                regionId: playerRegion.RegionID,
                                                name: zone.ZoneName,
                                                realm: playerInfo?.realm || 0,
                                                hasMapFile: true,
                                                color: "#FFFFFF",
                                            });
                                        }
                                    }}
                                >
                                    {/* Zone map image with lazy loading */}
                                    <LazyZoneImage
                                        zoneImageUrl={zoneImageUrl}
                                        zoneName={zone.ZoneName}
                                        className="w-full h-full"
                                        style={{
                                            backgroundSize: "cover",
                                            backgroundPosition: "center",
                                            border: "none",
                                        }}
                                    />
                                </div>
                            );
                        })}

                        {/* Render map markers in realm overview mode */}
                        {mapMarkersToDraw
                            .filter((marker) => {
                                // Find the zone this marker belongs to
                                const zone = playerRegionData.find(
                                    (zone) => zone.ZoneID === marker.zoneId,
                                );
                                if (
                                    (showingFrontiers || currentMap?.name === "Frontiers") &&
                                    !zone?.IsFrontiers
                                ) {
                                    //return null;
                                }
                                return zone !== undefined; // Only render markers that belong to a zone in this realm
                            })
                            .map((marker) => {
                                // Find the zone this marker belongs to
                                const zone = allZones.find((zone) => zone.ZoneID === marker.zoneId);
                                if (!zone) return null;

                                // Calculate the position based on the zone's position in the realm overview

                                let transformZone = transform(zone);
                                console.log(
                                    `Zone ${zone.ZoneName} transformed to ${transformZone.x}, ${transformZone.y}`,
                                );
                                let zoneX = transformZone.x;
                                let zoneY = transformZone.y;
                                // Calculate the relative position within the zone (normalized 0-1)
                                const relativeX = marker.x / 65536;
                                const relativeY = marker.y / 65536;

                                // Calculate the size of the zone representation
                                const zoneSize = Math.max(60, baseScale * 8);
                                console.log(
                                    `Marker ${
                                        marker.name
                                    } transformed to ${relativeX}, ${relativeY}, zoneSize ${zoneSize}, mapTransform.scale ${
                                        mapTransform.scale
                                    }, width ${40 * (mapTransform.scale / 8)}`,
                                );

                                // Calculate the marker position relative to the zone center
                                // Adjust by half the zone size to position within the zone boundaries
                                const adjustedX = zoneX + relativeX * zoneSize;
                                const adjustedY = zoneY + relativeY * zoneSize;

                                // const width = 100 / (8 / mapTransform.scale);
                                //   const width = 100 / 8; /// mapTransform.scale;

                                // const width = (40 * (mapTransform.scale / 8));

                                //  const width = 100 / 8;
                                const width = 40; // 100 / 16;
                                // Create a copy of the marker with adjusted coordinates for rendering
                                const adjustedMarker = {
                                    ...marker,
                                    x: (adjustedX * 65536) / 588, // Convert back to the coordinate system expected by UIMapMarker
                                    y: (adjustedY * 65536) / 588,
                                    // width: (40 * (mapTransform.scale / 8))
                                };

                                return (
                                    <div
                                        className="z-[5000] relative"
                                        key={`realm-overview-${marker.id}`}
                                    >
                                        <UIMapMarker
                                            marker={adjustedMarker}
                                            setSelectedMarker={() => onSelectMarker(marker)}
                                            width={width}
                                        />
                                    </div>
                                );
                            })}
                    </div>

                    {/* Zoom controls */}
                    <div className="absolute bottom-4 right-4 flex flex-col space-y-2 z-20">
                        <button
                            className="bg-gray-800 text-white w-8 h-8 rounded-md flex items-center justify-center hover:bg-gray-700"
                            onClick={() =>
                                setMapTransform((prev) => ({
                                    ...prev,
                                    scale: Math.min(5, prev.scale * 1.2),
                                }))
                            }
                        >
                            +
                        </button>
                        <button
                            className="bg-gray-800 text-white w-8 h-8 rounded-md flex items-center justify-center hover:bg-gray-700"
                            onClick={() =>
                                setMapTransform((prev) => ({
                                    ...prev,
                                    scale: Math.max(0.5, prev.scale / 1.2),
                                }))
                            }
                        >
                            -
                        </button>
                        <button
                            className="bg-gray-800 text-white w-8 h-8 rounded-md flex items-center justify-center hover:bg-gray-700"
                            onClick={() => setMapTransform({ x: 0, y: 0, scale: 1.5 })}
                            title="Reset View"
                        >
                            ↺
                        </button>
                    </div>
                </div>
            );
        }
        return (
            <div
                className="w-[588px] h-[588px] "
                style={{
                    backgroundImage: `url('/client/maps/${getCurrentMapFileName()}.jpg')`,
                    backgroundSize: "cover",
                    position: "relative",
                }}
            >
                {mapMarkersToDraw.map((marker) => (
                    <UIMapMarker
                        marker={marker}
                        setSelectedMarker={() => onSelectMarker(marker)}
                        width={getMarkerWidth(marker)}
                    />
                ))}
                <canvas
                    ref={heatmapCanvas}
                    style={{ zIndex: 20 }}
                    width="588"
                    height="588"
                    className="heatmap-canvas"
                ></canvas>
            </div>
        );
    };

    const zoneExploreProgress = useMemo(() => {
        if (!playerInfo?.exploreZones || !playerInfo.exploreZones[playerInfo.zoneId]) {
            return {
                percent: "0%",
                current: 0,
                max: 0,
            };
        }
        const percent = `${(
            (playerInfo.exploreZones[playerInfo.zoneId]?.current /
                playerInfo.exploreZones[playerInfo.zoneId]?.max) *
            100
        ).toFixed(0)}%`;
        const current = playerInfo.exploreZones[playerInfo.zoneId]?.current || 0;
        const max = playerInfo.exploreZones[playerInfo.zoneId]?.max || 0;
        return {
            percent,
            current,
            max,
        };
    }, [playerInfo]);

    return (
        <BTUIWindow
            width={windowSize.Width}
            height={windowSize.Height}
            type={WindowType.Journal}
            onWebsocketMessage={onWebsocketMessage}
            containerClassName={`bg_152p`}
            style={{ width: `${windowSize.Width}px`, height: `${windowSize.Height}px` }}
        >
            <div id="mainBTUI">
                <div
                    className={`pl-[15px] pr-[15px]  select-none pt-[15px] select-none  overflow-y-auto  text-white text-base flex flex-col justify-start items-start gap-4`}
                >
                    <button
                        data-tauri-drag-region
                        className="absolute left-[0px] top-0 w-[20px] h-[20px] cursor-move"
                    ></button>
                    <button
                        onClick={() => getCurrentWebviewWindow().minimize()}
                        className="absolute right-[0px] top-0 w-[30px] h-[30px]"
                    ></button>

                    <div className="flex justify-start items-start gap-2 w-full ysabeau">
                        <div
                            className={`border border-black border-opacity-50 rounded-md ${
                                !showQuestsPanel ? "w-full" : ""
                            }`}
                        >
                            <div className="flex justify-between items-center pr-2 bg-black rounded-t-md">
                                {/*
                <div className="text-center ysabeauBold text-lg ">Map - {mapMarkersToDraw?.length} markers</div>
                */}
                                <div className="flex justify-start items-center gap-2">
                                    {currentMap?.name === "Frontiers" ? (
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
                                            <button className="f">{currentMap?.name}</button>
                                        </>
                                    )}
                                </div>
                                <div className="flex justify-end items-center gap-2">
                                    <button
                                        onClick={() => setShowQuestsPanel((prev) => !prev)}
                                        className={`flex items-center gap-1 px-2 py-1 text-xs border border-neutral-800 rounded-md transition-colors ${
                                            showQuestsPanel
                                                ? "bg-neutral-900 text-gray-300 hover:bg-neutral-700"
                                                : "bg-black text-yellow-500 hover:bg-neutral-900"
                                        }`}
                                        title={
                                            showQuestsPanel
                                                ? "Hide quests panel"
                                                : "Show quests panel"
                                        }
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
                                        <Menu
                                            as="div"
                                            className="relative inline-block text-left z-10"
                                        >
                                            <div className="inline-flex bg-blafck   mb-1 pl-2 py-1 w-[200px] text-right justify-end items-center rounded-md text-white focus:outline-none focus-visible:ring-2 focus-visible:ring-white/75">
                                                <button
                                                    className="mr-2"
                                                    onClick={(e) => {
                                                        e.stopPropagation();
                                                        e.preventDefault();
                                                        setOverrideMapZone(undefined);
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
                                                    <div>{currentMap?.name || "Not set"}</div>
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
                                            <MenuItems className="absolute left-0 mt-2 w-32 origin-top-left divide-y divide-gray-100 rounded-md bg-neutral-800 border border-2 border-neutral-600 shadow-lg ring-1 ring-black/5 focus:outline-none">
                                                <div className="px-1 py-1 text-white ">
                                                    {playerZones.map((map: MapZone) => (
                                                        <MenuItem key={map.name}>
                                                            {({}) => (
                                                                <button
                                                                    className={`w-full mb-2 text-xs text-left  hover:text-yellow-500`}
                                                                    onClick={() => onSelectMap(map)}
                                                                >
                                                                    {map.name}
                                                                </button>
                                                            )}
                                                        </MenuItem>
                                                    ))}
                                                </div>
                                            </MenuItems>
                                            {/* </Transition> */}
                                        </Menu>
                                    </div>
                                </div>
                            </div>
                            {!playerInfo ? "Awaiting Player Info" : renderMap()}
                        </div>
                        {showQuestsPanel &&
                            (!selectedQuestId || selectedQuestId <= 0) &&
                            !customRightSide &&
                            !selectedMarker && (
                                <div className="bg-neutral-900 h-[570px] border border-black border-opacity-50 rounded-md w-[400px]">
                                    <div className="w-full flex justify-between mr-2 mb-2 bg-black rounded-t-md">
                                        <Tooltip
                                            overlayClassName="pop-in pointer-events-none"
                                            destroyTooltipOnHide={true}
                                            placement="top"
                                            trigger={["hover"]}
                                            overlay={
                                                <div className="px-2 py-1 bg-black text-white">
                                                    Click to refresh quests
                                                </div>
                                            }
                                        >
                                            <div
                                                className="text-center ysabeauBold text-lg px-2 py-1 "
                                                onClick={() => refetchQuests()}
                                            >
                                                {isFetching ? "Refetching Quests..." : "Quests"}
                                            </div>
                                        </Tooltip>
                                        <button
                                            onClick={() => setOnlyShowMyQuests((a) => !a)}
                                            className={`ml-auto   rounded-md text-xs px-2 ${
                                                onlyShowMyQuests
                                                    ? "bg-neutral-800 border border-yellow-900"
                                                    : ""
                                            }`}
                                        >
                                            Only Show My Quests
                                        </button>
                                    </div>
                                    <div className="text-left max-h-[580px] overflow-y-auto">
                                        {playerInfo?.zoneId === 299 && (
                                            <ThidrankiParticipation playerInfo={playerInfo} />
                                        )}

                                        <button className="flex justify-between items-center bg-black ysabeauBold w-full border border-neutral-800 px-2 py-1 mb-1 text-base flex gap-1 justify-start items-center relative">
                                            <div
                                                style={{
                                                    width: `${zoneExploreProgress.percent}`,
                                                    zIndex: 0,
                                                    background:
                                                        "linear-gradient(90deg,rgba(144, 0, 255, 1) 33%, rgba(0, 0, 0, 1) 98%)",
                                                }}
                                                className="absolute left-0 top-0 w-full h-full bg-purple-5f00 opacity-50"
                                            ></div>
                                            <div
                                                style={{ zIndex: 1 }}
                                                className="f left-0 top-0 w-full h-full text-left flex justify-between items-center"
                                            >
                                                <div>Explore {playerInfo?.zoneName}</div>

                                                <div className="flex justify-between items-center gap-1">
                                                    {zoneExploreProgress.percent}

                                                    {/*<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" strokeWidth={1.5} stroke="currentColor" className="size-4">
                            <path strokeLinecap="round" strokeLinejoin="round" d="m8.25 4.5 7.5 7.5-7.5 7.5" />
                          </svg>*/}
                                                </div>
                                            </div>
                                        </button>

                                        {/*
                    <button onClick={() => setCustomRightSide("echoes")} className="flex justify-between items-center bg-black ysabeauBold w-full border border-neutral-800 px-2 py-1 mb-1 text-base flex gap-1 justify-start items-center">
                      Echoes of {playerInfo?.zoneName}
                      <svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" strokeWidth={1.5} stroke="currentColor" className="size-4">
                        <path strokeLinecap="round" strokeLinejoin="round" d="m8.25 4.5 7.5 7.5-7.5 7.5" />
                      </svg>

                    </button>*/}

                                        {/*
                    <button onClick={() => setCustomRightSide("loot")} className="flex justify-between items-center bg-black ysabeauBold w-full border border-neutral-800 px-2 py-1 mb-1 text-base flex gap-1 justify-start items-center">
                      Loot of {playerInfo?.zoneName}
                      <svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" strokeWidth={1.5} stroke="currentColor" className="size-4">
                        <path strokeLinecap="round" strokeLinejoin="round" d="m8.25 4.5 7.5 7.5-7.5 7.5" />
                      </svg>

                    </button>*/}

                                        {questCategories.length === 0 &&
                                            !isFetching &&
                                            isFetched && (
                                                <div className="px-4 text-center text-xl py-32 ">
                                                    {(playerInfo?.level ?? 0) < 5
                                                        ? " You need to reach level 5 to start questing!"
                                                        : "There are currently no available quests in your level range!"}
                                                </div>
                                            )}
                                        {questCategories.map((category) => (
                                            <div className="mb-4" key={category.name}>
                                                <div
                                                    className={`flex justify-between items-center bg-black ysabeauBold w-full border border-neutral-800 px-2 py-1 mb-1 text-base flex gap-1 justify-start items-center`}
                                                >
                                                    <div>{category.name}</div>
                                                    <div>{category.icon}</div>
                                                </div>
                                                <div className="pl-4">
                                                    {category.quests.map((quest) => (
                                                        <button
                                                            key={quest.id}
                                                            className={`${
                                                                selectedQuestId === quest.id
                                                                    ? "text-yellow-300"
                                                                    : ""
                                                            } bg-black text-left ysabeauBold w-full border border-neutral-800 px-2 py-1 mb-1 text-sm text-gray-300 flex gap-1 justify-start items-center`}
                                                            onClick={() => onSelectQuest(quest)}
                                                        >
                                                            {(!quest.isLocked &&
                                                                !quest.isComplete) ||
                                                            quest.isFinished ? (
                                                                <BoringCheckbox
                                                                    defaultValue={quest.isFinished}
                                                                    showHalfValue={quest.steps.some(
                                                                        (a: QuestStep) =>
                                                                            a.current > 0,
                                                                    )}
                                                                    onToggled={() => {}}
                                                                />
                                                            ) : null}
                                                            {quest.isLocked && !quest.isComplete ? (
                                                                <svg
                                                                    xmlns="http://www.w3.org/2000/svg"
                                                                    fill="none"
                                                                    viewBox="0 0 24 24"
                                                                    strokeWidth={1.5}
                                                                    stroke="rgb(85, 85, 85)"
                                                                    className="size-5"
                                                                >
                                                                    <path
                                                                        strokeLinecap="round"
                                                                        strokeLinejoin="round"
                                                                        d="M16.5 10.5V6.75a4.5 4.5 0 1 0-9 0v3.75m-.75 11.25h10.5a2.25 2.25 0 0 0 2.25-2.25v-6.75a2.25 2.25 0 0 0-2.25-2.25H6.75a2.25 2.25 0 0 0-2.25 2.25v6.75a2.25 2.25 0 0 0 2.25 2.25Z"
                                                                    />
                                                                </svg>
                                                            ) : null}
                                                            {quest.isComplete &&
                                                                !quest.isFinished && (
                                                                    <div className="w-5 h-5 text-center text-yellow-200  text-2xl relative">
                                                                        <div className="handInAnim">
                                                                            !
                                                                        </div>
                                                                    </div>
                                                                )}
                                                            <div
                                                                className={`ml-1 ${
                                                                    quest.isLocked ||
                                                                    !quest.playerHas
                                                                        ? "opacity-30"
                                                                        : ""
                                                                }`}
                                                            >
                                                                {quest.name}{" "}
                                                                {category.name !==
                                                                "Introduction" ? (
                                                                    <span
                                                                        className={`${quest.nameColor}`}
                                                                    >
                                                                        ({quest.minLevel}-
                                                                        {quest.maxLevel})
                                                                    </span>
                                                                ) : null}
                                                            </div>
                                                        </button>
                                                    ))}
                                                </div>
                                            </div>
                                        ))}
                                    </div>
                                </div>
                            )}
                        {showQuestsPanel && selectedQuestId >= 0 && !selectedMarker && (
                            <div className="w-[420px] border border border-black border-opacity-50 rounded-md mt-[35pfx] overflow-hidden flex flex-col justify-start items-start">
                                {selectedQuest?.customDesign === "new" ? (
                                    <DetailedQuestNew
                                        refetchQuests={refetchQuests}
                                        onClickBack={() => {
                                            setSelectedQuestId(-1);
                                            setSelectedMarker(undefined);
                                            setOverrideMapZone(undefined);
                                        }}
                                        quest={selectedQuest}
                                        inventoryItems={inventoryItems}
                                    />
                                ) : (
                                    <DetailedQuest
                                        refetchQuests={refetchQuests}
                                        onClickBack={() => {
                                            setSelectedQuestId(-1);
                                            setSelectedMarker(undefined);
                                            setOverrideMapZone(undefined);
                                        }}
                                        quest={selectedQuest}
                                        inventoryItems={inventoryItems}
                                    />
                                )}
                            </div>
                        )}
                        {showQuestsPanel && selectedMarker && (
                            <div className="w-[400px]">
                                <div className="flex justify-start items-center gap-2 bg-black rounded-t-md py-2 pr-2">
                                    <button onClick={() => setSelectedMarker(undefined)}>
                                        <svg
                                            xmlns="http://www.w3.org/2000/svg"
                                            fill="none"
                                            viewBox="0 0 24 24"
                                            strokeWidth={1.5}
                                            stroke="currentColor"
                                            className="size-6"
                                        >
                                            <path
                                                strokeLinecap="round"
                                                strokeLinejoin="round"
                                                d="M15.75 19.5 8.25 12l7.5-7.5"
                                            />
                                        </svg>
                                    </button>
                                    <div className="leading-none">
                                        <div className=" mb-px ysabeauBold text-base leading-none ">
                                            {selectedMarker?.name}
                                        </div>
                                    </div>
                                </div>
                                <div>
                                    <div>
                                        <SelectedMapMarker
                                            mapMarker={selectedMarker}
                                            getInfluence={getInfluence}
                                        />
                                    </div>
                                </div>
                            </div>
                        )}

                        {customRightSide === "echoes" && (
                            <div className="w-[400px]">
                                <div className="flex justify-start items-center gap-2 bg-black rounded-t-md py-2 pr-2">
                                    <button onClick={() => setCustomRightSide("")}>
                                        <svg
                                            xmlns="http://www.w3.org/2000/svg"
                                            fill="none"
                                            viewBox="0 0 24 24"
                                            strokeWidth={1.5}
                                            stroke="currentColor"
                                            className="size-6"
                                        >
                                            <path
                                                strokeLinecap="round"
                                                strokeLinejoin="round"
                                                d="M15.75 19.5 8.25 12l7.5-7.5"
                                            />
                                        </svg>
                                    </button>
                                    <div className="leading-none">
                                        <div className=" mb-px ysabeauBold text-base leading-none ">
                                            Echoes of {playerInfo?.zoneName}
                                        </div>
                                    </div>
                                </div>
                                <div>
                                    <div>
                                        {echoesOfZone.map((echo) => (
                                            <div key={echo.mobName}>{echo.mobName}</div>
                                        ))}
                                    </div>
                                </div>
                            </div>
                        )}

                        {customRightSide === "loot" && (
                            <div className="w-[400px]">
                                <div className="flex justify-start items-center gap-2 bg-black rounded-t-md py-2 pr-2">
                                    <button onClick={() => setCustomRightSide("")}>
                                        <svg
                                            xmlns="http://www.w3.org/2000/svg"
                                            fill="none"
                                            viewBox="0 0 24 24"
                                            strokeWidth={1.5}
                                            stroke="currentColor"
                                            className="size-6"
                                        >
                                            <path
                                                strokeLinecap="round"
                                                strokeLinejoin="round"
                                                d="M15.75 19.5 8.25 12l7.5-7.5"
                                            />
                                        </svg>
                                    </button>
                                    <div className="leading-none">
                                        <div className=" mb-px ysabeauBold text-base leading-none ">
                                            Loot of {playerInfo?.zoneName}
                                        </div>
                                    </div>
                                </div>
                                <div>
                                    <div>
                                        <div> {lootRecommendations.length} </div>
                                        {lootRecommendations.map((rec, index) => (
                                            <div key={index}>{rec.mobName}</div>
                                        ))}
                                    </div>
                                </div>
                            </div>
                        )}
                    </div>
                </div>
            </div>
        </BTUIWindow>
    );
}
export default Map;
