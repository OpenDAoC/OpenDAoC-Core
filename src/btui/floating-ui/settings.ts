export const DEFAULT_FLOATING_UI_FONT_SIZE = 24;
export const FLOATING_UI_SETTINGS_STORAGE_KEY = "btuiFloatingUiSettings";
export const FLOATING_UI_SETTINGS_CHANGED_EVENT =
  "btui-floating-ui-settings-changed";
const MIN_FLOATING_UI_FONT_SIZE = 0;
const MAX_FLOATING_UI_FONT_SIZE = 48;

export const FLOATING_UI_APPEARANCE_KEYS = [
  "damageDone",
  "damageTaken",
  "healingDone",
  "spellResisted",
  "realmPointsGained",
  "questStepProgress",
  "playerCombatResult",
  "targetCombatResult",
] as const;

export type FloatingUiAppearanceKey =
  (typeof FLOATING_UI_APPEARANCE_KEYS)[number];

export type FloatingUiAppearanceSettings = {
  enabled: boolean;
  fontColor: string;
  fontSize: number;
};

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
    case "RealmPointsGained":
      return "realmPointsGained";
    case "QuestStepProgress":
      return "questStepProgress";
    case "YouParried":
    case "YouBlocked":
    case "YouEvaded":
    case "YouMissed":
    case "YouFumbled":
      return "playerCombatResult";
    case "Blocked":
    case "Parried":
    case "Evaded":
    case "Fumbled":
    case "Missed":
      return "targetCombatResult";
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
    enabled: false,
    fontColor: "#FFA500",
    fontSize: DEFAULT_FLOATING_UI_FONT_SIZE,
  },
  damageTaken: {
    enabled: false,
    fontColor: "#FF0000",
    fontSize: DEFAULT_FLOATING_UI_FONT_SIZE,
  },
  healingDone: {
    enabled: false,
    fontColor: "#32CD32",
    fontSize: DEFAULT_FLOATING_UI_FONT_SIZE,
  },
  spellResisted: {
    enabled: false,
    fontColor: "#800080",
    fontSize: DEFAULT_FLOATING_UI_FONT_SIZE,
  },
  realmPointsGained: {
    enabled: false,
    fontColor: "#DAA520",
    fontSize: DEFAULT_FLOATING_UI_FONT_SIZE,
  },
  questStepProgress: {
    enabled: false,
    fontColor: "#00FFFF",
    fontSize: DEFAULT_FLOATING_UI_FONT_SIZE,
  },
  playerCombatResult: {
    enabled: false,
    fontColor: "#FF0000",
    fontSize: DEFAULT_FLOATING_UI_FONT_SIZE,
  },
  targetCombatResult: {
    enabled: false,
    fontColor: "#FF0000",
    fontSize: DEFAULT_FLOATING_UI_FONT_SIZE,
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
  { key: "realmPointsGained", label: "Realm Points" },
  { key: "questStepProgress", label: "Quest Progress" },
  {
    key: "playerCombatResult",
    label: "You blocked / parried / evaded / missed / fumbled",
  },
  {
    key: "targetCombatResult",
    label: "Enemy blocked / parried / evaded / missed / fumbled",
  },
];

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

  return {
    enabled:
      typeof value?.enabled === "boolean" ? value.enabled : defaults.enabled,
    fontColor:
      typeof value?.fontColor === "string"
        ? normalizeFloatingUiFontColor(value.fontColor) || defaults.fontColor
        : defaults.fontColor,
    fontSize: clampFloatingUiFontSize(
      typeof value?.fontSize === "number" ? value.fontSize : defaults.fontSize,
    ),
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
  return FLOATING_UI_APPEARANCE_KEYS.reduce<FloatingUiAppearanceMap>(
    (result, key) => {
      result[key] = normalizeAppearanceEntry(key, value?.[key]);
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
