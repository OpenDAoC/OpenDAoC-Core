import { MapMarkerType } from "../components/MapMarker";

export type MarkerVisibilitySettings = Partial<Record<MapMarkerType, boolean>>;

export const MAP_MARKER_VISIBILITY_STORAGE_KEY = "btui-map-marker-visibility";

export const markerTypeLabels: Record<MapMarkerType, string> = {
  [MapMarkerType.QuestAccept]: "Quest Starts",
  [MapMarkerType.QuestFinish]: "Quest Turn-ins",
  [MapMarkerType.MainPlayer]: "You",
  [MapMarkerType.GroupMember]: "Group Members",
  [MapMarkerType.QuestStepGoal]: "Quest Goals",
  [MapMarkerType.Town]: "Towns",
  [MapMarkerType.Dungeon]: "Dungeons",
  [MapMarkerType.Keep]: "Keeps",
  [MapMarkerType.RelicTemple]: "Relic Temples",
  [MapMarkerType.PortCamp]: "Port Camps",
  [MapMarkerType.LootRecommendation]: "Loot",
  [MapMarkerType.Boss]: "Bosses",
  [MapMarkerType.EchoCamp]: "Echo Camps",
  [MapMarkerType.SharedLocation]: "Shared Locations",
  [MapMarkerType.ClassTrainer]: "Class Trainers",
  [MapMarkerType.PoisonMerchant]: "Poison Merchants",
  [MapMarkerType.PotionMerchant]: "Potion Merchants",
  [MapMarkerType.ArrowMerchant]: "Arrow Merchants",
  [MapMarkerType.VaultMerchant]: "Vault Merchants",
  [MapMarkerType.ArmorMerchant]: "Armor Merchants",
  [MapMarkerType.WeaponMerchant]: "Weapon Merchants",
  [MapMarkerType.DyeMerchant]: "Dye Merchants",
  [MapMarkerType.Healer]: "Healers",
  [MapMarkerType.BindStone]: "Bind Stones",
  [MapMarkerType.Recharger]: "Rechargers",
  [MapMarkerType.Gravestone]: "Gravestones",
  [MapMarkerType.EmptyLot]: "Empty Lots",
  [MapMarkerType.SupplyCamp]: "Supply Camps",
  [MapMarkerType.ScoutCamp]: "Scout Camps",
  [MapMarkerType.MapPing]: "Map Pings",
};

export const configurableMarkerTypes: MapMarkerType[] = [
  MapMarkerType.QuestAccept,
  MapMarkerType.QuestFinish,
  MapMarkerType.GroupMember,
  MapMarkerType.QuestStepGoal,
  MapMarkerType.Town,
  MapMarkerType.Dungeon,
  MapMarkerType.Keep,
  MapMarkerType.RelicTemple,
  MapMarkerType.PortCamp,
  MapMarkerType.EchoCamp,
  MapMarkerType.SharedLocation,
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
  MapMarkerType.Gravestone,
  MapMarkerType.EmptyLot,
  MapMarkerType.SupplyCamp,
  MapMarkerType.ScoutCamp,
  MapMarkerType.MapPing,
];

export const defaultMarkerVisibility: MarkerVisibilitySettings =
  configurableMarkerTypes.reduce<MarkerVisibilitySettings>((settings, type) => {
    settings[type] = true;
    return settings;
  }, {});

export interface MarkerNameSettings {
  showTownNames: boolean;
  showKeepNames: boolean;
  showDungeonNames: boolean;
}

/** Only these three marker types render a name label. */
export const isMarkerNameVisible = (
  type: MapMarkerType,
  settings: MarkerNameSettings,
): boolean => {
  switch (type) {
    case MapMarkerType.Town:
      return settings.showTownNames;
    case MapMarkerType.Keep:
      return settings.showKeepNames;
    case MapMarkerType.Dungeon:
      return settings.showDungeonNames;
    default:
      return false;
  }
};

export const readMarkerVisibilitySettings = (): MarkerVisibilitySettings => {
  try {
    const raw = localStorage.getItem(MAP_MARKER_VISIBILITY_STORAGE_KEY);
    if (!raw) return defaultMarkerVisibility;
    const parsed = JSON.parse(raw) as MarkerVisibilitySettings;
    if (!parsed || typeof parsed !== "object") return defaultMarkerVisibility;
    return {
      ...defaultMarkerVisibility,
      ...parsed,
    };
  } catch {
    return defaultMarkerVisibility;
  }
};
