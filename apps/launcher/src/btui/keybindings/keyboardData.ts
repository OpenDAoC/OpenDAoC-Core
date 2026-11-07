// DAoC (game1127) keyboard binding data.
//
// The client keeps one binding per action in two int arrays indexed by action
// id (key at 0xf93cb0 + id*8, modifiers at 0xf93f80 + id*8) and saves them to
// user.dat [keyboard] as key%02d / shift%02d. Keys are DirectInput scan codes;
// 100-104 are mouse buttons and 0 or 109 mean "no key". Modifiers are a
// bitmask: 1 Shift, 2 Alt (needs AltModifier=1), 4 Ctrl (needs CtrlModifier=1).
// Action names come from the label switch at 0x52c446, groups and order from
// the /keyboard display table (stock rows plus the bridge's Blackthorn rows).

export const ACTION_COUNT = 90;
export const NO_KEY = 0;
export const MOD_SHIFT = 1;
export const MOD_ALT = 2;
export const MOD_CTRL = 4;

export interface KeyBinding {
  key: number;
  mods: number;
}

export interface KeyboardOptions {
  ctrlModifier: boolean;
  altModifier: boolean;
  forwardBreaksRunlock: boolean;
  modifiersBreakMoveKeys: boolean;
}

export interface KeyboardState {
  bindings: KeyBinding[];
  options: KeyboardOptions;
}

export interface KeyAction {
  id: number;
  name: string;
}

export interface KeyGroup {
  name: string;
  actions: KeyAction[];
}

const ACTION_NAMES: Record<number, string> = {
  0: "Move Forward",
  20: "Move Forward (2nd)",
  1: "Move Backward",
  33: "Move Backward (2nd)",
  2: "Turn Left",
  3: "Turn Right",
  4: "Jump/Up",
  5: "Down",
  6: "Strafe Toggle",
  7: "Walk",
  8: "Strafe Left",
  9: "Strafe Right",
  10: "Help",
  11: "Select/Open",
  12: "Look Up",
  13: "Look Down",
  14: "Camera Reset",
  18: "Mouselook Toggle",
  19: "Toggle Names",
  21: "Get Item",
  22: "Torch",
  23: "Chat",
  24: "Nearest Enemy",
  25: "Nearest Friend",
  26: "Nearest Object",
  27: "Attack Mode",
  28: "Show Spells",
  29: "Sell",
  30: "Show Stats",
  31: "Show Inventory",
  32: "Show Group",
  34: "Use Item",
  35: "Last Attacker",
  36: "Reply",
  37: "Chat Logging",
  38: "Destroy Item",
  39: "Mouse Look",
  40: "Show Skills",
  41: "Show Combat",
  42: "Run Lock",
  43: "Consider",
  44: "Ground Target",
  45: "Target Group #1",
  46: "Target Group #2",
  47: "Target Group #3",
  48: "Target Group #4",
  49: "Target Group #5",
  50: "Target Group #6",
  51: "Target Group #7",
  52: "Target Group #8",
  53: "Chat Page Up",
  54: "Chat Page Down",
  57: "Sit/Stand",
  58: "Perf. Meter",
  59: "Compass",
  60: "Information/Delve",
  61: "Camera Pan",
  62: "Follow",
  63: "Stick",
  64: "Face",
  65: "Craft/Salvage",
  66: "Sprint",
  67: "Command Window",
  68: "Right Hand Weapon",
  69: "Two Handed Weapon",
  70: "Ranged Weapon",
  71: "Use Item 2nd",
  72: "Nearest Loot",
  78: "Mouse Pan",
  79: "Map Window",
  80: "Toggle Interface",
  81: "Realm War Map",
  82: "Quest Journal",
  83: "Run Lock 2",
  85: "Take Screenshot",
  86: "Camera Toggle",
};

const group = (name: string, ids: number[]): KeyGroup => ({
  name,
  actions: ids.map((id) => ({ id, name: ACTION_NAMES[id] ?? `Action ${id}` })),
});

