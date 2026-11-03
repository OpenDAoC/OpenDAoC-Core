import type { MovingOpacitySettings } from "../models/config";
import { WindowType } from "../util";
import { windowSettingsKey } from "./runtime/windowSettingsSurface";

/**
 * Fading a window while the player runs, so the game behind it stays readable
 * without anyone reaching for the opacity slider on the way out of town.
 *
 * Opting in is per window and the opacity is one value shared by all of them:
 * a window's own opacity is what the player chose to see it at while standing
 * still, and this is only how far out of the way it gets while they move. That
 * saved opacity is untouched, so it is what the window returns to.
 */

/** The windows this can be turned on for, in the order the settings list them. */
export const MOVING_OPACITY_WINDOWS = [
  { id: windowSettingsKey(WindowType.AuctionHouse), label: "Auction House" },
  { id: windowSettingsKey(WindowType.Craft), label: "Craft" },
  { id: windowSettingsKey(WindowType.Group), label: "Group" },
  { id: windowSettingsKey(WindowType.Inventory), label: "Inventory" },
  { id: windowSettingsKey(WindowType.ItemDatabase), label: "Item Database" },
  { id: windowSettingsKey(WindowType.Map), label: "Map" },
  { id: windowSettingsKey(WindowType.InGameSettings), label: "Settings" },
] as const;

export const DEFAULT_MOVING_OPACITY: Required<MovingOpacitySettings> = {
  opacity: 0.4,
  windows: {},
};

export const isMovingOpacityEnabled = (
  settings: Required<MovingOpacitySettings>,
  windowKey: string,
): boolean => settings.windows[windowKey] === true;
