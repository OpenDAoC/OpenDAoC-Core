import type { MapWindowSettings } from "../../models/config";
import { MAP_GRID_BRIGHTNESS, MAP_GRID_INTERVAL } from "./MapConstants";
import { defaultMarkerVisibility } from "./markerSettings";

/** Held apart from the map window so the compass and the standalone BTMap read
 *  the same defaults, and so the hook is handed a stable object. */
export const DEFAULT_MAP_SETTINGS: Required<MapWindowSettings> = {
  showAreaRegions: true,
  showAreaLabels: false,
  markerVisibility: defaultMarkerVisibility as Record<string, boolean>,
  onlyShowMyQuests: false,
  showMonsterThreat: true,
  showTownNames: true,
  showKeepNames: true,
  showDungeonNames: true,
  hideGreyNamed: false,
  showGrid: false,
  gridSpacing: MAP_GRID_INTERVAL,
  gridBrightness: MAP_GRID_BRIGHTNESS,
  showQuestsPanel: true,
};