/** Stock DAoC actions, grouped and ordered like the /keyboard window. */
export const GAME_GROUPS: KeyGroup[] = [
  group(
    "Movement",
    [0, 20, 1, 33, 2, 3, 6, 8, 9, 4, 5, 57, 7, 42, 83, 66, 62, 63, 64],
  ),
  group("Combat", [68, 69, 70, 27]),
  group(
    "Targeting",
    [43, 72, 26, 24, 25, 35, 44, 45, 46, 47, 48, 49, 50, 51, 52],
  ),
  group("Interaction", [11, 38, 34, 71, 65, 21, 29]),
  group("Camera", [14, 61, 86, 18, 39, 78, 12, 13]),
  group("Chat", [53, 54, 36, 37]),
  group("Show", [31, 30, 32, 28, 40, 41]),
  group("Misc", [22, 19, 10, 58, 59, 60, 67, 79, 81, 82, 80, 85]),
];

/**
 * Blackthorn actions the game bridge adds to spare binding slots
 * (bridge_win.cpp kBridgeKeyboardActions). The bridge watches these slots and
 * toggles the BTUI window itself.
 */
export const BLACKTHORN_GROUPS: KeyGroup[] = [
  {
    name: "Blackthorn windows",
    actions: [
      { id: 73, name: "Craft" },
      { id: 74, name: "BTMap" },
    ],
  },
  {
    name: "Character",
    actions: [
      { id: 75, name: "Character & Bags" },
      { id: 76, name: "Equipment" },
      { id: 77, name: "Bonuses" },
      { id: 17, name: "Bags" },
      { id: 16, name: "Vault" },
      { id: 15, name: "Skills" },
      { id: 87, name: "Titles" },
    ],
  },
];

export const ALL_ACTIONS: KeyAction[] = [
  ...GAME_GROUPS,
  ...BLACKTHORN_GROUPS,
].flatMap((g) => g.actions);

export const actionName = (id: number): string =>
  ALL_ACTIONS.find((a) => a.id === id)?.name ?? `Action ${id}`;

// keyboard.dat [mmodefault] (usemmo=1), index = action id: [key, mods].
const MMO_DEFAULTS: [number, number][] = [
  [17, 0],
  [31, 0],
  [75, 0],
  [77, 0],
  [57, 0],
  [16, 0],
  [109, 0],
  [37, 1],
  [30, 0],
  [32, 0],
  [59, 2],
  [57, 1],
  [109, 0],
  [109, 0],
  [44, 0],
  [0, 0],
  [0, 0],
  [0, 0],
  [109, 0],
  [49, 2],
  [72, 0],
  [34, 0],
  [21, 1],
  [0, 0],
  [15, 0],
  [15, 4],
  [35, 1],
  [45, 0],
  [31, 4],
  [31, 1],
  [46, 4],
  [48, 0],
  [34, 4],
  [80, 0],
  [22, 0],
  [15, 1],
  [19, 2],
  [38, 4],
  [32, 1],
  [101, 0],
  [32, 4],
  [30, 4],
  [20, 0],
  [109, 0],
  [46, 0],
  [109, 0],
  [109, 0],
  [109, 0],
  [109, 0],
  [109, 0],
  [109, 0],
  [109, 0],
  [109, 0],
  [73, 0],
  [81, 0],
  [73, 1],
  [81, 1],
  [49, 0],
  [25, 2],
  [46, 2],
  [23, 1],
  [109, 0],
  [21, 0],
  [18, 0],
  [19, 0],
  [46, 1],
  [33, 0],
  [37, 2],
  [16, 1],
  [18, 1],
  [19, 1],
  [22, 1],
  [35, 0],
  [0, 0],
  [0, 0],
  [0, 0],
  [0, 0],
  [0, 0],
  [100, 0],
  [50, 0],
  [44, 2],
  [50, 1],
  [36, 0],
  [69, 0],
  [0, 0],
  [74, 0],
  [87, 0],
  [0, 0],
  [0, 0],
  [0, 0],
];

export const defaultBinding = (id: number): KeyBinding => {
  const [key, mods] = MMO_DEFAULTS[id] ?? [0, 0];
  return { key, mods };
};

export const isUnbound = (b: KeyBinding | undefined): boolean =>
  !b || b.key === 0 || b.key === 109;

