/**
 * The settings categories both settings windows show, in the order they are
 * listed down the sidebar. The launcher window puts its own launcher-only
 * category above these; everything else is shared.
 */

import { COMPASS_ENABLED } from "../btui/ezcompass/compassEnabled";

export interface SettingsCategory {
  id: string;
  label: string;
  description: string;
}

// Temporarily hidden: the UI backup/restore flow is not ready to ship yet.
// Flip to true to bring the tab back — the panel itself is still wired up.
const SHOW_UI_BACKUPS: boolean = false;

const ALL_SHARED_CATEGORIES: SettingsCategory[] = [
  {
    id: "floatingui",
    label: "Floating UI",
    description: "Floating combat and status text drawn over the game.",
  },
  {
    id: "gameplay",
    label: "Gameplay",
    description: "Name plates, rumors and keyboard shortcuts.",
  },
  {
    id: "sounds",
    label: "Sounds",
    description: "How loud the weather is.",
  },
  {
    id: "ini",
    label: "INI Settings",
    description:
      "Copy window layout, chat and other settings to your other characters.",
  },
  {
    id: "interface",
    label: "General Interface",
    description: "Blackthorn UI windows and what opens as you log in.",
  },
  {
    id: "minimenu",
    label: "Mini Menu",
    description: "The Blackthorn UI menu: its buttons, size and spacing.",
  },
  {
    id: "effects",
    label: "Effect Windows",
    description: "How the buff and debuff icons are laid out.",
  },
  {
    id: "movingopacity",
    label: "Moving Opacity",
    description: "Fade Blackthorn UI windows while your character is moving.",
  },
  {
    id: "compass",
    label: "Compass - EXPERIMENTAL, INCOMPLETE FEATURE",
    description: "The in-game compass.",
  },
  {
    id: "backups",
    label: "UI Backups",
    description: "Back up and restore your character UI layout files.",
  },
];

export const SHARED_SETTINGS_CATEGORIES: SettingsCategory[] =
  ALL_SHARED_CATEGORIES.filter(
    (category) =>
      (category.id !== "backups" || SHOW_UI_BACKUPS) &&
      (category.id !== "compass" || COMPASS_ENABLED),
  );

/**
 * Tabs that have since been folded into another one. Whatever asked for the
 * old tab — a tip pointing at its feature, a window reopened with the payload
 * it was given last time — still means the setting, which now lives here.
 */
const RETIRED_CATEGORIES: Record<string, string> = {
  controls: "gameplay",
  nameplates: "gameplay",
};

/**
 * A window can be opened on a specific tab (e.g. from a tip) by passing
 * { category: "gameplay" } as the window's extra data.
 */
export function parseSettingsCategory(
  source: unknown,
  categories: SettingsCategory[],
): string | undefined {
  const data = source as { category?: unknown; tab?: unknown } | null;
  const raw = String(data?.category ?? data?.tab ?? "").toLowerCase();
  const requested = RETIRED_CATEGORIES[raw] ?? raw;
  return categories.find((category) => category.id === requested)?.id;
}
