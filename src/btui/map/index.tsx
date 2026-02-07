import "./../shared.css";
import "./../components/tooltip.css";
import { useEntityInfluences } from "../../hooks/useEntityInfluences";
import regionData from "../../data/region_data.json";
import zoneData from "../../data/zone_data.json";
import staticMapMarkers from "../../data/static_map_markers.json";
import areDataMid from "../../data/areadata_mid.json";

import "react-toastify/dist/ReactToastify.css";
import { getCurrentWebviewWindow } from "@tauri-apps/api/webviewWindow";
import BTUIWindow from "../components/BTUIWindow";
import { useEffect, useMemo, useRef, useState } from "react";
import BoringCheckbox from "../components/BoringCheckbox";
import { useGetQuests } from "../../hooks/useGetQuests";
import { MessageType } from "../../websockets/MessageType";
import DetailedQuest from "../components/DetailedQuest";
import { usePlayerInventory } from "../../hooks/usePlayerInventory";
import { WindowType } from "../../util";
import { QuestCategory } from "../journal";
import { usePlayerInfo } from "../components/PlayerInfoProvider";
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
  getQuestMapMarkers,
} from "../api/player";
import { useListen } from "../../hooks/useListen";
import SelectedMapMarker from "../components/SelectedMapMarker";
import { LogicalSize } from "@tauri-apps/api/dpi";
import { isInExecutable } from "../../http/http";
import DetailedQuestNew from "../components/DetailedQuestNew";
import Tooltip from "rc-tooltip";
import { useLocalStorage } from "@uidotdev/usehooks";
import ThidrankiParticipation from "../components/ThidrankiParticipation";
import DetailedQuestMobslaying from "../components/DetailedQuestMobslaying";
import AreaRegions from "../components/AreaRegions";
import DetailedQuestMobslayingContainer from "../components/DetailedQuestMobslayingContainer";

// Lazy loading component for zone images
interface LazyZoneImageProps {
  zoneImageUrl: string;
  zoneName: string;
  className?: string;
  style?: React.CSSProperties;
}