// DirectInput scan code names (what /keyboard shows, minus locale quirks).
const DIK_NAMES: Record<number, string> = {
  1: "Esc",
  2: "1",
  3: "2",
  4: "3",
  5: "4",
  6: "5",
  7: "6",
  8: "7",
  9: "8",
  10: "9",
  11: "0",
  12: "-",
  13: "=",
  14: "Backspace",
  15: "Tab",
  16: "Q",
  17: "W",
  18: "E",
  19: "R",
  20: "T",
  21: "Y",
  22: "U",
  23: "I",
  24: "O",
  25: "P",
  26: "[",
  27: "]",
  28: "Enter",
  29: "Ctrl",
  30: "A",
  31: "S",
  32: "D",
  33: "F",
  34: "G",
  35: "H",
  36: "J",
  37: "K",
  38: "L",
  39: ";",
  40: "'",
  41: "`",
  42: "Shift",
  43: "\\",
  44: "Z",
  45: "X",
  46: "C",
  47: "V",
  48: "B",
  49: "N",
  50: "M",
  51: ",",
  52: ".",
  53: "/",
  54: "R-Shift",
  55: "Num *",
  56: "Alt",
  57: "Space",
  58: "Caps Lock",
  59: "F1",
  60: "F2",
  61: "F3",
  62: "F4",
  63: "F5",
  64: "F6",
  65: "F7",
  66: "F8",
  67: "F9",
  68: "F10",
  69: "Num Lock",
  70: "Scroll Lock",
  71: "Num 7",
  72: "Num 8",
  73: "Num 9",
  74: "Num -",
  75: "Num 4",
  76: "Num 5",
  77: "Num 6",
  78: "Num +",
  79: "Num 1",
  80: "Num 2",
  81: "Num 3",
  82: "Num 0",
  83: "Num .",
  87: "F11",
  88: "F12",
  100: "Left Mouse",
  101: "Right Mouse",
  102: "Middle Mouse",
  103: "Mouse4",
  104: "Mouse5",
  // Extended keys: the client masks them to 0-255 like DirectInput does.
  156: "Num Enter",
  157: "R-Ctrl",
  181: "Num /",
  183: "PrtScr",
  184: "R-Alt",
  197: "Pause",
  199: "Home",
  200: "Up",
  201: "Page Up",
  203: "Left",
  205: "Right",
  207: "End",
  208: "Down",
  209: "Page Down",
  210: "Insert",
  211: "Delete",
};

// The stock client binds the arrow keys etc. by their numpad scan codes
// (Num 8 = forward in the default layout), so show both names for those.
const NUMPAD_ARROWS: Record<number, string> = {
  71: "Num 7 / Home",
  72: "Num 8 / Up",
  73: "Num 9 / PgUp",
  75: "Num 4 / Left",
  77: "Num 6 / Right",
  79: "Num 1 / End",
  80: "Num 2 / Down",
  81: "Num 3 / PgDn",
  82: "Num 0 / Ins",
  83: "Num . / Del",
};

export const keyName = (key: number): string =>
  NUMPAD_ARROWS[key] ?? DIK_NAMES[key] ?? `Key ${key}`;

export const bindingLabel = (b: KeyBinding | undefined): string => {
  if (!b || isUnbound(b)) return "";
  const parts: string[] = [];
  if (b.mods & MOD_CTRL) parts.push("Ctrl");
  if (b.mods & MOD_ALT) parts.push("Alt");
  if (b.mods & MOD_SHIFT) parts.push("Shift");
  parts.push(keyName(b.key));
  return parts.join(" + ");
};

export const sameBinding = (a: KeyBinding, b: KeyBinding): boolean =>
  !isUnbound(a) && !isUnbound(b) && a.key === b.key && a.mods === b.mods;

