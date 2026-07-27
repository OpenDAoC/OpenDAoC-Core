export const DEFAULT_FLOATING_UI_FONT_SIZE = 24;
export const DEFAULT_FLOATING_UI_CRIT_FONT_SIZE = 32;
export const FLOATING_UI_SETTINGS_STORAGE_KEY = "btuiFloatingUiSettings";
export const FLOATING_UI_ENABLED_STORAGE_KEY = "btuiFloatingUiEnabled";
export const FLOATING_UI_SETTINGS_CHANGED_EVENT =
  "btui-floating-ui-settings-changed";
const MIN_FLOATING_UI_FONT_SIZE = 0;
const MAX_FLOATING_UI_FONT_SIZE = 48;

export const DEFAULT_FLOATING_UI_STAGGER_MS = 350;
export const FLOATING_UI_STAGGER_STORAGE_KEY = "btuiFloatingUiStaggerMs";
export const MIN_FLOATING_UI_STAGGER_MS = 0;
export const MAX_FLOATING_UI_STAGGER_MS = 1000;
const DEFAULT_FONT = "Ysabeau Office";

export const FLOATING_UI_APPEARANCE_KEYS = [
  "damageDone",
  "damageTaken",
  "healingDone",
  "spellResisted",
  "spellImmune",
  "realmPointsGained",
  "questStepProgress",
  "youParried",
  "youBlocked",
  "youEvaded",
  "youMissed",
  "youFumbled",
  "targetParried",
  "targetBlocked",
  "targetEvaded",
  "targetMissed",
  "targetFumbled",
] as const;

export type FloatingUiAppearanceKey =
  (typeof FLOATING_UI_APPEARANCE_KEYS)[number];

export const FLOATING_UI_CRIT_KEYS = [
  "damageDone",
  "damageTaken",
  "healingDone",
] as const;

export type FloatingUiAppearanceSettings = {
  enabled: boolean;
  fontColor: string;
  critColor: string;
  fontSize: number;
  critFontSize: number;
  fontFamily: string;
  direction: "up" | "down";
  bold: boolean;
};

export function supportsFloatingUiCrit(key: FloatingUiAppearanceKey): boolean {
  return (FLOATING_UI_CRIT_KEYS as readonly string[]).includes(key);
}

export function getFloatingUiMessageColor(
  settings: FloatingUiAppearanceSettings,
  key: FloatingUiAppearanceKey,
  crit: boolean,
  fallback: string,
): string {
  if (crit && supportsFloatingUiCrit(key)) {
    return settings.critColor || settings.fontColor || fallback;
  }

  return settings.fontColor || fallback;
}

// Before crit sizes were configurable every crit rendered at the default crit
// size, scaled by how far the type's font size sat from the default font size.
// Event types without their own crit size still follow that curve.
function scaleCritFontSize(fontSize: number): number {
  return clampFloatingUiFontSize(
    Math.round(
      DEFAULT_FLOATING_UI_CRIT_FONT_SIZE *
        (fontSize / DEFAULT_FLOATING_UI_FONT_SIZE),
    ),
  );
}

export function getFloatingUiMessageFontSize(
  settings: FloatingUiAppearanceSettings,
  key: FloatingUiAppearanceKey,
  crit: boolean,
): number {
  if (!crit) {
    return settings.fontSize;
  }

  return supportsFloatingUiCrit(key)
    ? settings.critFontSize
    : scaleCritFontSize(settings.fontSize);
}

export type FloatingUiAppearanceMap = Record<
  FloatingUiAppearanceKey,
  FloatingUiAppearanceSettings
>;

export function getFloatingUiAppearanceKeyForEventType(
  eventType: string,
): FloatingUiAppearanceKey | null {
  switch (eventType) {
    case "DamageDone":
      return "damageDone";
    case "DamageTaken":
      return "damageTaken";
    case "HealingDone":
      return "healingDone";
    case "SpellResisted":
      return "spellResisted";
    case "SpellImmune":
      return "spellImmune";
    case "RealmPointsGained":
      return "realmPointsGained";
    case "QuestStepProgress":
      return "questStepProgress";
    case "YouParried":
      return "youParried";
    case "YouBlocked":
      return "youBlocked";
    case "YouEvaded":
      return "youEvaded";
    case "YouMissed":
      return "youMissed";
    case "YouFumbled":
      return "youFumbled";
    case "Parried":
      return "targetParried";
    case "Blocked":
      return "targetBlocked";
    case "Evaded":
      return "targetEvaded";
    case "Missed":
      return "targetMissed";
    case "Fumbled":
      return "targetFumbled";
    default:
      return null;
  }
}

