import { open as openShell } from "@tauri-apps/plugin-shell";

import type { HotkeyActionId } from "../hotkeys/hotkeyActions";
import { isTauri } from "../http/http";
import { LINK_URLS } from "../websockets/handlers/OpenLinkHandler";
import { openWindow } from "../websockets/handlers/OpenWindowHandler";

export type MenuItem = {
  /** Stable key for the per-item toggle stored in config.json. */
  id: string;
  label: string;
  icon: string;
  btIcon: string;
  /** BTUI window the button opens, unless it opens a `link` instead. */
  windowName?: string;
  /** External page the button opens in the player's browser. */
  link?: string;
  hotkeyAction?: HotkeyActionId;
  /** Whether the item is in the menu until the player says otherwise. */
  defaultEnabled: boolean;
};

export const MENU_ITEMS: MenuItem[] = [
  {
    id: "inventory",
    label: "Inventory",
    icon: "/btui-menu/bags.png",
    btIcon: "/btui-menu/bt/bags.webp",
    windowName: "Inventory",
    hotkeyAction: "inventory",
    defaultEnabled: true,
  },
  {
    id: "craft",
    label: "Craft",
    icon: "/btui-menu/craft.png",
    btIcon: "/btui-menu/bt/crafting_side.webp",
    windowName: "Craft",
    hotkeyAction: "craft",
    defaultEnabled: true,
  },
  {
    id: "group",
    label: "Group",
    icon: "/btui-menu/group.png",
    btIcon: "/btui-menu/bt/group.webp",
    windowName: "Group",
    hotkeyAction: "group",
    defaultEnabled: true,
  },
  {
    id: "map",
    label: "Map",
    icon: "/btui-menu/map.png",
    btIcon: "/btui-menu/bt/map.webp",
    windowName: "Map",
    hotkeyAction: "map",
    defaultEnabled: true,
  },
  {
    id: "items",
    label: "Items",
    icon: "/btui-menu/wiki.png",
    btIcon: "/btui-menu/bt/item_database.webp",
    windowName: "Items",
    hotkeyAction: "itemDatabase",
    defaultEnabled: true,
  },
  {
    id: "templateBuilder",
    label: "Template Builder",
    icon: "/btui-menu/bt/template.webp",
    btIcon: "/btui-menu/bt/template.webp",
    windowName: "Template",
    hotkeyAction: "templateBuilder",
    defaultEnabled: false,
  },
  {
    id: "keepReforge",
    label: "Keep Reforge",
    // Only the Blackthorn-styled art exists for this one, so both menu
    // variants share it.
    icon: "/btui-menu/bt/keep_reforge.webp",
    btIcon: "/btui-menu/bt/keep_reforge.webp",
    windowName: "KeepReforge",
    defaultEnabled: false,
  },
  {
    id: "wiki",
    label: "Wiki",
    icon: "/btui-menu/wiki.png",
    btIcon: "/btui-menu/bt/wiki.webp",
    link: LINK_URLS.wiki,
    defaultEnabled: true,
  },
];

/** Runs whatever the button does: a BTUI window, or a page in the browser. */
export async function activateMenuItem(item: MenuItem): Promise<void> {
  if (item.link) {
    // The overlay has no browser of its own, so links go to the player's.
    if (isTauri) await openShell(item.link);
    else window.open(item.link, "_blank");
    return;
  }

  if (item.windowName) await openWindow({ WindowName: item.windowName });
}

/** Per-item on/off overrides; anything absent falls back to `defaultEnabled`. */
export type MenuItemOverrides = Record<string, boolean>;

export const normalizeMenuItemOverrides = (
  value: unknown,
): MenuItemOverrides => {
  if (!value || typeof value !== "object") return {};

  const overrides: MenuItemOverrides = {};
  for (const item of MENU_ITEMS) {
    const enabled = (value as Record<string, unknown>)[item.id];
    if (typeof enabled === "boolean") {
      overrides[item.id] = enabled;
    }
  }
  return overrides;
};

export const isMenuItemEnabled = (
  item: MenuItem,
  overrides: MenuItemOverrides,
): boolean => overrides[item.id] ?? item.defaultEnabled;

export const getEnabledMenuItems = (overrides: MenuItemOverrides): MenuItem[] =>
  MENU_ITEMS.filter((item) => isMenuItemEnabled(item, overrides));
