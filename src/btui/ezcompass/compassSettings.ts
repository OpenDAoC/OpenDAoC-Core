import { useCallback, useEffect, useState } from "react";

import { MapMarkerType } from "../components/MapMarker";
import { markerTypeLabels } from "../map/markerSettings";

export const COMPASS_SETTINGS_STORAGE_KEY = "btui-ezcompass-settings";

/** Broadcast so a second copy of the window - or the settings panel in the one
 *  that is open - relays the moment anything changes. */
export const COMPASS_SETTINGS_EVENT = "btui-ezcompass-settings-changed";

export const MIN_COMPASS_WIDTH = 240;
export const MAX_COMPASS_WIDTH = 1200;
export const MIN_COMPASS_FOV = 60;
export const MAX_COMPASS_FOV = 300;
export const MIN_COMPASS_RANGE = 500;
export const MAX_COMPASS_RANGE = 25000;
export const MIN_COMPASS_SCALE = 0.6;
export const MAX_COMPASS_SCALE = 2;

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

export const readCompassSettings = (): CompassSettings => {
  try {
    const raw = localStorage.getItem(COMPASS_SETTINGS_STORAGE_KEY);
    if (!raw) return normalizeCompassSettings(undefined);
    return normalizeCompassSettings(
      JSON.parse(raw) as Partial<CompassSettings>,
    );
  } catch {
    return normalizeCompassSettings(undefined);
  }
};

export const writeCompassSettings = (settings: CompassSettings): void => {
  try {
    localStorage.setItem(
      COMPASS_SETTINGS_STORAGE_KEY,
      JSON.stringify(settings),
    );
  } catch {
    // A display preference only - losing it costs the player nothing.
  }
  window.dispatchEvent(
    new CustomEvent(COMPASS_SETTINGS_EVENT, { detail: settings }),
  );
};

/** The compass's settings, kept current with whatever else edits them. */
export const useCompassSettings = () => {
  const [settings, setSettings] =
    useState<CompassSettings>(readCompassSettings);

  useEffect(() => {
    const onChanged = (event: Event) => {
      const detail = (event as CustomEvent<CompassSettings>).detail;
      setSettings(normalizeCompassSettings(detail ?? readCompassSettings()));
    };
    const onStorage = (event: StorageEvent) => {
      if (event.key !== COMPASS_SETTINGS_STORAGE_KEY) return;
      setSettings(readCompassSettings());
    };

    window.addEventListener(COMPASS_SETTINGS_EVENT, onChanged);
    window.addEventListener("storage", onStorage);
    return () => {
      window.removeEventListener(COMPASS_SETTINGS_EVENT, onChanged);
      window.removeEventListener("storage", onStorage);
    };
  }, []);

  const updateSettings = useCallback((patch: Partial<CompassSettings>) => {
    setSettings((current) => {
      const next = normalizeCompassSettings({ ...current, ...patch });
      writeCompassSettings(next);
      return next;
    });
  }, []);

  const setMarkerVisible = useCallback(
    (type: MapMarkerType, visible: boolean) => {
      setSettings((current) => {
        const next = normalizeCompassSettings({
          ...current,
          markerVisibility: { ...current.markerVisibility, [type]: visible },
        });
        writeCompassSettings(next);
        return next;
      });
    },
    [],
  );

  const resetSettings = useCallback(() => {
    const next = normalizeCompassSettings(undefined);
    writeCompassSettings(next);
    setSettings(next);
  }, []);

  return { settings, updateSettings, setMarkerVisible, resetSettings };
};