export function hasEnabledFloatingUiAppearance(
  appearance: FloatingUiAppearanceMap,
): boolean {
  return FLOATING_UI_APPEARANCE_KEYS.some((key) => appearance[key].enabled);
}

export function isFloatingUiEventEnabled(
  appearance: FloatingUiAppearanceMap,
  eventType: string,
): boolean {
  const normalizedEventType = (() => {
    switch (eventType) {
      case "1":
        return "DamageDone";
      case "2":
        return "DamageTaken";
      case "3":
        return "SpellResisted";
      case "18":
        return "SpellImmune";
      case "4":
        return "RealmPointsGained";
      case "6":
        return "HealingDone";
      case "7":
        return "Parried";
      case "8":
        return "Evaded";
      case "9":
        return "QuestStepProgress";
      case "10":
        return "Blocked";
      case "11":
        return "Missed";
      case "12":
        return "Fumbled";
      case "13":
        return "YouParried";
      case "14":
        return "YouEvaded";
      case "15":
        return "YouBlocked";
      case "16":
        return "YouMissed";
      case "17":
        return "YouFumbled";
      default:
        return eventType;
    }
  })();

  const key = getFloatingUiAppearanceKeyForEventType(normalizedEventType);
  return key !== null && appearance[key].enabled;
}

