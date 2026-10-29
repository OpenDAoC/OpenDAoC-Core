import SelectedMapMarker from "../components/SelectedMapMarker";
import { MapMarker } from "../../models/Quest";
import { ZoneEchoMob, LootRecommendation } from "../api/player";
import { getServiceMarkerIcon, MapMarkerType } from "../components/MapMarker";
import { useMemo, useState } from "react";
import { MapZone } from "../../models/MapZone";
import regionData from "../../data/region_data.json";
import { BTTooltip } from "../design-system";
import { getDungeonMarkerImage } from "./markerArt";
import { isCompanionWindow } from "../../http/http";

interface RightSidePanelProps {
  customRightSide: string;
  selectedMarker: MapMarker | undefined;
  echoesOfZone: ZoneEchoMob[];
  lootRecommendations: LootRecommendation[];
  playerInfo: any;
  mapMarkers: MapMarker[];
  /** Markers belonging to the selected town, listed inside its detail panel. */
  townMarkers?: MapMarker[];
  allZones: MapZone[];
  getInfluence: (oid: string) => any;
  onFocusMarker: (marker: MapMarker) => void;
  setCustomRightSide: (value: string) => void;
  setSelectedMarker: (marker: MapMarker | undefined) => void;
  markerSearch: string;
  onMarkerSearchChange: (value: string) => void;
  onClearLocation?: (marker: MapMarker) => void;
  onTeleportToGuildKeep?: () => void | Promise<void>;
  isTeleportingToGuildKeep?: boolean;
}

