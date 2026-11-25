import { openExternal as openShell } from "../runtime";

import { openWindow } from "../websockets/handlers/OpenWindowHandler";

export type MenuItem = {
  /** Stable key for the per-item toggle stored in config.json. */
  id: string;
  label: string;
  /** Shorter text for the chip under the icon, which fits about seven letters. */
  shortLabel?: string;
  icon: string;
  btIcon: string;
  /** BTUI window the button opens, unless it opens a `link` instead. */
  windowName?: string;
  /** External page the button opens in the player's browser. */
  link?: string;
  /** Whether the item is in the menu until the player says otherwise. */
  defaultEnabled: boolean;
};

/** The craft button also carries the craft-order bid badge. */
export const CRAFT_ITEM_ID = "craft";

/** The group button also carries the pending join-request badge. */
export const GROUP_ITEM_ID = "group";

/** The standing button wears the emblem of whichever realm the player is on. */
export const STANDING_ITEM_ID = "standing";

const STANDING_REALM_ICONS: Record<number, string> = {
  1: "/btui-menu/bt/cup.webp",
  2: "/btui-menu/bt/hammer.webp",
  3: "/btui-menu/bt/tree.webp",
};

/** The icon to draw for an item, given the realm of the logged-in player (0 when unknown). */
export const getMenuItemIcon = (
  item: MenuItem,
  realm: number,
  useBTVariant: boolean,
): string => {
  if (item.id === STANDING_ITEM_ID) {
    return STANDING_REALM_ICONS[realm] ?? item.btIcon;
  }
  return useBTVariant ? item.btIcon : item.icon;
};

export const MENU_ITEMS: MenuItem[] = [
  {
    id: "inventory",
    label: "Inventory",
    icon: "/btui-menu/bags.png",
    btIcon: "/btui-menu/bt/bags.webp",
    windowName: "Inventory",
    defaultEnabled: true,
  },
  {
    id: "character",
    label: "Character",
    shortLabel: "Char",
    icon: "/btui-menu/character.png",
    btIcon: "/btui-menu/bt/character.webp",
    // Same window /character opens.
    windowName: "CharacterBags",
    defaultEnabled: true,
  },
  {
    id: CRAFT_ITEM_ID,
    label: "Craft",
    icon: "/btui-menu/craft.png",
    btIcon: "/btui-menu/bt/crafting.webp",
    windowName: "Craft",
    defaultEnabled: true,
  },
  {
    id: GROUP_ITEM_ID,
    label: "Group",
    icon: "/btui-menu/group.png",
    btIcon: "/btui-menu/bt/group.webp",
    windowName: "Group",
    defaultEnabled: true,
  },
  {
    id: "map",
    label: "Map",
    icon: "/btui-menu/map.png",
    btIcon: "/btui-menu/bt/map.webp",
    windowName: "Map",
    defaultEnabled: true,
  },
  {
    id: "items",
    label: "Items",
    icon: "/btui-menu/wiki.png",
    btIcon: "/btui-menu/bt/item_database.webp",
    windowName: "Items",
    defaultEnabled: true,
  },
  {
    id: STANDING_ITEM_ID,
    label: "Standing",
    // Swapped for the player's realm emblem at render time; see getMenuItemIcon.
    icon: STANDING_REALM_ICONS[1],
    btIcon: STANDING_REALM_ICONS[1],
    windowName: "Standing",
    defaultEnabled: true,
  },
  {
    id: "wiki",
    label: "Wiki",
    icon: "/btui-menu/wiki.png",
    btIcon: "/btui-menu/bt/wiki.webp",
    windowName: "Wiki",
    defaultEnabled: true,
  },
];

/** Runs whatever the button does: a BTUI window, or a page in the browser. */
export async function activateMenuItem(item: MenuItem): Promise<void> {
  if (item.link) {
    // The overlay has no browser of its own, so links go to the player's.
    await openShell(item.link);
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