export const DEFAULT_FLOATING_UI_APPEARANCE: FloatingUiAppearanceMap = {
  damageDone: {
    enabled: true,
    fontColor: "#FFA500",
    critColor: "#FFA500",
    fontSize: DEFAULT_FLOATING_UI_FONT_SIZE,
    critFontSize: DEFAULT_FLOATING_UI_CRIT_FONT_SIZE,
    fontFamily: DEFAULT_FONT,
    direction: "up",
    bold: false,
  },
  damageTaken: {
    enabled: true,
    fontColor: "#FF0000",
    critColor: "#FF0000",
    fontSize: DEFAULT_FLOATING_UI_FONT_SIZE,
    critFontSize: DEFAULT_FLOATING_UI_CRIT_FONT_SIZE,
    fontFamily: DEFAULT_FONT,
    direction: "down",
    bold: false,
  },
  healingDone: {
    enabled: true,
    fontColor: "#32CD32",
    critColor: "#32CD32",
    fontSize: DEFAULT_FLOATING_UI_FONT_SIZE,
    critFontSize: DEFAULT_FLOATING_UI_CRIT_FONT_SIZE,
    fontFamily: DEFAULT_FONT,
    direction: "up",
    bold: false,
  },
  spellResisted: {
    enabled: true,
    fontColor: "#800080",
    critColor: "#800080",
    fontSize: DEFAULT_FLOATING_UI_FONT_SIZE,
    critFontSize: DEFAULT_FLOATING_UI_CRIT_FONT_SIZE,
    fontFamily: DEFAULT_FONT,
    direction: "up",
    bold: false,
  },
  spellImmune: {
    enabled: true,
    fontColor: "#800080",
    critColor: "#800080",
    fontSize: DEFAULT_FLOATING_UI_FONT_SIZE,
    critFontSize: DEFAULT_FLOATING_UI_CRIT_FONT_SIZE,
    fontFamily: DEFAULT_FONT,
    direction: "up",
    bold: false,
  },
  realmPointsGained: {
    enabled: true,
    fontColor: "#DAA520",
    critColor: "#DAA520",
    fontSize: DEFAULT_FLOATING_UI_FONT_SIZE,
    critFontSize: DEFAULT_FLOATING_UI_CRIT_FONT_SIZE,
    fontFamily: DEFAULT_FONT,
    direction: "down",
    bold: false,
  },
  questStepProgress: {
    enabled: true,
    fontColor: "#00FFFF",
    critColor: "#00FFFF",
    fontSize: DEFAULT_FLOATING_UI_FONT_SIZE,
    critFontSize: DEFAULT_FLOATING_UI_CRIT_FONT_SIZE,
    fontFamily: DEFAULT_FONT,
    direction: "down",
    bold: false,
  },
  youParried: {
    enabled: true,
    fontColor: "#FF0000",
    critColor: "#FF0000",
    fontSize: DEFAULT_FLOATING_UI_FONT_SIZE,
    critFontSize: DEFAULT_FLOATING_UI_CRIT_FONT_SIZE,
    fontFamily: DEFAULT_FONT,
    direction: "down",
    bold: false,
  },
  youBlocked: {
    enabled: true,
    fontColor: "#FF0000",
    critColor: "#FF0000",
    fontSize: DEFAULT_FLOATING_UI_FONT_SIZE,
    critFontSize: DEFAULT_FLOATING_UI_CRIT_FONT_SIZE,
    fontFamily: DEFAULT_FONT,
    direction: "down",
    bold: false,
  },
  youEvaded: {
    enabled: true,
    fontColor: "#FF0000",
    critColor: "#FF0000",
    fontSize: DEFAULT_FLOATING_UI_FONT_SIZE,
    critFontSize: DEFAULT_FLOATING_UI_CRIT_FONT_SIZE,
    fontFamily: DEFAULT_FONT,
    direction: "down",
    bold: false,
  },
  youMissed: {
    enabled: true,
    fontColor: "#FF0000",
    critColor: "#FF0000",
    fontSize: DEFAULT_FLOATING_UI_FONT_SIZE,
    critFontSize: DEFAULT_FLOATING_UI_CRIT_FONT_SIZE,
    fontFamily: DEFAULT_FONT,
    direction: "up",
    bold: false,
  },
  youFumbled: {
    enabled: true,
    fontColor: "#FF0000",
    critColor: "#FF0000",
    fontSize: DEFAULT_FLOATING_UI_FONT_SIZE,
    critFontSize: DEFAULT_FLOATING_UI_CRIT_FONT_SIZE,
    fontFamily: DEFAULT_FONT,
    direction: "up",
    bold: false,
  },
  targetParried: {
    enabled: true,
    fontColor: "#FF0000",
    critColor: "#FF0000",
    fontSize: DEFAULT_FLOATING_UI_FONT_SIZE,
    critFontSize: DEFAULT_FLOATING_UI_CRIT_FONT_SIZE,
    fontFamily: DEFAULT_FONT,
    direction: "up",
    bold: false,
  },
  targetBlocked: {
    enabled: true,
    fontColor: "#FF0000",
    critColor: "#FF0000",
    fontSize: DEFAULT_FLOATING_UI_FONT_SIZE,
    critFontSize: DEFAULT_FLOATING_UI_CRIT_FONT_SIZE,
    fontFamily: DEFAULT_FONT,
    direction: "up",
    bold: false,
  },
  targetEvaded: {
    enabled: true,
    fontColor: "#FF0000",
    critColor: "#FF0000",
    fontSize: DEFAULT_FLOATING_UI_FONT_SIZE,
    critFontSize: DEFAULT_FLOATING_UI_CRIT_FONT_SIZE,
    fontFamily: DEFAULT_FONT,
    direction: "up",
    bold: false,
  },
  targetMissed: {
    enabled: true,
    fontColor: "#FF0000",
    critColor: "#FF0000",
    fontSize: DEFAULT_FLOATING_UI_FONT_SIZE,
    critFontSize: DEFAULT_FLOATING_UI_CRIT_FONT_SIZE,
    fontFamily: DEFAULT_FONT,
    direction: "down",
    bold: false,
  },
  targetFumbled: {
    enabled: true,
    fontColor: "#FF0000",
    critColor: "#FF0000",
    fontSize: DEFAULT_FLOATING_UI_FONT_SIZE,
    critFontSize: DEFAULT_FLOATING_UI_CRIT_FONT_SIZE,
    fontFamily: DEFAULT_FONT,
    direction: "down",
    bold: false,
  },
};

export const FLOATING_UI_APPEARANCE_OPTIONS: Array<{
  key: FloatingUiAppearanceKey;
  label: string;
}> = [
  { key: "damageDone", label: "Damage Done" },
  { key: "damageTaken", label: "Damage Taken" },
  { key: "healingDone", label: "Healing Done" },
  { key: "spellResisted", label: "Spell Resisted" },
  { key: "spellImmune", label: "Immune" },
  { key: "realmPointsGained", label: "Realm Points" },
  { key: "questStepProgress", label: "Quest Progress" },
  { key: "youParried", label: "You parried" },
  { key: "youBlocked", label: "You blocked" },
  { key: "youEvaded", label: "You evaded" },
  { key: "youMissed", label: "You missed" },
  { key: "youFumbled", label: "You fumbled" },
  { key: "targetParried", label: "Enemy parried" },
  { key: "targetBlocked", label: "Enemy blocked" },
  { key: "targetEvaded", label: "Enemy evaded" },
  { key: "targetMissed", label: "Enemy missed" },
  { key: "targetFumbled", label: "Enemy fumbled" },
];