const RightSidePanel: React.FC<RightSidePanelProps> = ({
  customRightSide,
  selectedMarker,
  echoesOfZone,
  lootRecommendations,
  playerInfo,
  mapMarkers,
  townMarkers,
  allZones,
  getInfluence,
  onFocusMarker,
  setCustomRightSide,
  setSelectedMarker,
  markerSearch,
  onMarkerSearchChange,
  onClearLocation,
  onTeleportToGuildKeep,
  isTeleportingToGuildKeep,
}) => {
  const markerTypeOrder: MapMarkerType[] = [
    MapMarkerType.QuestAccept,
    MapMarkerType.QuestFinish,
    MapMarkerType.QuestStepGoal,
    MapMarkerType.ClassTrainer,
    MapMarkerType.PoisonMerchant,
    MapMarkerType.PotionMerchant,
    MapMarkerType.ArrowMerchant,
    MapMarkerType.VaultMerchant,
    MapMarkerType.ArmorMerchant,
    MapMarkerType.WeaponMerchant,
    MapMarkerType.DyeMerchant,
    MapMarkerType.Healer,
    MapMarkerType.BindStone,
    MapMarkerType.Recharger,
    MapMarkerType.SupplyCamp,
    MapMarkerType.ScoutCamp,
    MapMarkerType.Gravestone,
    MapMarkerType.EmptyLot,
    MapMarkerType.Town,
    MapMarkerType.Dungeon,
    MapMarkerType.PortCamp,
    MapMarkerType.EchoCamp,
    MapMarkerType.Keep,
    MapMarkerType.RelicTemple,
    MapMarkerType.SharedLocation,
    MapMarkerType.LootRecommendation,
    MapMarkerType.Boss,
  ];
  const markerTypeLabels: Partial<Record<MapMarkerType, string>> = {
    [MapMarkerType.MainPlayer]: "You",
    [MapMarkerType.QuestAccept]: "Quest Starts",
    [MapMarkerType.QuestFinish]: "Quest Turn-ins",
    [MapMarkerType.QuestStepGoal]: "Quest Goals",
    [MapMarkerType.Town]: "Towns",
    [MapMarkerType.Dungeon]: "Dungeons",
    [MapMarkerType.Keep]: "Keeps",
    [MapMarkerType.RelicTemple]: "Relic Temples",
    [MapMarkerType.PortCamp]: "Port Camps",
    [MapMarkerType.EchoCamp]: "Echo Camps",
    [MapMarkerType.ClassTrainer]: "Class Trainers",
    [MapMarkerType.PoisonMerchant]: "Poison Merchants",
    [MapMarkerType.PotionMerchant]: "Potion Merchants",
    [MapMarkerType.ArrowMerchant]: "Arrow Merchants",
    [MapMarkerType.VaultMerchant]: "Vault Keepers",
    [MapMarkerType.ArmorMerchant]: "Armor Merchants",
    [MapMarkerType.WeaponMerchant]: "Weapon Merchants",
    [MapMarkerType.DyeMerchant]: "Dye Merchants",
    [MapMarkerType.Healer]: "Healers",
    [MapMarkerType.BindStone]: "Bind Stones",
    [MapMarkerType.Recharger]: "Rechargers",
    [MapMarkerType.SupplyCamp]: "Supply Camps",
    [MapMarkerType.ScoutCamp]: "Scout Camps",
    [MapMarkerType.Gravestone]: "Gravestones",
    [MapMarkerType.EmptyLot]: "Empty Lots",
    [MapMarkerType.LootRecommendation]: "Loot",
    [MapMarkerType.Boss]: "Bosses",
    [MapMarkerType.SharedLocation]: "Shared Locations",
  };
  const markerTypeIcons: Partial<Record<MapMarkerType, string>> = {
    [MapMarkerType.QuestAccept]: "/client/maps/objects/quest_accept_icon.webp",
    [MapMarkerType.QuestFinish]: "/client/maps/objects/quest_finish_icon.webp",
    [MapMarkerType.ClassTrainer]: "/client/maps/objects/class_trainer.webp",
    [MapMarkerType.PoisonMerchant]: getServiceMarkerIcon(
      MapMarkerType.PoisonMerchant,
    ),
    [MapMarkerType.PotionMerchant]: getServiceMarkerIcon(
      MapMarkerType.PotionMerchant,
    ),
    [MapMarkerType.ArrowMerchant]: getServiceMarkerIcon(
      MapMarkerType.ArrowMerchant,
    ),
    [MapMarkerType.VaultMerchant]: getServiceMarkerIcon(
      MapMarkerType.VaultMerchant,
    ),
    [MapMarkerType.ArmorMerchant]: getServiceMarkerIcon(
      MapMarkerType.ArmorMerchant,
    ),
    [MapMarkerType.WeaponMerchant]: getServiceMarkerIcon(
      MapMarkerType.WeaponMerchant,
    ),
    [MapMarkerType.DyeMerchant]: getServiceMarkerIcon(
      MapMarkerType.DyeMerchant,
    ),
    [MapMarkerType.Healer]: getServiceMarkerIcon(MapMarkerType.Healer),
    [MapMarkerType.BindStone]: getServiceMarkerIcon(MapMarkerType.BindStone),
    [MapMarkerType.Recharger]: getServiceMarkerIcon(MapMarkerType.Recharger),
    [MapMarkerType.SupplyCamp]: getServiceMarkerIcon(MapMarkerType.SupplyCamp),
    [MapMarkerType.ScoutCamp]: getServiceMarkerIcon(MapMarkerType.ScoutCamp),
    [MapMarkerType.Gravestone]: "/client/maps/objects/gravestone_marker.webp",
    [MapMarkerType.EmptyLot]: "/client/maps/objects/empty_lot_marker.webp",
    [MapMarkerType.PortCamp]: "/client/maps/objects/spawncamp.webp",
    [MapMarkerType.EchoCamp]: "/client/maps/objects/lostsouls.webp",
    [MapMarkerType.SharedLocation]: "/client/ui/map-markers-icon.webp",
    [MapMarkerType.Dungeon]: "/client/maps/objects/dungeon_icon.webp",
  };
  const markerTypeStyles: Partial<Record<MapMarkerType, { text: string }>> = {
    [MapMarkerType.QuestAccept]: {
      text: "text-yellow-200",
    },
    [MapMarkerType.QuestFinish]: {
      text: "text-orange-200",
    },
    [MapMarkerType.ClassTrainer]: {
      text: "text-sky-200",
    },
    [MapMarkerType.PoisonMerchant]: {
      text: "text-purple-200",
    },
    [MapMarkerType.PotionMerchant]: {
      text: "text-blue-200",
    },
    [MapMarkerType.ArrowMerchant]: {
      text: "text-amber-200",
    },
    [MapMarkerType.VaultMerchant]: {
      text: "text-yellow-200",
    },
    [MapMarkerType.ArmorMerchant]: {
      text: "text-slate-200",
    },
    [MapMarkerType.WeaponMerchant]: {
      text: "text-red-200",
    },
    [MapMarkerType.DyeMerchant]: {
      text: "text-pink-200",
    },
    [MapMarkerType.Healer]: {
      text: "text-red-200",
    },
    [MapMarkerType.BindStone]: {
      text: "text-cyan-200",
    },
    [MapMarkerType.Recharger]: {
      text: "text-blue-200",
    },
    [MapMarkerType.SupplyCamp]: {
      text: "text-amber-200",
    },
    [MapMarkerType.ScoutCamp]: {
      text: "text-emerald-200",
    },
    [MapMarkerType.Keep]: {
      text: "text-red-200",
    },
    [MapMarkerType.RelicTemple]: {
      text: "text-yellow-100",
    },
    [MapMarkerType.Gravestone]: {
      text: "text-indigo-200",
    },
    [MapMarkerType.EmptyLot]: {
      text: "text-amber-100",
    },
    [MapMarkerType.Dungeon]: {
      text: "text-neutral-200",
    },
  };

  const getMarkerIcon = (marker: MapMarker, type: MapMarkerType) => {
    if (marker.metadata?.isAreaTask) {
      return "/client/maps/objects/area_task_icon.webp";
    }

    if (type === MapMarkerType.Dungeon) {
      return getDungeonMarkerImage(marker);
    }

    if (marker.imagePath) {
      return `/client/maps/objects/${marker.imagePath}`;
    }

    if (type === MapMarkerType.Keep || type === MapMarkerType.RelicTemple) {
      switch (marker.metadata?.realm) {
        case 1:
          return "/client/maps/objects/keep_alb.webp";
        case 2:
          return "/client/maps/objects/keep_mid.webp";
        case 3:
          return "/client/maps/objects/keep_hib.webp";
        default:
          return "/client/maps/objects/keep_none.webp";
      }
    }

    return markerTypeIcons[type] ?? null;
  };

  const zoneNameById = useMemo(() => {
    return new Map(allZones.map((zone) => [zone.ZoneID, zone.ZoneName]));
  }, [allZones]);

  const regionNameById = useMemo(() => {
    return new Map(
      Object.values(regionData).map((region: any) => [
        region.RegionID,
        region.RegionName,
      ]),
    );
  }, []);

  const getMarkerZoneName = (marker: MapMarker) => {
    if (marker.zoneId == null) {
      return "-";
    }

    return zoneNameById.get(marker.zoneId) ?? `Zone ${marker.zoneId}`;
  };

  const getMarkerRegionName = (marker: MapMarker) => {
    const regionId =
      marker.metadata?.regionId ??
      allZones.find((zone) => zone.ZoneID === marker.zoneId)?.RegionID;

    if (regionId == null) {
      return "-";
    }

    return regionNameById.get(Number(regionId)) ?? `Region ${regionId}`;
  };

  const visibleMarkerCount = useMemo(
    () =>
      mapMarkers.filter(
        (marker) =>
          marker.type !== MapMarkerType.MainPlayer &&
          marker.type !== MapMarkerType.GroupMember,
      ).length,
    [mapMarkers],
  );

  // Grouped by type and ordered by `markerTypeOrder`, which puts quests first.
  const groupMarkersByType = (markers: MapMarker[]) =>
    Object.entries(
      markers.reduce<Record<string, MapMarker[]>>((groups, marker) => {
        const type = marker.type || MapMarkerType.Town;
        groups[type] = groups[type] || [];
        groups[type].push(marker);
        return groups;
      }, {}),
    ).sort(([a], [b]) => {
      const orderA = markerTypeOrder.indexOf(a as MapMarkerType);
      const orderB = markerTypeOrder.indexOf(b as MapMarkerType);

      if (orderA !== -1 || orderB !== -1) {
        return (orderA === -1 ? 999 : orderA) - (orderB === -1 ? 999 : orderB);
      }

      return (markerTypeLabels[a as MapMarkerType] || a).localeCompare(
        markerTypeLabels[b as MapMarkerType] || b,
      );
    });

  const markerGroups = useMemo(() => {
    const query = markerSearch.trim().toLowerCase();

    return groupMarkersByType(
      mapMarkers
        .filter(
          (marker) =>
            marker.type !== MapMarkerType.MainPlayer &&
            marker.type !== MapMarkerType.GroupMember,
        )
        .filter((marker) => {
          if (!query) return true;
          const typeLabel = markerTypeLabels[marker.type] || marker.type;
          const zoneName = getMarkerZoneName(marker);
          return (
            marker.name.toLowerCase().includes(query) ||
            typeLabel.toLowerCase().includes(query) ||
            zoneName.toLowerCase().includes(query) ||
            String(marker.zoneId ?? "").includes(query)
          );
        }),
    );
  }, [mapMarkers, markerSearch, zoneNameById]);

  const townMarkerGroups = useMemo(
    () => groupMarkersByType(townMarkers ?? []),
    [townMarkers],
  );

  const renderMarkerGroups = (
    groups: [string, MapMarker[]][],
    options: { showZone?: boolean } = {},
  ) => (
    <div className="space-y-2">
      {groups.map(([type, markers]) => {
        const markerType = type as MapMarkerType;
        const style = markerTypeStyles[markerType] ?? {
          text: "text-neutral-200",
        };

        return (
          <div key={type} className="border border-neutral-800 bg-black/50">
            <div className="flex h-[27px] items-center justify-between border-b border-neutral-800 bg-neutral-900/80 px-2">
              <span
                className={`truncate pr-2 ysabeauBold text-[13px] leading-none ${style.text}`}
              >
                {markerTypeLabels[markerType] || type}
              </span>
              <span className="min-w-[26px] border border-neutral-700 bg-black px-1 text-center text-[11px] leading-[17px] text-neutral-300">
                {markers.length}
              </span>
            </div>
            <div className="flex flex-col">
              {markers
                .slice()
                .sort((a, b) => a.name.localeCompare(b.name))
                .map((marker) => {
                  const icon = getMarkerIcon(marker, markerType);

                  return (
                    <BTTooltip key={marker.id} tooltip={marker.name}>
                      <button
                        onClick={() => onFocusMarker(marker)}
                        className="group flex h-[38px] w-full items-center gap-2 border-b border-neutral-900 bg-black/55 px-2 text-left text-sm text-neutral-100 last:border-b-0 hover:bg-neutral-900"
                      >
                        <span className="flex h-[28px] w-[28px] shrink-0 items-center justify-center border border-neutral-800 bg-neutral-950">
                          {icon ? (
                            <img
                              src={icon}
                              alt=""
                              className="max-h-[24px] max-w-[24px] object-contain"
                              draggable={false}
                            />
                          ) : (
                            <span
                              className={`text-[15px] leading-none ${style.text}`}
                            >
                              +
                            </span>
                          )}
                        </span>
                        <span className="min-w-0 flex-1">
                          <span className="block truncate leading-[16px] text-neutral-100 group-hover:text-white">
                            {marker.name}
                          </span>
                          {options.showZone !== false && (
                            <span className="block truncate text-[11px] leading-[13px] text-neutral-500">
                              {getMarkerZoneName(marker)}
                            </span>
                          )}
                        </span>
                      </button>
                    </BTTooltip>
                  );
                })}
            </div>
          </div>
        );
      })}
    </div>
  );

  if (selectedMarker) {
    return (
      <div
        className={`w-full ${
          isCompanionWindow ? "" : "border border-[#4a4540]/45"
        } bg-neutral-950 text-left shadow-[0_8px_18px_rgba(0,0,0,0.55)]`}
      >
        <div className="flex h-[34px] items-center gap-2 border-b border-neutral-800 bg-black px-2">
          <BTTooltip tooltip="Back">
            <button
              aria-label="Back"
              onClick={() => {
                setSelectedMarker(undefined);
                setCustomRightSide("");
              }}
              className="flex h-[24px] w-[24px] items-center justify-center border border-neutral-700 bg-neutral-950 text-neutral-200 hover:border-neutral-500 hover:bg-neutral-900"
            >
              <svg
                xmlns="http://www.w3.org/2000/svg"
                fill="none"
                viewBox="0 0 24 24"
                strokeWidth={1.5}
                stroke="currentColor"
                className="size-4"
              >
                <path
                  strokeLinecap="round"
                  strokeLinejoin="round"
                  d="M15.75 19.5 8.25 12l7.5-7.5"
                />
              </svg>
            </button>
          </BTTooltip>
          <div className="min-w-0 flex-1 leading-none">
            <div className="truncate ysabeauBold text-sm leading-none text-btgold">
              {selectedMarker?.name}
            </div>
            <div className="text-[10px] leading-none text-neutral-500">
              {getMarkerZoneName(selectedMarker)}
            </div>
          </div>
        </div>
        <div className="custom-scrollbar h-[591px] overflow-y-auto bg-neutral-950/90 p-2">
          <SelectedMapMarker
            mapMarker={selectedMarker}
            playerInfo={playerInfo}
            getInfluence={getInfluence}
            zoneName={getMarkerZoneName(selectedMarker)}
            regionName={getMarkerRegionName(selectedMarker)}
            onTeleportToGuildKeep={onTeleportToGuildKeep}
            isTeleportingToGuildKeep={isTeleportingToGuildKeep}
            onClearLocation={onClearLocation}
          />
          {townMarkerGroups.length > 0 && (
            <div className="mt-2">
              <div className="mb-1 text-[11px] uppercase leading-none text-neutral-500">
                In this town
              </div>
              {renderMarkerGroups(townMarkerGroups, { showZone: false })}
            </div>
          )}
        </div>
      </div>
    );
  }

  if (customRightSide === "echoes") {
    return (
      <div className="w-full">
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
    );
  }

  if (customRightSide === "loot") {
    return (
      <div className="w-full">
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
    );
  }

  if (customRightSide === "markers") {
    return (
      <div
        className={`w-full ${
          isCompanionWindow ? "" : "border border-[#4a4540]/45"
        } bg-neutral-950 text-left shadow-[0_8px_18px_rgba(0,0,0,0.55)]`}
      >
        <div className="flex h-[34px] items-center gap-2 border-b border-neutral-800 bg-black px-2">
          <BTTooltip tooltip="Back">
            <button
              aria-label="Back"
              onClick={() => setCustomRightSide("")}
              className="flex h-[24px] w-[24px] items-center justify-center border border-neutral-700 bg-neutral-950 text-neutral-200 hover:border-neutral-500 hover:bg-neutral-900"
            >
              <svg
                xmlns="http://www.w3.org/2000/svg"
                fill="none"
                viewBox="0 0 24 24"
                strokeWidth={1.5}
                stroke="currentColor"
                className="size-4"
              >
                <path
                  strokeLinecap="round"
                  strokeLinejoin="round"
                  d="M15.75 19.5 8.25 12l7.5-7.5"
                />
              </svg>
            </button>
          </BTTooltip>
          <div className="min-w-0 flex-1 leading-none">
            <div className="truncate ysabeauBold text-sm leading-none text-btgold">
              Markers
            </div>
            <div className="text-[10px] leading-none text-neutral-500">
              {visibleMarkerCount} visible
            </div>
          </div>
        </div>

        <div className="border-b border-neutral-800 bg-neutral-900/70 p-2">
          <div className="flex h-[34px] items-center border border-neutral-700 bg-black px-2 focus-within:border-[#4a4540]">
            <span className="mr-2 text-sm text-neutral-500">Search</span>
            <input
              value={markerSearch}
              onChange={(event) => onMarkerSearchChange(event.target.value)}
              placeholder="name, type, or zone"
              className="h-full min-w-0 flex-1 bg-transparent text-sm text-neutral-100 placeholder:text-neutral-600 focus:outline-none"
            />
          </div>
        </div>

        <div className="custom-scrollbar h-[538px] overflow-y-auto bg-neutral-950/90 p-2">
          {markerGroups.length === 0 ? (
            <div className="flex h-[140px] items-center justify-center border border-neutral-800 bg-black/60 text-sm text-neutral-300">
              No markers match.
            </div>
          ) : (
            renderMarkerGroups(markerGroups)
          )}
        </div>
      </div>
    );
  }

  return null;
};

export default RightSidePanel;
