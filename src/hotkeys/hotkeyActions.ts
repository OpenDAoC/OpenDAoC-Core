import { isTauri } from "../http/http";
import { openWindow } from "../websockets/handlers/OpenWindowHandler";

export type HotkeyActionId =
  | "map"
  | "craft"
  | "inventory"
  | "group"
  | "keyBindings"
  | "marketExplorer"
  | "itemDatabase"
  | "commandCenter"
  | "miniMenu"
  | "ezCompass";

export interface HotkeyActionDefinition {
  id: HotkeyActionId;
  category: "Windows" | "Tools" | "Interface";
  label: string;
  description: string;
  defaultBinding: string;
  windowName: string;
  globalSafe?: boolean;
}

export type KeyBindings = Partial<Record<HotkeyActionId, string>>;

export const HOTKEY_ACTIONS: HotkeyActionDefinition[] = [
  {
    id: "map",
    category: "Windows",
    label: "BTMap",
    description: "Open or hide the main map window.",
    defaultBinding: "",
    windowName: "Map",
  },
  {
    id: "craft",
    category: "Windows",
    label: "Craft",
    description: "Open or hide the crafting window.",
    defaultBinding: "",
    windowName: "Craft",
  },
  {
    id: "inventory",
    category: "Windows",
    label: "Inventory",
    description: "Open the character inventory.",
    defaultBinding: "",
    windowName: "Inventory",
  },
  {
    id: "group",
    category: "Windows",
    label: "Group",
    description: "Open or hide the group finder and group management window.",
    defaultBinding: "",
    windowName: "Group",
  },
  {
    id: "keyBindings",
    category: "Interface",
    label: "Keybindings",
    description: "Open the launcher keybinding settings.",
    defaultBinding: "",
    windowName: "KeyBindings",
    globalSafe: true,
  },
  {
    id: "marketExplorer",
    category: "Tools",
    label: "Market Explorer",
    description: "Open the auction house and market explorer.",
    defaultBinding: "",
    windowName: "MarketExplorer",
    globalSafe: true,
  },
  {
    id: "itemDatabase",
    category: "Tools",
    label: "Item Database",
    description: "Open the item database.",
    defaultBinding: "",
    windowName: "Items",
    globalSafe: true,
  },
  {
    id: "commandCenter",
    category: "Tools",
    label: "Command Center",
    description: "Open the command autocomplete center.",
    defaultBinding: "",
    windowName: "CommandCenter",
    globalSafe: true,
  },
  {
    id: "miniMenu",
    category: "Interface",
    label: "BT Menu",
    description: "Open or hide the Blackthorn menu.",
    defaultBinding: "",
    windowName: "BTMenu",
    globalSafe: true,
  },
  {
    id: "ezCompass",
    category: "Interface",
    label: "Compass",
    description: "Open or hide the marker compass.",
    defaultBinding: "",
    windowName: "EzCompass",
    globalSafe: true,
  },
];

export const HOTKEY_ACTION_BY_ID = Object.fromEntries(
  HOTKEY_ACTIONS.map((action) => [action.id, action]),
) as Record<HotkeyActionId, HotkeyActionDefinition>;

export const DEFAULT_KEY_BINDINGS: Record<HotkeyActionId, string> =
  HOTKEY_ACTIONS.reduce(
    (bindings, action) => {
      bindings[action.id] = action.defaultBinding;
      return bindings;
    },
    {} as Record<HotkeyActionId, string>,
  );

export function recordHotkeyDebug(message: string, details?: unknown) {
  const entry = {
    at: new Date().toISOString(),
    message,
    details,
  };

  console.info("[Hotkeys]", message, details ?? "");

  try {
    const previous = JSON.parse(
      localStorage.getItem("bt_hotkey_debug") || "[]",
    ) as (typeof entry)[];
    localStorage.setItem(
      "bt_hotkey_debug",
      JSON.stringify([...previous.slice(-49), entry]),
    );
    window.dispatchEvent(new CustomEvent("bt-hotkey-debug", { detail: entry }));
  } catch {
    // Debug logging must never break hotkeys.
  }
}

export function normalizeKeyBindings(
  bindings?: KeyBindings | null,
): KeyBindings {
  return {
    ...DEFAULT_KEY_BINDINGS,
    ...(bindings ?? {}),
  };
}

export function normalizeHotkeyBinding(binding: string): string {
  return binding
    .split("+")
    .map((part) => part.trim())
    .filter(Boolean)
    .map((part) => {
      const lower = part.toLowerCase();
      if (lower === "control" || lower === "ctrl") return "Ctrl";
      if (lower === "option") return "Alt";
      if (lower === "cmd" || lower === "command" || lower === "meta")
        return "Meta";
      if (lower === "esc") return "Escape";
      if (part.length === 1) return part.toUpperCase();
      return part.charAt(0).toUpperCase() + part.slice(1);
    })
    .join("+");
}

export function bindingToTauriShortcut(binding: string): string {
  return normalizeHotkeyBinding(binding)
    .split("+")
    .map((part) => (part === "Ctrl" ? "CommandOrControl" : part))
    .join("+");
}

export function isRuntimePhysicalKeyBinding(binding: string): boolean {
  const parts = normalizeHotkeyBinding(binding).split("+");
  const key = parts.pop();
  const modifiers = new Set(["Ctrl", "Alt", "Shift", "Meta"]);

  return Boolean(
    key && /^[A-Z0-9]$/.test(key) && parts.every((part) => modifiers.has(part)),
  );
}

export function buildRuntimeHotkeyBindings(
  bindings: KeyBindings,
): Record<string, HotkeyActionId> {
  return Object.fromEntries(
    HOTKEY_ACTIONS.flatMap((action) => {
      const binding = normalizeHotkeyBinding(bindings[action.id] ?? "");
      if (!isRuntimePhysicalKeyBinding(binding)) return [];
      return [[binding, action.id]];
    }),
  );
}

export function isSingleKeyBinding(binding: string): boolean {
  return normalizeHotkeyBinding(binding).split("+").length === 1;
}

export async function runHotkeyAction(actionId: HotkeyActionId) {
  const action = HOTKEY_ACTION_BY_ID[actionId];
  if (!action) {
    recordHotkeyDebug("action missing", { actionId });
    return;
  }

  if (!isTauri) {
    recordHotkeyDebug("action ignored outside Tauri", action);
    return;
  }

  recordHotkeyDebug("running action", {
    actionId,
    windowName: action.windowName,
  });
  await openWindow({ WindowName: action.windowName });
}