export const FLOATING_UI_FONT_FAMILIES = [
  { label: "Nunito Sans", value: "Nunito Sans" },
  { label: "Arial", value: "Arial" },
  { label: "Arial Black", value: "Arial Black" },
  { label: "Calibri", value: "Calibri" },
  { label: "Cambria", value: "Cambria" },
  { label: "Consolas", value: "Consolas" },
  { label: "Courier New", value: "Courier New" },
  { label: "Georgia", value: "Georgia" },
  { label: "Impact", value: "Impact" },
  { label: "Lucida Console", value: "Lucida Console" },
  { label: "Palatino Linotype", value: "Palatino Linotype" },
  { label: "Segoe UI", value: "Segoe UI" },
  { label: "Tahoma", value: "Tahoma" },
  { label: "Times New Roman", value: "Times New Roman" },
  { label: "Trebuchet MS", value: "Trebuchet MS" },
  { label: "Verdana", value: "Verdana" },
  { label: "Imperator", value: "Imperator" },
  { label: "Ysabeau Office", value: "Ysabeau Office" },
  { label: "New Rocker", value: "New Rocker" },
  { label: "MedievalSharp", value: "MedievalSharp" },
  { label: "Metal Mania", value: "Metal Mania" },
  { label: "Squealer", value: "Squealer" },
  { label: "comic sans", value: "Comic Sans MS" },
  { label: "monospace", value: "monospace" },
  { label: "Aetherius", value: "Aetherius" },
] as const;

export function getFloatingUiFontFamilyCss(fontFamily: string): string {
  if (fontFamily === "monospace") {
    return "monospace";
  }

  if (fontFamily === "Comic Sans MS") {
    return '"Comic Sans MS", "Comic Sans", sans-serif';
  }

  return `"${fontFamily.replace(/"/g, '\\"')}", sans-serif`;
}

export function clampFloatingUiFontSize(value: number): number {
  if (!Number.isFinite(value)) {
    return DEFAULT_FLOATING_UI_FONT_SIZE;
  }

  return Math.min(
    MAX_FLOATING_UI_FONT_SIZE,
    Math.max(MIN_FLOATING_UI_FONT_SIZE, Math.round(value)),
  );
}

export function normalizeFloatingUiFontColor(value: unknown): string {
  if (typeof value !== "string") {
    return "";
  }

  const trimmed = value.trim();
  return /^#[0-9a-fA-F]{6}$/.test(trimmed) ? trimmed : "";
}

function normalizeAppearanceEntry(
  key: FloatingUiAppearanceKey,
  value: Partial<FloatingUiAppearanceSettings> | null | undefined,
): FloatingUiAppearanceSettings {
  const defaults = DEFAULT_FLOATING_UI_APPEARANCE[key];
  const fontColor =
    typeof value?.fontColor === "string"
      ? normalizeFloatingUiFontColor(value.fontColor) || defaults.fontColor
      : defaults.fontColor;
  const fontSize = clampFloatingUiFontSize(
    typeof value?.fontSize === "number" ? value.fontSize : defaults.fontSize,
  );

  return {
    enabled:
      typeof value?.enabled === "boolean" ? value.enabled : defaults.enabled,
    fontColor,
    // Settings saved before crits were configurable carry neither field, and a
    // crit should keep looking exactly as it did until the user changes it.
    critColor:
      typeof value?.critColor === "string"
        ? normalizeFloatingUiFontColor(value.critColor) || fontColor
        : fontColor,
    fontSize,
    critFontSize:
      typeof value?.critFontSize === "number"
        ? clampFloatingUiFontSize(value.critFontSize)
        : scaleCritFontSize(fontSize),
    fontFamily:
      typeof value?.fontFamily === "string" && value.fontFamily.trim()
        ? value.fontFamily.trim()
        : defaults.fontFamily,
    direction: value?.direction === "down" ? "down" : defaults.direction,
    bold: typeof value?.bold === "boolean" ? value.bold : defaults.bold,
  };
}

