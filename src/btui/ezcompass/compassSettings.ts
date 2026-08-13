import { useEffect } from "react";

import {
  canPersistLauncherConfig,
  readLauncherConfigFile,
} from "../../launcherConfig";
import type { UiOptions } from "../../models/config";
import { MapMarkerType } from "../components/MapMarker";
import {
  getBTStoreState,
  setBTStoreState,
  useBTStore,
  type BTStoreValue,
} from "../hooks/useBTStore";
import { markerTypeLabels } from "../map/markerSettings";

/**
 * Where the compass's settings live while the game is running.
 *
 * The compass and the settings window are separate surfaces, and in game both
 * are CEF browsers of their own, so an event raised in one never reaches the
 * other. The shared BTUI store is the channel that does span them - the same
 * one the menu and effect windows' layouts use - so it, not the file, is what
 * these windows read and write as they run. config.json is what the store is
 * seeded from and what the settings window saves back to.
 */
export const COMPASS_SETTINGS_STORE_KEY = "compassSettings";

export const MIN_COMPASS_WIDTH = 240;
export const MAX_COMPASS_WIDTH = 1200;
export const MIN_COMPASS_FOV = 60;
export const MAX_COMPASS_FOV = 300;
export const MIN_COMPASS_RANGE = 500;
export const MAX_COMPASS_RANGE = 25000;
export const MIN_COMPASS_SCALE = 0.6;
export const MAX_COMPASS_SCALE = 2;
export const COMPASS_SCALE_STEP = 0.05;

/** Marker types the compass can point at, in the order the settings list them.
 *  The player's own marker is the compass itself, so it is not on the list, and
 *  neither is loot, whose icon is an item sprite rather than map artwork. */
export const compassMarkerTypes: MapMarkerType[] = [
  MapMarkerType.QuestStepGoal,
  MapMarkerType.QuestAccept,
  MapMarkerType.QuestFinish,
  MapMarkerType.GroupMember,
  MapMarkerType.MapPing,
  MapMarkerType.SharedLocation,
  MapMarkerType.Boss,
  MapMarkerType.Town,
  MapMarkerType.Dungeon,
  MapMarkerType.Keep,
  MapMarkerType.RelicTemple,
  MapMarkerType.PortCamp,
  MapMarkerType.EchoCamp,
  MapMarkerType.Gravestone,
  MapMarkerType.EmptyLot,
  MapMarkerType.SupplyCamp,
  MapMarkerType.ScoutCamp,
  MapMarkerType.ClassTrainer,
  MapMarkerType.Healer,
  MapMarkerType.BindStone,
  MapMarkerType.Recharger,
  MapMarkerType.VaultMerchant,
  MapMarkerType.ArmorMerchant,
  MapMarkerType.WeaponMerchant,
  MapMarkerType.PotionMerchant,
  MapMarkerType.PoisonMerchant,
  MapMarkerType.ArrowMerchant,
  MapMarkerType.DyeMerchant,
];

export const compassMarkerTypeLabels = markerTypeLabels;

/** What the compass points at before the player has said otherwise: the things
 *  that move or that a player is actively heading towards. The static furniture
 *  of a zone - every merchant and trainer in town - is opt-in, or the ribbon is
 *  a wall of icons the moment you walk into a city. */
const DEFAULT_VISIBLE_TYPES = new Set<MapMarkerType>([
  MapMarkerType.QuestStepGoal,
  MapMarkerType.QuestAccept,
  MapMarkerType.QuestFinish,
  MapMarkerType.GroupMember,
  MapMarkerType.MapPing,
  MapMarkerType.SharedLocation,
  MapMarkerType.Boss,
  MapMarkerType.Town,
  MapMarkerType.Dungeon,
  MapMarkerType.Keep,
  MapMarkerType.RelicTemple,
  MapMarkerType.Gravestone,
]);

export type CompassMarkerVisibility = Partial<Record<MapMarkerType, boolean>>;

export interface CompassSettings {
  /** Ribbon width in px, before the window scale. */
  width: number;
  /** Degrees of arc the ribbon spans, centred on where the player is looking. */
  fieldOfView: number;
  /** Markers further away than this are dropped, in game units. */
  range: number;
  scale: number;
  /** Keep markers that fall outside the arc pinned to the nearest edge. */
  pinOffScreen: boolean;
  showCardinals: boolean;
  showDistances: boolean;
  showNames: boolean;
  /** Draw the ribbon's backing plate. Off leaves only the icons and ticks. */
  showBackground: boolean;
  markerVisibility: CompassMarkerVisibility;
}

export const defaultCompassMarkerVisibility: CompassMarkerVisibility =
  compassMarkerTypes.reduce<CompassMarkerVisibility>((visibility, type) => {
    visibility[type] = DEFAULT_VISIBLE_TYPES.has(type);
    return visibility;
  }, {});

