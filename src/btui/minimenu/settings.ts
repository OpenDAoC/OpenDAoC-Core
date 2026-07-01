export type MiniMenuItemId = "craft" | "map" | "inventory" | "group" | "items";

export interface MiniMenuItemDefinition {
  id: MiniMenuItemId;
  label: string;
  windowName: string;
  tooltip?: string;
}

export interface MiniMenuSettings {
  visibleItemIds: MiniMenuItemId[];
  autoOpenOnLogin: boolean;
}

export const MINI_MENU_ITEMS: MiniMenuItemDefinition[] = [
  { id: "craft", label: "Craft", windowName: "Craft" },
  { id: "map", label: "Map", windowName: "Map" },
  {
    id: "inventory",
    label: "Inventory",
    windowName: "Inventory",
    tooltip: "Backpack",
  },
  { id: "group", label: "Grp", windowName: "Group", tooltip: "/grp" },
  {
    id: "items",
    label: "Items",
    windowName: "Items",
    tooltip: "Item Database",
  },
];

export const DEFAULT_VISIBLE_MINI_MENU_ITEM_IDS: MiniMenuItemId[] = [
  "craft",
  "map",
  "inventory",
  "group",
  "items",
];

export const MINI_MENU_SETTINGS_STORAGE_KEY = "btuiMiniMenuSettings";
export const MINI_MENU_SETTINGS_EVENT = "btui-mini-menu-settings-updated";

const DEFAULT_MINI_MENU_SETTINGS: MiniMenuSettings = {
  visibleItemIds: DEFAULT_VISIBLE_MINI_MENU_ITEM_IDS,
  autoOpenOnLogin: true,
};

const MINI_MENU_ITEM_IDS = new Set<MiniMenuItemId>(
  MINI_MENU_ITEMS.map((item) => item.id),
);

function isMiniMenuItemId(value: unknown): value is MiniMenuItemId {
  return (
    typeof value === "string" && MINI_MENU_ITEM_IDS.has(value as MiniMenuItemId)
  );
}

function canUseLocalStorage() {
  return (
    typeof window !== "undefined" && typeof window.localStorage !== "undefined"
  );
}

export function normalizeMiniMenuSettings(value: unknown): MiniMenuSettings {
  if (value == null || typeof value !== "object") {
    return { ...DEFAULT_MINI_MENU_SETTINGS };
  }

  const candidate = value as Partial<MiniMenuSettings>;
  const rawVisibleItemIds = Array.isArray(candidate.visibleItemIds)
    ? candidate.visibleItemIds
    : DEFAULT_VISIBLE_MINI_MENU_ITEM_IDS;
  const visibleItemIds = rawVisibleItemIds
    .filter(isMiniMenuItemId)
    .filter((id, index, ids) => ids.indexOf(id) === index);

  return {
    visibleItemIds,
    autoOpenOnLogin:
      typeof candidate.autoOpenOnLogin === "boolean"
        ? candidate.autoOpenOnLogin
        : DEFAULT_MINI_MENU_SETTINGS.autoOpenOnLogin,
  };
}

export function readMiniMenuSettings(): MiniMenuSettings {
  if (!canUseLocalStorage()) {
    return { ...DEFAULT_MINI_MENU_SETTINGS };
  }

  try {
    const stored = window.localStorage.getItem(MINI_MENU_SETTINGS_STORAGE_KEY);
    return stored
      ? normalizeMiniMenuSettings(JSON.parse(stored))
      : { ...DEFAULT_MINI_MENU_SETTINGS };
  } catch {
    return { ...DEFAULT_MINI_MENU_SETTINGS };
  }
}

export function writeMiniMenuSettings(
  settings: MiniMenuSettings,
): MiniMenuSettings {
  const normalized = normalizeMiniMenuSettings(settings);

  if (!canUseLocalStorage()) {
    return normalized;
  }

  try {
    window.localStorage.setItem(
      MINI_MENU_SETTINGS_STORAGE_KEY,
      JSON.stringify(normalized),
    );
    window.dispatchEvent(
      new CustomEvent(MINI_MENU_SETTINGS_EVENT, { detail: normalized }),
    );
  } catch {
    // Menu preferences are convenience state; failing to persist should not break the menu.
  }

  return normalized;
}

export function getVisibleMiniMenuItems(
  settings: MiniMenuSettings = readMiniMenuSettings(),
): MiniMenuItemDefinition[] {
  const visibleItemIds = new Set(settings.visibleItemIds);
  return MINI_MENU_ITEMS.filter((item) => visibleItemIds.has(item.id));
}

export function shouldAutoOpenMiniMenuOnLogin(): boolean {
  return readMiniMenuSettings().autoOpenOnLogin;
}