export function normalizeFloatingUiAppearanceMap(
  value:
    | Partial<
        Record<FloatingUiAppearanceKey, Partial<FloatingUiAppearanceSettings>>
      >
    | null
    | undefined,
): FloatingUiAppearanceMap {
  const legacyValue = value as
    | Partial<
        Record<
          "playerCombatResult" | "targetCombatResult",
          Partial<FloatingUiAppearanceSettings>
        >
      >
    | null
    | undefined;
  return FLOATING_UI_APPEARANCE_KEYS.reduce<FloatingUiAppearanceMap>(
    (result, key) => {
      const legacyKey = key.startsWith("you")
        ? "playerCombatResult"
        : key.startsWith("target")
          ? "targetCombatResult"
          : null;
      result[key] = normalizeAppearanceEntry(
        key,
        value?.[key] ?? (legacyKey ? legacyValue?.[legacyKey] : undefined),
      );
      return result;
    },
    { ...DEFAULT_FLOATING_UI_APPEARANCE },
  );
}

export function readFloatingUiAppearanceSettings(): FloatingUiAppearanceMap {
  if (
    typeof window === "undefined" ||
    typeof window.localStorage === "undefined"
  ) {
    return normalizeFloatingUiAppearanceMap(undefined);
  }

  try {
    const raw = window.localStorage.getItem(FLOATING_UI_SETTINGS_STORAGE_KEY);
    if (!raw) {
      return normalizeFloatingUiAppearanceMap(undefined);
    }

    return normalizeFloatingUiAppearanceMap(
      JSON.parse(raw) as Partial<
        Record<FloatingUiAppearanceKey, Partial<FloatingUiAppearanceSettings>>
      >,
    );
  } catch {
    return normalizeFloatingUiAppearanceMap(undefined);
  }
}

export function readFloatingUiEnabled(): boolean {
  if (
    typeof window === "undefined" ||
    typeof window.localStorage === "undefined"
  ) {
    return false;
  }
  return (
    window.localStorage.getItem(FLOATING_UI_ENABLED_STORAGE_KEY) === "true"
  );
}

export function writeFloatingUiEnabled(enabled: boolean): boolean {
  if (
    typeof window !== "undefined" &&
    typeof window.localStorage !== "undefined"
  ) {
    window.localStorage.setItem(
      FLOATING_UI_ENABLED_STORAGE_KEY,
      String(enabled),
    );
    window.dispatchEvent(
      new CustomEvent(FLOATING_UI_SETTINGS_CHANGED_EVENT, {
        detail: { enabled },
      }),
    );
  }
  return enabled;
}

export function clampFloatingUiStaggerMs(value: number): number {
  if (!Number.isFinite(value)) {
    return DEFAULT_FLOATING_UI_STAGGER_MS;
  }

  return Math.min(
    MAX_FLOATING_UI_STAGGER_MS,
    Math.max(MIN_FLOATING_UI_STAGGER_MS, Math.round(value)),
  );
}

export function readFloatingUiStaggerMs(): number {
  if (
    typeof window === "undefined" ||
    typeof window.localStorage === "undefined"
  ) {
    return DEFAULT_FLOATING_UI_STAGGER_MS;
  }

  const raw = window.localStorage.getItem(FLOATING_UI_STAGGER_STORAGE_KEY);
  if (raw === null) {
    return DEFAULT_FLOATING_UI_STAGGER_MS;
  }

  return clampFloatingUiStaggerMs(Number(raw));
}

export function writeFloatingUiStaggerMs(value: number): number {
  const clamped = clampFloatingUiStaggerMs(value);

  if (
    typeof window !== "undefined" &&
    typeof window.localStorage !== "undefined"
  ) {
    window.localStorage.setItem(
      FLOATING_UI_STAGGER_STORAGE_KEY,
      String(clamped),
    );
    window.dispatchEvent(
      new CustomEvent(FLOATING_UI_SETTINGS_CHANGED_EVENT, {
        detail: { stagger: clamped },
      }),
    );
  }

  return clamped;
}

export function writeFloatingUiAppearanceSettings(
  value: Partial<
    Record<FloatingUiAppearanceKey, Partial<FloatingUiAppearanceSettings>>
  >,
): FloatingUiAppearanceMap {
  const normalized = normalizeFloatingUiAppearanceMap(value);

  if (
    typeof window !== "undefined" &&
    typeof window.localStorage !== "undefined"
  ) {
    window.localStorage.setItem(
      FLOATING_UI_SETTINGS_STORAGE_KEY,
      JSON.stringify(normalized),
    );
    window.dispatchEvent(
      new CustomEvent(FLOATING_UI_SETTINGS_CHANGED_EVENT, {
        detail: normalized,
      }),
    );
  }

  return normalized;
}