const LazyZoneImage: React.FC<LazyZoneImageProps> = ({
  zoneImageUrl,
  className,
  style,
}) => {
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

const isAreaRegionsEnabled = false;

// --- Zone adjacency (static, derived from region_data.json) ---
// Each zone occupies an 8x8 grid "tile" in the region overview.
const REGION_OVERVIEW_TILE = 8;

const OVERVIEW_ZONES: MapZone[] = (() => {
  // Build a canonical list of "overworld layout" zones from region_data.json.
  // This avoids dungeon zones (which often share OffsetX/OffsetY) polluting adjacency.
  const zones: MapZone[] = [];
  for (const realmKey of Object.keys(regionData)) {
    const realmNum = parseInt(realmKey, 10);
    const region = (regionData as any)[realmKey];
    if (!region?.Zones) continue;
    for (const z of region.Zones) {
      zones.push({
        ZoneID: z.ZoneID,
        ZoneName: z.ZoneName,
        OffsetX: z.OffsetX,
        OffsetY: z.OffsetY,
        Realm: realmNum,
        RegionID: region.RegionID,
        IsFrontiers: z.IsFrontiers || false,
        ZoneType: "normal",
      });
    }
  }
  return zones;
})();

type ZoneAdjacencyDirection = "north" | "south" | "west" | "east";

const ADJACENT_ZONE_IDS_BY_ZONE_ID: Record<
  ZoneAdjacencyDirection,
  Map<number, number[]>
> = (() => {
  // Adjacency exists when a neighbor sits exactly 1 tile away in a direction,
  // and the orthogonal ranges overlap (e.g. partial overlap like Vale of Mularn -> East Svealand).
  const north = new globalThis.Map<number, number[]>();
  const south = new globalThis.Map<number, number[]>();
  const west = new globalThis.Map<number, number[]>();
  const east = new globalThis.Map<number, number[]>();

  const overlaps1D = (a0: number, a1: number, b0: number, b1: number) =>
    Math.max(a0, b0) < Math.min(a1, b1);

  for (const a of OVERVIEW_ZONES) {
    const aX0 = a.OffsetX;
    const aX1 = a.OffsetX + REGION_OVERVIEW_TILE;
    const aY0 = a.OffsetY;
    const aY1 = a.OffsetY + REGION_OVERVIEW_TILE;

    // South (below)
    const southY = aY1;
    const southIds = OVERVIEW_ZONES
      .filter((b) => b.Realm === a.Realm)
      .filter((b) => b.OffsetY === southY)
      .filter((b) =>
        overlaps1D(aX0, aX1, b.OffsetX, b.OffsetX + REGION_OVERVIEW_TILE),
      )
      .map((b) => b.ZoneID);
    if (southIds.length > 0) south.set(a.ZoneID, southIds);

    // North (above)
    const northY = aY0 - REGION_OVERVIEW_TILE;
    const northIds = OVERVIEW_ZONES
      .filter((b) => b.Realm === a.Realm)
      .filter((b) => b.OffsetY === northY)
      .filter((b) =>
        overlaps1D(aX0, aX1, b.OffsetX, b.OffsetX + REGION_OVERVIEW_TILE),
      )
      .map((b) => b.ZoneID);
    if (northIds.length > 0) north.set(a.ZoneID, northIds);

    // East (right)
    const eastX = aX1;
    const eastIds = OVERVIEW_ZONES
      .filter((b) => b.Realm === a.Realm)
      .filter((b) => b.OffsetX === eastX)
      .filter((b) =>
        overlaps1D(aY0, aY1, b.OffsetY, b.OffsetY + REGION_OVERVIEW_TILE),
      )
      .map((b) => b.ZoneID);
    if (eastIds.length > 0) east.set(a.ZoneID, eastIds);

    // West (left)
    const westX = aX0 - REGION_OVERVIEW_TILE;
    const westIds = OVERVIEW_ZONES
      .filter((b) => b.Realm === a.Realm)
      .filter((b) => b.OffsetX === westX)
      .filter((b) =>
        overlaps1D(aY0, aY1, b.OffsetY, b.OffsetY + REGION_OVERVIEW_TILE),
      )
      .map((b) => b.ZoneID);
    if (westIds.length > 0) west.set(a.ZoneID, westIds);
  }

  return { north, south, west, east };
})();

function Map() {
  console.log("[Map] Render");
  const { quests, refetchQuests, isFetching, isFetched } = useGetQuests();
  const { setEntityInfluences, getInfluence, refetchEntityInfluences } =
    useEntityInfluences();
  // Fetch entity influences data when component loads
  useEffect(() => {
    refetchEntityInfluences();
  }, []);
  // const [showingFrontiers, setShowingFrontiers] = useLocalStorage("showingFrontiers", false);

  const [selectedQuestId, setSelectedQuestId] = useState<number>(-1);
  const [showRealmOverview, setShowRealmOverview] = useState(false);
  const prevShowRealmOverviewRef = useRef(false);

  const [stateMarkers, setStateMarkers] = useState<MapMarker[]>([]);
  const [customRightSide, setCustomRightSide] = useState<string>("");
  const [showAreaRegions, setShowAreaRegions] = useLocalStorage(
    "showAreaRegions",
    true,
  );
  const [showAreaLabels, setShowAreaLabels] = useLocalStorage(
    "showAreaLabels",
    false,
  );

  /*
  const [questCategories, setQuestCategories] = useState<QuestCategory[]>([{
    name: "Test",
    quests: []
  }]);*/
  const [onlyShowMyQuests, setOnlyShowMyQuests] = useState(false);
  const [showQuestsPanel, setShowQuestsPanel] = useState(true);

  const [parentSizes, setParentSizes] = useState(0);

  useEffect(() => {
    setParentSizes((a) => a + 1);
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
        if (quest.category === "Mob Tasks") continue;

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
  const [lootRecommendations, setLootRecommendations] = useState<
    LootRecommendation[]
  >([]);
  const [lootRecommendationsMapMarkers, setLootRecommendationsMapMarkers] =
    useState<MapMarker[]>([]);
  const [questMapMarkers, setQuestMapMarkers] = useState<MapMarker[]>([]);

  useEffect(() => {
    if (customRightSide === "echoes") {
      getEchoesOfZone(playerInfo?.zoneId || 0).then((data) => {
        setEchoesOfZone(data.items);
      });
    }
    if (customRightSide === "loot") {
      getLootRecommendations(playerInfo?.zoneId || 0).then((data) => {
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

  // Heatmap tooltip state
  const [heatmapTooltip, setHeatmapTooltip] = useState<{
    x: number;
    y: number;
    text: string;
    conColor: string;
  } | null>(null);

  const handleHeatmapMouseMove = (e: React.MouseEvent<HTMLCanvasElement>) => {
    const canvas = heatmapCanvas.current;
    if (!canvas) return;

    const rect = canvas.getBoundingClientRect();
    const x = e.clientX - rect.left;
    const y = e.clientY - rect.top;

    // Get the pixel data at the mouse position
    const ctx = canvas.getContext("2d");
    if (!ctx) return;

    const pixelData = ctx.getImageData(x, y, 1, 1).data;
    const alpha = pixelData[3];

    // If there's significant alpha (heatmap data), show tooltip
    if (alpha > 10) {
      // Get the markers used for the heatmap
      const markers: MapMarker[] =
        questMapMarkers && questMapMarkers.length > 0
          ? questMapMarkers.filter((a) => a.zoneId === currentMap?.ZoneID)
          : (quests?.flatMap((a) => a.markers) || []).filter(
              (a) =>
                a.zoneId === currentMap?.ZoneID &&
                a.type === MapMarkerType.QuestStepGoal &&
                a.id === `quest_step_goal_${selectedQuest?.currentStepId}`,
            );

      // Find the closest marker to the mouse position
      let closestMarker: MapMarker | undefined = undefined;
      let minDistance = Infinity;

      markers.forEach((marker) => {
        const markerX = heatmapWidth * (marker.x / 65536);
        const markerY = heatmapHeight * (marker.y / 65536);
        const distance = Math.sqrt(
          Math.pow(x - markerX, 2) + Math.pow(y - markerY, 2),
        );

        if (distance < minDistance) {
          minDistance = distance;
          closestMarker = marker;
        }
      });

      let markerName = "Quest Location";
      if (closestMarker) {
        markerName = (closestMarker as any).name || "Quest Location";
      }

      setHeatmapTooltip({
        x: e.clientX,
        y: e.clientY,
        text: markerName,
        conColor:
          (closestMarker as any).metadata?.color.toLowerCase() || "daoc-gray",
      });
    } else {
      setHeatmapTooltip(null);
    }
  };

  const handleHeatmapMouseLeave = () => {
    setHeatmapTooltip(null);
  };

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

    // Use quest markers from API if available, otherwise use quest markers from quests
    let markers: MapMarker[] = [];
    if (questMapMarkers && questMapMarkers.length > 0) {
      markers = questMapMarkers.filter((a) => a.zoneId === currentMap?.ZoneID);
    } else {
      markers = quests?.flatMap((a) => a.markers) || [];
      markers = markers.filter(
        (a) =>
          a.zoneId === currentMap?.ZoneID &&
          a.type === MapMarkerType.QuestStepGoal &&
          a.id === `quest_step_goal_${selectedQuest?.currentStepId}`,
      );
    }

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

  const allZones: MapZone[] = zoneData;
  const realmXZones: MapZone[] = useMemo(() => {
    //const zones: MapZone[] = [];

    return allZones.filter(
      (a) => a.Realm === playerInfo?.realm || a.Realm === 0 || a.IsFrontiers,
    );

    // console.log("[Map] Got maps again");
    // return zones;
  }, [playerInfo]); // only compute once on mount
  useEffect(() => {}, []);
  const [overrideMapZone, setOverrideMapZone] = useState<MapZone | undefined>(
    undefined,
  );
  const [selectedMarker, setSelectedMarker] = useState<MapMarker | undefined>(
    undefined,
  );
  const currentMap = useMemo(() => {
    if (overrideMapZone) {
      return overrideMapZone;
    }
    return allZones.find((a) => a.ZoneID === playerInfo?.zoneId);
  }, [overrideMapZone, playerInfo]);

  const connectedZones = useMemo(() => {
    if (!currentMap)
      return {
        north: [] as MapZone[],
        south: [] as MapZone[],
        west: [] as MapZone[],
        east: [] as MapZone[],
      };

    const toZones = (ids: number[]) =>
      ids
        .map((id) => allZones.find((z) => z.ZoneID === id))
        .filter(Boolean) as MapZone[];

    return {
      north: toZones(ADJACENT_ZONE_IDS_BY_ZONE_ID.north.get(currentMap.ZoneID) || []),
      south: toZones(ADJACENT_ZONE_IDS_BY_ZONE_ID.south.get(currentMap.ZoneID) || []),
      west: toZones(ADJACENT_ZONE_IDS_BY_ZONE_ID.west.get(currentMap.ZoneID) || []),
      east: toZones(ADJACENT_ZONE_IDS_BY_ZONE_ID.east.get(currentMap.ZoneID) || []),
    };
  }, [allZones, currentMap]);

  const showingFrontiers =
    currentMap?.ZoneName === "Overview" && currentMap?.ZoneType === "frontiers";
  const selectedQuest: Quest | undefined = useMemo(() => {
    return quests?.find((a) => a.id === selectedQuestId);
  }, [selectedQuestId, quests]);

  // Fetch quest markers when a quest is selected
  useEffect(() => {
    if (selectedQuestId > 0) {
      getQuestMapMarkers(selectedQuestId)
        .then((data) => {
          console.log("[Map] quest map markers", data);
          if (data && data.markers) {
            setQuestMapMarkers(data.markers);

            const marker = data.markers[0];
            const zone = realmXZones.find((a) => a.ZoneID === marker.zoneId);
            setOverrideMapZone(zone);
            console.log("Set marker!", { marker, zone, realmXZones });
          }
        })
        .catch((error) => {
          console.error("[Map] Error fetching quest markers", error);
          setQuestMapMarkers([]);
        });
    } else {
      // Clear markers when no quest is selected
      setQuestMapMarkers([]);
    }
  }, [selectedQuestId]);

  const staticBTUIMarkers = useMemo(() => {
    const markers: MapMarker[] = [];
    for (const marker of staticMapMarkers) {
      if (marker.zoneID !== currentMap?.ZoneID && !showRealmOverview) continue;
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

    // In realm overview / frontiers overview, we still want to show the player's location marker
    // (but we generally don't want the full per-zone marker clutter here).
    if (showRealmOverview || showingFrontiers) {
      return stateMarkers.filter((m) => m.type === MapMarkerType.MainPlayer);
    }

    console.log(
      "[Map] currentMap changed to " +
        currentMap?.ZoneName +
        " - " +
        selectedQuestId,
    );

    let markers: MapMarker[] = [];

    // Only add quest markers if we have a selected quest or no quest is selected
    if (selectedQuestId > 0) {
      // Only show markers for the selected quest
      const selectedQuest = quests.find((q) => q.id === selectedQuestId);
      if (selectedQuest) {
        for (let marker of selectedQuest.markers) {
          if (marker.zoneId !== currentMap?.ZoneID && !showRealmOverview)
            continue;
          if (marker.type === MapMarkerType.QuestStepGoal) continue;
          if (marker.type === MapMarkerType.QuestFinish) {
            if (!selectedQuest.isComplete || !selectedQuest.playerHas) continue;
          }
          markers.push(marker);
        }
      }
    } else {
      // No quest selected, show all quest markers
      console.log(
        "Trying to show markers, currently in map " + currentMap?.ZoneName,
      );
      for (let quest of quests) {
        for (let marker of quest.markers) {
          if (marker.zoneId !== currentMap?.ZoneID && !showRealmOverview)
            continue;
          if (marker.type === MapMarkerType.QuestStepGoal) continue;
          if (marker.type === MapMarkerType.QuestFinish) {
            if (!quest.isComplete || !quest.playerHas) continue;
          }
          markers.push(marker);
        }
      }
    }

    console.log("debugwubug stateMarkers", stateMarkers);
    console.log("debugwubug allmapobjects", allmapobjects);
    // Add state markers (these are not quest-specific)
    for (const marker of stateMarkers) {
      if (
        marker.zoneId !== currentMap?.ZoneID &&
        !showRealmOverview &&
        !showingFrontiers
      )
        continue;
      markers.push(marker);
    }

    // Add static markers (towns, etc.)
    markers.push(...staticBTUIMarkers);
    if (allmapobjects) {
      let serverMapMarkers = allmapobjects as MapMarker[];
      if (showingFrontiers) {
        serverMapMarkers = serverMapMarkers;
      } else {
        serverMapMarkers = serverMapMarkers.filter(
          (a) => a.zoneId === currentMap?.ZoneID,
        );
      }
      markers.push(...serverMapMarkers);
    }
    if (lootRecommendationsMapMarkers) {
      markers.push(...lootRecommendationsMapMarkers);
    }

    console.log("[Map] mapMarkersToDraw - stateMarkers", stateMarkers);
    console.log(
      "[Map] mapMarkersToDraw for map " + currentMap?.ZoneName,
      markers,
    );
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
  }, [quests, currentMap, selectedQuestId, questMapMarkers]);

  const getCurrentMapFileName = () => {
    if (!currentMap) {
      console.error("[Map] No current map found");
      return "";
    }
    /* if (!currentMap.ZoneType) {
       return "zonemissing_2048";
     }*/
    let zoneIdStr = currentMap.ZoneID.toString();
    if (currentMap.ZoneID < 10) {
      zoneIdStr = "00" + zoneIdStr;
    } else if (currentMap.ZoneID < 100) {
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
  };

  const onSelectQuest = (quest: Quest) => {
    // Clear the selected marker when selecting a new quest

    setSelectedMarker(undefined);
    setSelectedQuestId(quest.id);
    if (quest.markers?.length > 0) {
      const playerZoneData = realmXZones.find(
        (a) => a.ZoneID === playerInfo?.zoneId,
      );
      if (quest.markers.some((a) => a.zoneId === playerZoneData?.ZoneID)) {
        setOverrideMapZone(playerZoneData);
      } else {
        const map = realmXZones.find(
          (a) => a.ZoneID === quest.markers[0].zoneId,
        );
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
    return realmXZones.filter(
      (a) => a.Realm === playerInfo?.realm || a.Realm === 0,
    );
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

  const centerOverviewOnPlayer = () => {
    // Only relevant in overview modes.
    if (!showRealmOverview && !showingFrontiers) return;

    // renderMap() currently treats realm=0 as "no map found" for overview;
    // keep behavior consistent here.
    if (!playerInfo?.realm) return;

    const baseScale = 588 / 8;
    const zoneSize = 588;
    const padding = 0;

    const playerRegion =
      regionData[playerInfo.realm.toString() as keyof typeof regionData];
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

      // Keep coordinate math consistent with the overview renderer.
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

    // Prefer player's marker in their current zone, but fall back to any MainPlayer marker.
    const playerMarker =
      stateMarkers.find(
        (m) => m.type === MapMarkerType.MainPlayer && m.zoneId === playerInfo.zoneId,
      ) ?? stateMarkers.find((m) => m.type === MapMarkerType.MainPlayer);
    if (!playerMarker) return;

    // Find the zone block we're currently in (from the same list we're rendering).
    const playerZone =
      (zonesToShow as any[]).find((z) => z.ZoneID === playerMarker.zoneId) ??
      allZones.find((z) => z.ZoneID === playerMarker.zoneId);
    if (!playerZone) return;

    const { x: zoneLeft, y: zoneTop } = transform(playerZone);
    const relativeX = playerMarker.x / 65536;
    const relativeY = playerMarker.y / 65536;
    const playerPosX = zoneLeft + relativeX * zoneSize;
    const playerPosY = zoneTop + relativeY * zoneSize;

    // translate() happens before scale() in CSS, so we translate by (target - pos*scale).
    setMapTransform((prev) => ({
      // Zoom in a bit when re-centering (clamped to the existing max of 1).
      scale: Math.min(1, prev.scale * 1.25),
      x: 588 / 2 - playerPosX * Math.min(1, prev.scale * 1.25),
      y: 588 / 2 - playerPosY * Math.min(1, prev.scale * 1.25),
    }));
  };

  // Center the map when realm overview is enabled
  useEffect(() => {
    // Only auto-center on the moment we toggle into overview, so we don't "fight" user panning.
    const wasShowing = prevShowRealmOverviewRef.current;
    prevShowRealmOverviewRef.current = showRealmOverview;

    if (wasShowing || !showRealmOverview || !playerInfo?.realm) return;

      const playerRegion = regionData[playerInfo.realm.toString() as keyof typeof regionData];
      if (!playerRegion) return;
      
      const playerRegionData = playerRegion.Zones;
      
      const minX = Math.min(...playerRegionData.map((zone: any) => zone.OffsetX));
      const maxX = Math.max(...playerRegionData.map((zone: any) => zone.OffsetX));
      const minY = Math.min(...playerRegionData.map((zone: any) => zone.OffsetY));
      const maxY = Math.max(...playerRegionData.map((zone: any) => zone.OffsetY));
      
      const baseScale = 588 / 8;
      const zoneSize = 588;
      
      // Calculate the total content dimensions
      // Each zone is positioned at (offsetX - minX) * baseScale and has size zoneSize
      const contentWidth = (maxX - minX) * baseScale + zoneSize;
      const contentHeight = (maxY - minY) * baseScale + zoneSize;
      
      // Calculate the scale to fit the content in the 588x588 container with some padding
      const baseFitScale =
        Math.min(588 / contentWidth, 588 / contentHeight) * 0.85;

      // Start a bit zoomed-in when entering overview so we're focused around the player.
      // Keep <= 1 because wheel-zoom currently clamps at 1.
      const fitScale = Math.min(1, baseFitScale * 1.35);

      // Prefer centering on the player's current position (if we have a MainPlayer marker),
      // otherwise fall back to centering the overall content.
      const playerMarker =
        stateMarkers.find(
          (m) => m.type === MapMarkerType.MainPlayer && m.zoneId === playerInfo.zoneId,
        ) ?? stateMarkers.find((m) => m.type === MapMarkerType.MainPlayer);

      if (playerMarker) {
        const playerZone = playerRegionData.find(
          (z: any) => z.ZoneID === playerMarker.zoneId,
        );

        if (playerZone) {
          const zoneLeft = (playerZone.OffsetX - minX) * baseScale;
          const zoneTop = (playerZone.OffsetY - minY) * baseScale;

          const relativeX = playerMarker.x / 65536;
          const relativeY = playerMarker.y / 65536;

          const playerPosX = zoneLeft + relativeX * zoneSize;
          const playerPosY = zoneTop + relativeY * zoneSize;

          // Put the player at the center of the viewport.
          const x = 588 / 2 - playerPosX * fitScale;
          const y = 588 / 2 - playerPosY * fitScale;

          setMapTransform({ x, y, scale: fitScale });
          return;
        }
      }

      // Fallback: center the overall content in the 588x588 container
      const x = (588 - contentWidth * fitScale) / 2;
      const y = (588 - contentHeight * fitScale) / 2;
      setMapTransform({ x, y, scale: fitScale });
  }, [showRealmOverview, playerInfo?.realm, playerInfo?.zoneId, stateMarkers]);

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
    const newScale = Math.max(
      0.1,
      Math.min(1, mapTransform.scale * zoomFactor),
    );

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
    if (showRealmOverview || showingFrontiers) {
      if (!playerInfo?.realm) {
        return <div>You are realm 0, no map found</div>;
      }
      const playerRegion =
        regionData[playerInfo.realm.toString() as keyof typeof regionData];

      const playerRegionData = playerRegion.Zones;
      // const allZones = Object.values(regionData).flatMap((region) => region.Zones);
      for (let key of Object.keys(regionData)) {
        for (
          let i = 0;
          i < regionData[key as keyof typeof regionData].Zones.length;
          i++
        ) {
          const rr: any = regionData[key as keyof typeof regionData].Zones[i];
          rr.Realm = parseInt(key);
        }
      }
      const zonesToShow = showingFrontiers ? allZones : playerRegionData;

      // Calculate the scaling factor to fit all zones within the 588x588 container
      // Find min and max coordinates to determine the bounding box
      const minX = Math.min(...zonesToShow.map((zone) => zone.OffsetX));
      const maxX = Math.max(...zonesToShow.map((zone) => zone.OffsetX));
      const minY = Math.min(...zonesToShow.map((zone) => zone.OffsetY));
      const maxY = Math.max(...zonesToShow.map((zone) => zone.OffsetY));

      //Zone blocks Odin's Gate transformed to 3247.5, 1792.5   offsets: 72, 70
      console.log(
        `minX ${minX}, maxX ${maxX}, minY ${minY}, maxY ${maxY}`,
        mapTransform,
      );
      // Add padding to ensure zones aren't at the very edge
      const padding = 0;
      //const contentWidth = maxX - minX;
      //const contentHeight = maxY - minY;

      // Calculate scale factors for both dimensions and use the smaller one to maintain aspect ratio
      //const scaleX = Math.floor((588 - padding * 2) / contentWidth);
      //const scaleY = Math.floor((588 - padding * 2) / contentHeight);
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
          x = x - 700;
          y = y - 3500;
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
                        ZoneID: zone.ZoneID,
                        RegionID: playerRegion.RegionID,
                        ZoneName: zone.ZoneName,
                        Realm: playerInfo?.realm || 0,
                        //hasMapFile: true,
                        color: "#FFFFFF",
                        IsFrontiers: zone.IsFrontiers || false,
                        ZoneType: "normal",
                        OffsetX: zone.OffsetX,
                        OffsetY: zone.OffsetY,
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
                const zone = allZones.find(
                  //(zone) => zone.ZoneID === marker.zoneId && (zone.Realm === playerInfo?.realm || zone.Realm === 0),
                  (zone) => zone.ZoneID === marker.zoneId,
                );
                if (
                  (showingFrontiers || currentMap?.ZoneName === "Frontiers") &&
                  !zone?.IsFrontiers
                ) {
                  //return null;
                }

                return zone !== undefined; // Only render markers that belong to a zone in this realm
              })
              .map((marker) => {
                // Find the zone this marker belongs to
                const zone = allZones.find(
                  (zone) => zone.ZoneID === marker.zoneId,
                );
                if (!zone) {
                  return null;
                }

                // Calculate the position based on the zone's position in the realm overview

                let transformZone = transform(zone);
                let zoneX = transformZone.x;
                let zoneY = transformZone.y;
                // Calculate the relative position within the zone (normalized 0-1)
                const relativeX = marker.x / 65536;
                const relativeY = marker.y / 65536;

                // Calculate the size of the zone representation
                const zoneSize = Math.max(60, baseScale * 8);
                // Calculate the marker position relative to the zone center
                // Adjust by half the zone size to position within the zone boundaries
                const adjustedX = zoneX + relativeX * zoneSize;
                const adjustedY = zoneY + relativeY * zoneSize;

                // const width = 100 / (8 / mapTransform.scale);
                //   const width = 100 / 8; /// mapTransform.scale;

                // const width = (40 * (mapTransform.scale / 8));

                //  const width = 100 / 8;
                // Make the player dot readable in overview mode (UIMapMarker uses width * 0.15 for MainPlayer)
                const width =
                  marker.type === MapMarkerType.MainPlayer ? 120 : 40; // 100 / 16;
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
                      currentMap={currentMap}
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
        {/* Area Regions with Voronoi boundaries */}
        {isAreaRegionsEnabled && showAreaRegions && currentMap && (
          <AreaRegions
            areas={areDataMid.areas}
            currentZoneId={currentMap.ZoneID}
            mapWidth={588}
            mapHeight={588}
            showLabels={showAreaLabels}
            onAreaClick={(area) => {
              console.log("Area clicked:", area);
            }}
          />
        )}

        {mapMarkersToDraw.map((marker) => (
          <UIMapMarker
            currentMap={currentMap}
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
          onMouseMove={handleHeatmapMouseMove}
          onMouseLeave={handleHeatmapMouseLeave}
        ></canvas>

        {/* Heatmap tooltip */}
        {heatmapTooltip && (
          <div
            style={{
              position: "fixed",
              left: heatmapTooltip.x + 10,
              top: heatmapTooltip.y + 10,
              zIndex: 9999,
              pointerEvents: "none",
            }}
            className={`px-2 py-1 bg-black border border-yellow-500 text-white text-sm rounded shadow-lg daoc-${heatmapTooltip.conColor}`}
          >
            {heatmapTooltip.text}
          </div>
        )}

        {/* Zone connection strips (derived from region overview layout) */}
        {!showRealmOverview &&
          !showingFrontiers &&
          currentMap &&
          (connectedZones.north.length > 0 ||
            connectedZones.south.length > 0 ||
            connectedZones.west.length > 0 ||
            connectedZones.east.length > 0) && (
            <>
              {connectedZones.north.length > 0 && (
                <div className="absolute top-0 left-0 right-0 z-[9998] flex items-center justify-center gap-2 px-1 h-4   ">
                  {connectedZones.north.map((z) => (
                    <button
                      key={`north-zone-${currentMap.ZoneID}-${z.ZoneID}`}
                      className="px-3 py-1 text-base text-white  mapShadow hover:bg-white/10 transition-colors"
                      onClick={() => onSelectMap(z)}
                      title={`Open ${z.ZoneName}`}
                    >
                      {z.ZoneName}
                    </button>
                  ))}
                </div>
              )}

              {connectedZones.south.length > 0 && (
                <div className="absolute bottom-0 left-0 right-0 z-[9998] flex items-center justify-center gap-2 px-1">
                  {connectedZones.south.map((z) => (
                    <button
                      key={`south-zone-${currentMap.ZoneID}-${z.ZoneID}`}
                      className="px-3 py-1 text-base text-white  mapShadow hover:bg-white/10 transition-colors"
                      onClick={() => onSelectMap(z)}
                      title={`Open ${z.ZoneName}`}
                    >
                       {z.ZoneName}
                    </button>
                  ))}
                </div>
              )}

              {connectedZones.west.length > 0 && (
                <div className="absolute top-0 bottom-0 left-0 z-[9998] w-4 flex flex-col items-center justify-center gap-2 px-1">
                  {connectedZones.west.map((z) => (
                    <button
                      key={`west-zone-${currentMap.ZoneID}-${z.ZoneID}`}
                      className="text-base text-white  mapShadow hover:bg-white/10 transition-colors px-1 py-3 [writing-mode:vertical-rl] [text-orientation:sideways] rotate-180"
                      onClick={() => onSelectMap(z)}
                      title={`Open ${z.ZoneName}`}
                    >
                      {z.ZoneName}
                    </button>
                  ))}
                </div>
              )}

              {connectedZones.east.length > 0 && (
                <div className="absolute top-0 bottom-0 right-0 z-[9998] w-4 flex flex-col items-center justify-center gap-2 px-1 ">
                  {connectedZones.east.map((z) => (
                    <button
                      key={`east-zone-${currentMap.ZoneID}-${z.ZoneID}`}
                      className="text-base text-white  mapShadow  hover:bg-white/10 transition-colors px-1 py-3 [writing-mode:vertical-rl] [text-orientation:sideways]"
                      onClick={() => onSelectMap(z)}
                      title={`Open ${z.ZoneName}`}
                    >
                      {z.ZoneName}
                    </button>
                  ))}
                </div>
              )}
            </>
          )}
      </div>
    );
  };

  const zoneExploreProgress = useMemo(() => {
    if (
      !playerInfo?.exploreZones ||
      !playerInfo.exploreZones[playerInfo.zoneId]
    ) {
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

  const renderSelectedQuest = () => {
    if (selectedQuest?.customDesign === "new") {
      return (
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
      );
    }
    if (selectedQuest?.category === "Mob Tasks") {
      return (
        <DetailedQuestMobslaying
          questMapMarkers={questMapMarkers}
          onSelectQuest={onSelectQuest}
          refetchQuests={refetchQuests}
          playerInfo={playerInfo}
          onClickBack={() => {
            setSelectedQuestId(-1);
            setSelectedMarker(undefined);
            setOverrideMapZone(undefined);
          }}
          allZones={allZones}
          quest={selectedQuest}
          allQuests={quests || []}
          inventoryItems={inventoryItems}
          setOverrideMapZone={(zone: MapZone) => setOverrideMapZone(zone)}
        />
      );
    }
    if (selectedQuest?.customDesign === "mobslaying") {
      return (
        <DetailedQuestMobslayingContainer
          onSelectQuest={onSelectQuest}
          refetchQuests={refetchQuests}
          playerInfo={playerInfo}
          onClickBack={() => {
            setSelectedQuestId(-1);
            setSelectedMarker(undefined);
            setOverrideMapZone(undefined);
          }}
          quest={selectedQuest}
          allQuests={quests || []}
          inventoryItems={inventoryItems}
        />
      );
    }

    return (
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
    );
  };

  return (
    <BTUIWindow
      parentSizes={parentSizes}
      width={windowSize.Width}
      height={windowSize.Height}
      type={WindowType.Journal}
      onWebsocketMessage={onWebsocketMessage}
      containerClassName={`bg_152p`}
      style={{
        width: `${windowSize.Width}px`,
        height: `${windowSize.Height}px`,
      }}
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
            onClick={() => getCurrentWebviewWindow().hide()}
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
                  {/* Area Regions Toggle */}
                  {isAreaRegionsEnabled &&
                    !showRealmOverview &&
                    !showingFrontiers && (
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
                            onClick={() =>
                              setShowAreaRegions((prev: boolean) => !prev)
                            }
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
                            onClick={() =>
                              setShowAreaLabels((prev: boolean) => !prev)
                            }
                            className={`flex items-center gap-1 px-2 py-1 text-xs border border-neutral-800 rounded-md transition-colors ${
                              showAreaLabels
                                ? "bg-neutral-900 text-yellow-500 hover:bg-neutral-700"
                                : "bg-black text-gray-300 hover:bg-neutral-900"
                            }`}
                            title={
                              showAreaLabels
                                ? "Hide area labels"
                                : "Show area labels"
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
                            if (showRealmOverview || showingFrontiers) {
                              centerOverviewOnPlayer();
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
                      <MenuItems className="absolute left-0 mt-2 w-[400px] h-[350px]  overflow-y-auto origin-top-right divide-y divide-gray-100 rounded-md bg-neutral-800 border border-2 border-neutral-600 shadow-lg ring-1 ring-black/5 focus:outline-none">
                        <div className="px-1 py-1 text-white flex justify-start items-start">
                          {(() => {
                            // Group zones by category
                            const categories = {
                              "Main Land": playerZones.filter(
                                (zone) =>
                                  zone.ZoneType === "normal" || !zone.ZoneType,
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
                                  <div
                                    key={categoryName}
                                    className="mb-2 w-[120px]"
                                  >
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
                              {(!quest.isLocked && !quest.isComplete) ||
                              quest.isFinished ? (
                                <BoringCheckbox
                                  defaultValue={quest.isFinished}
                                  showHalfValue={quest.steps.some(
                                    (a: QuestStep) => a.current > 0,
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
                              {quest.isComplete && !quest.isFinished && (
                                <div className="w-5 h-5 text-center text-yellow-200  text-2xl relative">
                                  <div className="handInAnim">!</div>
                                </div>
                              )}
                              <div
                                className={`ml-1 ${
                                  quest.isLocked || !quest.playerHas
                                    ? "opacity-30"
                                    : ""
                                }`}
                              >
                                {quest.name}{" "}
                                {category.name !== "Introduction" ? (
                                  <span className={`${quest.nameColor}`}>
                                    ({quest.minLevel}-{quest.maxLevel})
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
                {renderSelectedQuest()}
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
