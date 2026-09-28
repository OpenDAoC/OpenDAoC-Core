import { MapMarkerType } from "../components/MapMarker";

export type MarkerVisibilitySettings = Partial<Record<MapMarkerType, boolean>>;

export const markerTypeLabels: Partial<Record<MapMarkerType, string>> = {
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
  [MapMarkerType.Boss]: "Named",
  [MapMarkerType.SharedLocation]: "Shared Locations",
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
  [MapMarkerType.Gravestone]: "Gravestones",
  [MapMarkerType.EmptyLot]: "Empty Lots",
  [MapMarkerType.SupplyCamp]: "Supply Camps",
  [MapMarkerType.ScoutCamp]: "Scout Camps",
  [MapMarkerType.MapPing]: "Map Pings",
  [MapMarkerType.EnemyMark]: "Marked Enemies",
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
  MapMarkerType.SharedLocation,
  MapMarkerType.Boss,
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
  MapMarkerType.EnemyMark,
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

/** Only these marker types render a name label. */
export const isMarkerNameVisible = (
  type: MapMarkerType,
  settings: MarkerNameSettings,
): boolean => {
  switch (type) {
    case MapMarkerType.Town:
      return settings.showTownNames;
    case MapMarkerType.Keep:
    case MapMarkerType.RelicTemple:
      return settings.showKeepNames;
    case MapMarkerType.Dungeon:
      return settings.showDungeonNames;
    default:
      return false;
  }
};

/** Saved visibility over the defaults, so a marker type added after the player
 *  last changed these settings still starts out visible. */
export const normalizeMarkerVisibility = (
  saved: Record<string, boolean> | undefined,
): MarkerVisibilitySettings =>
  saved && typeof saved === "object"
    ? { ...defaultMarkerVisibility, ...saved }
    : defaultMarkerVisibility;