export const DEFAULT_COMPASS_SETTINGS: CompassSettings = {
  width: 520,
  fieldOfView: 180,
  range: 6000,
  scale: 1,
  pinOffScreen: true,
  showCardinals: true,
  showDistances: true,
  showNames: false,
  showBackground: true,
  markerVisibility: defaultCompassMarkerVisibility,
};

const clamp = (value: number, min: number, max: number) =>
  Math.min(max, Math.max(min, value));

const normalizeNumber = (
  value: unknown,
  fallback: number,
  min: number,
  max: number,
) => {
  const parsed = Number(value);
  return Number.isFinite(parsed) ? clamp(parsed, min, max) : fallback;
};

const normalizeBoolean = (value: unknown, fallback: boolean) =>
  typeof value === "boolean" ? value : fallback;

export const normalizeCompassSettings = (
  value: Partial<CompassSettings> | undefined | null,
): CompassSettings => {
  const markerVisibility: CompassMarkerVisibility = {
    ...defaultCompassMarkerVisibility,
  };
  const stored = value?.markerVisibility;
  if (stored && typeof stored === "object") {
    for (const type of compassMarkerTypes) {
      const enabled = stored[type];
      if (typeof enabled === "boolean") markerVisibility[type] = enabled;
    }
  }

  return {
    width: Math.round(
      normalizeNumber(
        value?.width,
        DEFAULT_COMPASS_SETTINGS.width,
        MIN_COMPASS_WIDTH,
        MAX_COMPASS_WIDTH,
      ),
    ),
    fieldOfView: Math.round(
      normalizeNumber(
        value?.fieldOfView,
        DEFAULT_COMPASS_SETTINGS.fieldOfView,
        MIN_COMPASS_FOV,
        MAX_COMPASS_FOV,
      ),
    ),
    range: Math.round(
      normalizeNumber(
        value?.range,
        DEFAULT_COMPASS_SETTINGS.range,
        MIN_COMPASS_RANGE,
        MAX_COMPASS_RANGE,
      ),
    ),
    // Two decimals, so the slider steps land on exact percentages.
    scale:
      Math.round(
        normalizeNumber(
          value?.scale,
          DEFAULT_COMPASS_SETTINGS.scale,
          MIN_COMPASS_SCALE,
          MAX_COMPASS_SCALE,
        ) * 100,
      ) / 100,
    pinOffScreen: normalizeBoolean(
      value?.pinOffScreen,
      DEFAULT_COMPASS_SETTINGS.pinOffScreen,
    ),
    showCardinals: normalizeBoolean(
      value?.showCardinals,
      DEFAULT_COMPASS_SETTINGS.showCardinals,
    ),
    showDistances: normalizeBoolean(
      value?.showDistances,
      DEFAULT_COMPASS_SETTINGS.showDistances,
    ),
    showNames: normalizeBoolean(
      value?.showNames,
      DEFAULT_COMPASS_SETTINGS.showNames,
    ),
    showBackground: normalizeBoolean(
      value?.showBackground,
      DEFAULT_COMPASS_SETTINGS.showBackground,
    ),
    markerVisibility,
  };
};

export const compassSettingsFromConfig = (
  uiOptions: Partial<UiOptions> | undefined,
): CompassSettings =>
  normalizeCompassSettings(
    uiOptions?.compassSettings as Partial<CompassSettings> | undefined,
  );

/** Publishes the settings to every surface showing the compass. */
export function emitCompassSettings(settings: CompassSettings): void {
  setBTStoreState({
    [COMPASS_SETTINGS_STORE_KEY]: settings as unknown as BTStoreValue,
  });
}

/**
 * Carries the settings saved in config.json into the store so a player's
 * compass comes back as they left it. Only the first read seeds: after that the
 * store is the newer of the two and the file is its last backup.
 */
async function seedCompassSettingsFromConfig(): Promise<void> {
  if (
    !canPersistLauncherConfig ||
    getBTStoreState()[COMPASS_SETTINGS_STORE_KEY]
  ) {
    return;
  }

  try {
    const config = await readLauncherConfigFile();
    if (
      !config.uiOptions?.compassSettings ||
      getBTStoreState()[COMPASS_SETTINGS_STORE_KEY]
    ) {
      return;
    }

    emitCompassSettings(compassSettingsFromConfig(config.uiOptions));
  } catch (error) {
    console.warn(
      "[EzCompass] Failed to read the saved compass settings",
      error,
    );
  }
}

/** The compass's settings, kept current with the settings window as they
 *  change. */
export function useCompassSettings(): CompassSettings {
  const stored = useBTStore((state) => state[COMPASS_SETTINGS_STORE_KEY]);

  useEffect(() => {
    void seedCompassSettingsFromConfig();
  }, []);

  return normalizeCompassSettings(
    stored as unknown as Partial<CompassSettings> | undefined,
  );
}