// KeyboardEvent.code → DirectInput scan code.
const CODE_TO_DIK: Record<string, number> = {
  Escape: 1,
  Digit1: 2,
  Digit2: 3,
  Digit3: 4,
  Digit4: 5,
  Digit5: 6,
  Digit6: 7,
  Digit7: 8,
  Digit8: 9,
  Digit9: 10,
  Digit0: 11,
  Minus: 12,
  Equal: 13,
  Backspace: 14,
  Tab: 15,
  KeyQ: 16,
  KeyW: 17,
  KeyE: 18,
  KeyR: 19,
  KeyT: 20,
  KeyY: 21,
  KeyU: 22,
  KeyI: 23,
  KeyO: 24,
  KeyP: 25,
  BracketLeft: 26,
  BracketRight: 27,
  Enter: 28,
  ControlLeft: 29,
  KeyA: 30,
  KeyS: 31,
  KeyD: 32,
  KeyF: 33,
  KeyG: 34,
  KeyH: 35,
  KeyJ: 36,
  KeyK: 37,
  KeyL: 38,
  Semicolon: 39,
  Quote: 40,
  Backquote: 41,
  ShiftLeft: 42,
  Backslash: 43,
  KeyZ: 44,
  KeyX: 45,
  KeyC: 46,
  KeyV: 47,
  KeyB: 48,
  KeyN: 49,
  KeyM: 50,
  Comma: 51,
  Period: 52,
  Slash: 53,
  ShiftRight: 54,
  NumpadMultiply: 55,
  AltLeft: 56,
  Space: 57,
  CapsLock: 58,
  F1: 59,
  F2: 60,
  F3: 61,
  F4: 62,
  F5: 63,
  F6: 64,
  F7: 65,
  F8: 66,
  F9: 67,
  F10: 68,
  NumLock: 69,
  ScrollLock: 70,
  Numpad7: 71,
  Numpad8: 72,
  Numpad9: 73,
  NumpadSubtract: 74,
  Numpad4: 75,
  Numpad5: 76,
  Numpad6: 77,
  NumpadAdd: 78,
  Numpad1: 79,
  Numpad2: 80,
  Numpad3: 81,
  Numpad0: 82,
  NumpadDecimal: 83,
  F11: 87,
  F12: 88,
  NumpadEnter: 156,
  ControlRight: 157,
  NumpadDivide: 181,
  PrintScreen: 183,
  AltRight: 184,
  Pause: 197,
  Home: 199,
  ArrowUp: 200,
  PageUp: 201,
  ArrowLeft: 203,
  ArrowRight: 205,
  End: 207,
  ArrowDown: 208,
  PageDown: 209,
  Insert: 210,
  Delete: 211,
};

// The client reads the arrow block through its numpad codes; bind those so
// the arrows work the same way the stock layout's do.
const ARROW_BLOCK_TO_NUMPAD: Record<number, number> = {
  199: 71,
  200: 72,
  201: 73,
  203: 75,
  205: 77,
  207: 79,
  208: 80,
  209: 81,
  210: 82,
  211: 83,
};

const MODIFIER_CODES = new Set([
  "ShiftLeft",
  "ShiftRight",
  "ControlLeft",
  "ControlRight",
  "AltLeft",
  "AltRight",
  "MetaLeft",
  "MetaRight",
]);

export const isModifierCode = (code: string): boolean =>
  MODIFIER_CODES.has(code);

export const scanCodeForEvent = (code: string): number | undefined => {
  const dik = CODE_TO_DIK[code];
  if (dik === undefined) return undefined;
  return ARROW_BLOCK_TO_NUMPAD[dik] ?? dik;
};

/** DOM MouseEvent.button → DAoC mouse key (100 Left ... 104 Mouse5). */
export const mouseKeyForButton = (button: number): number | undefined =>
  ({ 0: 100, 2: 101, 1: 102, 3: 103, 4: 104 })[button];

export const modsFor = (
  e: { shiftKey: boolean; altKey: boolean; ctrlKey: boolean },
  options: KeyboardOptions,
): number =>
  (e.shiftKey ? MOD_SHIFT : 0) |
  (e.altKey && options.altModifier ? MOD_ALT : 0) |
  (e.ctrlKey && options.ctrlModifier ? MOD_CTRL : 0);

/** Other actions already using this exact key + modifiers. */
export const conflictsFor = (
  bindings: KeyBinding[],
  id: number,
  binding: KeyBinding,
): number[] =>
  ALL_ACTIONS.filter(
    (a) =>
      a.id !== id && bindings[a.id] && sameBinding(bindings[a.id], binding),
  ).map((a) => a.id);
