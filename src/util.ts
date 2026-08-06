import itemIconLocations from "./data/item_icon_locations.json";
import propertyData from "./data/property_data.json";
import { BaseDirectory, exists, readTextFile } from "./runtime/fs";
import * as fs from "./runtime/fs";
import { isInExecutable, isTauri } from "./http/http";
import { getCurrentWebview } from "./runtime/webview";
import { invoke } from "./runtime";
import { setBrowserBTToken } from "./auth/browserToken";

export async function setAuthToken(token: string) {
  if (isTauri) {
    await invoke("set_token", { val: token });
    setCookie("auth_token", token);
  } else {
    setBrowserBTToken(token, "launcher");
  }
}
/**
 * Sets a value in a cookie with a given key.
 * @param {string} key - The cookie name.
 * @param {string} value - The value to set.
 * @param {number} [days=365] - Optional, number of days until the cookie expires.
 */
export function setCookie(key: string, value: string, days: number = 365) {
  const expires = new Date(Date.now() + days * 864e5).toUTCString();
  document.cookie = `${encodeURIComponent(key)}=${encodeURIComponent(value)}; expires=${expires}; path=/`;
}
/**
 * Gets a value from cookies by key.
 * @param {string} key - The cookie name.
 * @returns {string | undefined} The cookie value, or undefined if not found.
 */
export function getCookie(key: string): string | undefined {
  const match = document.cookie.match(
    new RegExp("(?:^|; )" + encodeURIComponent(key) + "=([^;]*)"),
  );
  return match ? decodeURIComponent(match[1]) : undefined;
}

export interface PropertyOption {
  name: number;
  value: string;
  realm: number;
}

export const getPropertyName = (property: number) => {
  return (
    propertyData.find((a) => property == a.name)?.value ||
    "Nothing for " + property
  );
};

/** A property's realm tag is 0 for every realm, or 1/2/3 for Albion/Midgard/
 *  Hibernia only. A viewer realm of 0 means "unknown", which shows everything. */
export const isPropertyInRealm = (property: PropertyOption, realm: number) =>
  property.realm === 0 || realm === 0 || property.realm === realm;

/** Properties a player of `realm` may pick from. Never use this for id → label
 *  lookups: an item can carry another realm's property and still needs a name. */
export const getPropertiesForRealm = (realm: number): PropertyOption[] =>
  propertyData.filter((property) => isPropertyInRealm(property, realm));
export const getPropertyLineText = (i: number, item: any) => {
  if (
    !item[`bonus${i}Type`] ||
    item[`bonus${i}Type`] === 0 ||
    item[`bonus${i}`] === 0
  ) {
    return null;
  }
  let line = getPropertyName(item[`bonus${i}Type`]);
  line += ": ";
  line += item[`bonus${i}`];

  let property: eProperty = item[`bonus${i}Type`];
  if (property >= eProperty.Resist_First && property <= eProperty.Resist_Last) {
    line += "%";
  } else {
    line += "pts";
  }
  if (property == eProperty.PowerPool) {
    //line += "pts";
  }

  return line;
};
export enum WindowType {
  Craft,
  Journal,
  Delve,
  Map,
  AuctionHouse,
  Enhance,
  Intro,
  Menu,
  RealmHonor,
  Salvage,
  Sequences,
  MiniMenu,
  DelveWindow,
  ItemDatabase,
  Badges,
  TemplateBuilder,
  CharacterCustomiser,
  CharacterPage,
  Inventory,
  GuildFinder,
  Merchant,
  RealmWar,
  Chat,
  QuestLog,
  BTForm,
  Guild,
  GmNpc,
  Loyalty,
  LootRoll,
  Patterns,
  CommandCenter,
  KeyBindings,
  KeepReforge,
  LootChest,
  LFG,
  Group,
  MiniMenuToggle,
  Tips,
  FloatingUi,
  UITest,
  InGameSettings,
  BTMenu,
  PatchNotes,
  PositiveEffects,
  NegativeEffects,
}
export enum AppConfigFlag {
  DebugCraft = "DebugCraft",
}
export const getRealmName = (realm: number) => {
  return ["Unknown", "Albion", "Midgard", "Hibernia"][realm] || "Unknown Realm";
};

/** Coerce a realm coming off the wire (number or name) to 1/2/3, or 0 for
 *  "all realms / unknown". */
export const normalizeRealm = (value: unknown): number => {
  if (typeof value === "number" && Number.isFinite(value)) {
    if (value >= 1 && value <= 3) return value;
    return 0;
  }

  if (typeof value === "string") {
    const v = value.trim().toLowerCase();
    if (!v) return 0;
    if (v === "1" || v === "albion" || v === "alb") return 1;
    if (v === "2" || v === "midgard" || v === "mid") return 2;
    if (v === "3" || v === "hibernia" || v === "hib") return 3;
    const parsed = Number(v);
    if (Number.isFinite(parsed) && parsed >= 1 && parsed <= 3) {
      return parsed;
    }
  }

  return 0;
};
export const readJsonFile = async (file: string) => {
  try {
    const doesExist = await exists(file, { baseDir: BaseDirectory.Resource });
    if (!doesExist) {
      return undefined;
    }
    const text = await readTextFile(file, {
      baseDir: fs.BaseDirectory.Resource,
    });

    const conf = JSON.parse(text);
    return conf;
  } catch (e) {
    return undefined;
  }
};
export const getItemImageUrl = (
  itemModel?: number,
  smaller: boolean = false,
) => {
  let imgUrl = "";
  if (!itemModel) return imgUrl;
  const iconLocation =
    itemIconLocations[itemModel as unknown as keyof typeof itemIconLocations];
  if (iconLocation !== undefined) {
    let page = Math.floor(iconLocation / 100);
    let loc = iconLocation - page * 100;
    let x = (loc % 10) * 32;
    let y = Math.floor(loc / 10) * 32;

    //x *= 1.5;
    //y *= 1.5;
    // console.log("page for " + icon.iconLocation, page);
    if (page !== 0 && page > 51) {
      page *= 100;
    }

    let sheetSize = 320;
    if (smaller) {
      sheetSize = sheetSize / 2;
      x = x / 2;
      y = y / 2;
    }

    return `url(./icons/items/${getItemSpriteSheetFile(page)}) -${x}px -${y}px/${sheetSize}px ${sheetSize}px`;
  }
};
// Per-level con thresholds extracted from game.dll data.
// Index = player level (1–50). Each entry is [grayMax, greenMax, blueMax, yellowMax, orangeMax, redMax].
// mobLevel <= grayMax → gray, <= greenMax → green, <= blueMax → blue,
// <= yellowMax → yellow, <= orangeMax → orange, <= redMax → red, else → purple.
const CON_THRESHOLDS: [number, number, number, number, number, number][] = [
  [0, 0, 0, 0, 0, 0], // 0 (unused)
  [0, 0, 0, 1, 2, 3], // 1
  [0, 0, 1, 2, 3, 4], // 2
  [0, 1, 2, 3, 4, 5], // 3
  [1, 2, 3, 4, 5, 6], // 4
  [2, 3, 4, 5, 6, 7], // 5
  [3, 4, 5, 6, 7, 8], // 6
  [4, 5, 6, 7, 8, 9], // 7
  [5, 6, 7, 8, 9, 10], // 8
  [6, 7, 8, 9, 10, 11], // 9
  [6, 7, 9, 10, 11, 13], // 10
  [6, 7, 9, 11, 13, 15], // 11
  [6, 8, 10, 12, 14, 16], // 12
  [7, 9, 11, 13, 15, 17], // 13
  [8, 10, 12, 14, 16, 18], // 14
  [9, 11, 13, 15, 17, 19], // 15
  [10, 12, 14, 16, 18, 20], // 16
  [11, 13, 15, 17, 19, 21], // 17
  [12, 14, 16, 18, 20, 22], // 18
  [13, 15, 17, 19, 21, 23], // 19
  [13, 15, 18, 20, 22, 25], // 20
  [13, 15, 18, 21, 24, 27], // 21
  [13, 16, 19, 22, 25, 28], // 22
  [14, 17, 20, 23, 26, 29], // 23
  [15, 18, 21, 24, 27, 30], // 24
  [16, 19, 22, 25, 28, 31], // 25
  [17, 20, 23, 26, 29, 32], // 26
  [18, 21, 24, 27, 30, 33], // 27
  [19, 22, 25, 28, 31, 34], // 28
  [20, 23, 26, 29, 32, 35], // 29
  [21, 24, 27, 30, 33, 36], // 30
  [22, 25, 28, 31, 34, 37], // 31
  [23, 26, 29, 32, 35, 38], // 32
  [24, 27, 30, 33, 36, 39], // 33
  [25, 28, 31, 34, 37, 40], // 34
  [25, 28, 31, 35, 39, 42], // 35
  [25, 28, 31, 36, 41, 45], // 36
  [25, 29, 32, 37, 42, 47], // 37
  [25, 29, 33, 38, 43, 48], // 38
  [25, 29, 34, 39, 44, 49], // 39
  [25, 30, 35, 40, 45, 50], // 40
  [26, 31, 36, 41, 46, 51], // 41
  [27, 32, 37, 42, 47, 52], // 42
  [28, 33, 38, 43, 48, 53], // 43
  [29, 34, 39, 44, 49, 54], // 44
  [30, 35, 40, 45, 50, 55], // 45
  [31, 36, 41, 46, 51, 56], // 46
  [32, 37, 42, 47, 52, 57], // 47
  [33, 38, 43, 48, 53, 58], // 48
  [34, 39, 44, 49, 54, 59], // 49
  [35, 40, 45, 50, 55, 60], // 50
];

export const getConLevel = (
  mobLevel: number | undefined,
  playerLevel: number | undefined,
): string => {
  if (!mobLevel || !playerLevel) return "daoc-gray";
  const p = Math.min(Math.max(Math.floor(playerLevel), 1), 50);
  const [grayMax, greenMax, blueMax, yellowMax, orangeMax, redMax] =
    CON_THRESHOLDS[p];
  if (mobLevel <= grayMax) return "daoc-gray";
  if (mobLevel <= greenMax) return "daoc-green";
  if (mobLevel <= blueMax) return "daoc-blue";
  if (mobLevel <= yellowMax) return "daoc-yellow";
  if (mobLevel <= orangeMax) return "daoc-orange";
  if (mobLevel <= redMax) return "daoc-red";
  return "daoc-purple";
};

// ── Canonical icon rendering system ──────────────────────────────────────────
const itemConLevelRaw: number[][] = [
  /* 0 */ [
    0, 0, 0, 1, 1, 2, 2, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3,
    3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3,
    3, 3,
  ],
  /* 1 */ [
    0, 0, 0, 1, 1, 2, 2, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3,
    3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3,
    3, 3,
  ],
  /* 2 */ [
    -1, 0, 0, 0, 1, 1, 2, 2, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3,
    3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3,
    3, 3,
  ],
  /* 3 */ [
    -1, -1, 0, 0, 0, 1, 1, 2, 2, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3,
    3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3,
    3, 3,
  ],
  /* 4 */ [
    -2, -1, -1, 0, 0, 0, 1, 1, 2, 2, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3,
    3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3,
    3, 3, 3,
  ],
  /* 5 */ [
    -3, -2, -1, -1, 0, 0, 0, 1, 1, 2, 2, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3,
    3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3,
    3, 3, 3,
  ],
  /* 6 */ [
    -3, -2, -2, -1, -1, 0, 0, 0, 1, 1, 2, 2, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3,
    3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3,
    3, 3, 3,
  ],
  /* 7 */ [
    -3, -3, -2, -2, -1, -1, 0, 0, 0, 1, 1, 2, 2, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3,
    3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3,
    3, 3, 3, 3,
  ],
  /* 8 */ [
    -3, -3, -3, -2, -2, -1, -1, 0, 0, 0, 1, 1, 2, 2, 3, 3, 3, 3, 3, 3, 3, 3, 3,
    3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3,
    3, 3, 3, 3,
  ],
  /* 9 */ [
    -3, -3, -3, -3, -2, -2, -1, -1, 0, 0, 0, 1, 1, 2, 2, 3, 3, 3, 3, 3, 3, 3, 3,
    3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3,
    3, 3, 3, 3,
  ],
  /* 10 */ [
    -3, -3, -3, -3, -2, -2, -1, -1, -1, 0, 0, 0, 1, 1, 2, 2, 2, 3, 3, 3, 3, 3,
    3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3,
    3, 3, 3, 3, 3,
  ],
  /* 11 */ [
    -3, -3, -3, -3, -2, -2, -1, -1, -1, 0, 0, 0, 0, 1, 1, 1, 2, 2, 2, 3, 3, 3,
    3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3,
    3, 3, 3, 3, 3,
  ],
  /* 12 */ [
    -3, -3, -3, -3, -2, -2, -2, -1, -1, -1, 0, 0, 0, 0, 1, 1, 1, 2, 2, 2, 3, 3,
    3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3,
    3, 3, 3, 3, 3,
  ],
  /* 13 */ [
    -3, -3, -3, -3, -3, -2, -2, -2, -1, -1, -1, 0, 0, 0, 0, 1, 1, 1, 2, 2, 2, 3,
    3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3,
    3, 3, 3, 3, 3,
  ],
  /* 14 */ [
    -3, -3, -3, -3, -3, -3, -2, -2, -2, -1, -1, -1, 0, 0, 0, 0, 1, 1, 1, 2, 2,
    2, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3,
    3, 3, 3, 3, 3, 3,
  ],
  /* 15 */ [
    -3, -3, -3, -3, -3, -3, -3, -2, -2, -2, -1, -1, -1, 0, 0, 0, 0, 1, 1, 1, 2,
    2, 2, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3,
    3, 3, 3, 3, 3, 3,
  ],
  /* 16 */ [
    -3, -3, -3, -3, -3, -3, -3, -3, -2, -2, -2, -1, -1, -1, 0, 0, 0, 0, 1, 1, 1,
    2, 2, 2, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3,
    3, 3, 3, 3, 3, 3,
  ],
  /* 17 */ [
    -3, -3, -3, -3, -3, -3, -3, -3, -3, -2, -2, -2, -1, -1, -1, 0, 0, 0, 0, 1,
    1, 1, 2, 2, 2, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3,
    3, 3, 3, 3, 3, 3, 3,
  ],
  /* 18 */ [
    -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -2, -2, -2, -1, -1, -1, 0, 0, 0, 0,
    1, 1, 1, 2, 2, 2, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3,
    3, 3, 3, 3, 3, 3, 3,
  ],
  /* 19 */ [
    -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -2, -2, -2, -1, -1, -1, 0, 0, 0,
    0, 1, 1, 1, 2, 2, 2, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3,
    3, 3, 3, 3, 3, 3, 3,
  ],
  /* 20 */ [
    -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -2, -2, -2, -1, -1, -1, -1, 0,
    0, 0, 0, 1, 1, 1, 2, 2, 2, 2, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3,
    3, 3, 3, 3, 3, 3, 3, 3,
  ],
  /* 21 */ [
    -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -2, -2, -2, -1, -1, -1, -1, 0,
    0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 2, 2, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3,
    3, 3, 3, 3, 3, 3, 3, 3,
  ],
  /* 22 */ [
    -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -2, -2, -2, -2, -1, -1, -1, -1,
    0, 0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 2, 2, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3,
    3, 3, 3, 3, 3, 3, 3, 3,
  ],
  /* 23 */ [
    -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -2, -2, -2, -2, -1, -1, -1,
    -1, 0, 0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 2, 2, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3,
    3, 3, 3, 3, 3, 3, 3, 3,
  ],
  /* 24 */ [
    -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -2, -2, -2, -2, -1, -1,
    -1, -1, 0, 0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 2, 2, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3,
    3, 3, 3, 3, 3, 3, 3, 3,
  ],
  /* 25 */ [
    -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -2, -2, -2, -2, -1,
    -1, -1, -1, 0, 0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 2, 2, 3, 3, 3, 3, 3, 3, 3, 3,
    3, 3, 3, 3, 3, 3, 3, 3, 3,
  ],
  /* 26 */ [
    -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -2, -2, -2, -2,
    -1, -1, -1, -1, 0, 0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 2, 2, 3, 3, 3, 3, 3, 3, 3,
    3, 3, 3, 3, 3, 3, 3, 3, 3,
  ],
  /* 27 */ [
    -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -2, -2, -2,
    -2, -1, -1, -1, -1, 0, 0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 2, 2, 3, 3, 3, 3, 3, 3,
    3, 3, 3, 3, 3, 3, 3, 3, 3,
  ],
  /* 28 */ [
    -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -2, -2,
    -2, -2, -1, -1, -1, -1, 0, 0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 2, 2, 3, 3, 3, 3,
    3, 3, 3, 3, 3, 3, 3, 3, 3, 3,
  ],
  /* 29 */ [
    -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -2,
    -2, -2, -2, -1, -1, -1, -1, 0, 0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 2, 2, 3, 3, 3,
    3, 3, 3, 3, 3, 3, 3, 3, 3, 3,
  ],
  /* 30 */ [
    -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3,
    -2, -2, -2, -2, -1, -1, -1, -1, 0, 0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 2, 2, 3, 3,
    3, 3, 3, 3, 3, 3, 3, 3, 3, 3,
  ],
  /* 31 */ [
    -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3,
    -3, -2, -2, -2, -2, -1, -1, -1, -1, 0, 0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 2, 2,
    3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3,
  ],
  /* 32 */ [
    -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3,
    -3, -3, -2, -2, -2, -2, -1, -1, -1, -1, 0, 0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 2,
    2, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3,
  ],
  /* 33 */ [
    -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3,
    -3, -3, -3, -2, -2, -2, -2, -1, -1, -1, -1, 0, 0, 0, 0, 0, 1, 1, 1, 1, 2, 2,
    2, 2, 3, 3, 3, 3, 3, 3, 3, 3, 3,
  ],
  /* 34 */ [
    -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3,
    -3, -3, -3, -3, -2, -2, -2, -2, -1, -1, -1, -1, 0, 0, 0, 0, 0, 1, 1, 1, 1,
    2, 2, 2, 2, 3, 3, 3, 3, 3, 3, 3, 3,
  ],
  /* 35 */ [
    -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3,
    -3, -3, -3, -3, -2, -2, -2, -2, -1, -1, -1, -1, 0, 0, 0, 0, 0, 0, 1, 1, 1,
    1, 1, 2, 2, 2, 2, 3, 3, 3, 3, 3, 3,
  ],
  /* 36 */ [
    -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3,
    -3, -3, -3, -3, -2, -2, -2, -2, -1, -1, -1, -1, 0, 0, 0, 0, 0, 0, 0, 1, 1,
    1, 1, 1, 1, 2, 2, 2, 2, 2, 3, 3, 3,
  ],
  /* 37 */ [
    -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3,
    -3, -3, -3, -3, -2, -2, -2, -2, -2, -1, -1, -1, -1, 0, 0, 0, 0, 0, 0, 0, 1,
    1, 1, 1, 1, 1, 2, 2, 2, 2, 2, 2, 3,
  ],
  /* 38 */ [
    -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3,
    -3, -3, -3, -3, -2, -2, -2, -2, -2, -1, -1, -1, -1, -1, 0, 0, 0, 0, 0, 0, 0,
    1, 1, 1, 1, 1, 1, 2, 2, 2, 2, 2, 2,
  ],
  /* 39 */ [
    -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3,
    -3, -3, -3, -3, -2, -2, -2, -2, -2, -1, -1, -1, -1, -1, -1, 0, 0, 0, 0, 0,
    0, 0, 1, 1, 1, 1, 1, 1, 2, 2, 2, 2, 2,
  ],
  /* 40 */ [
    -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3,
    -3, -3, -3, -3, -2, -2, -2, -2, -2, -2, -1, -1, -1, -1, -1, -1, 0, 0, 0, 0,
    0, 0, 0, 1, 1, 1, 1, 1, 1, 2, 2, 2, 2,
  ],
  /* 41 */ [
    -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3,
    -3, -3, -3, -3, -3, -2, -2, -2, -2, -2, -2, -1, -1, -1, -1, -1, -1, 0, 0, 0,
    0, 0, 0, 0, 1, 1, 1, 1, 1, 1, 2, 2, 2,
  ],
  /* 42 */ [
    -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3,
    -3, -3, -3, -3, -3, -3, -2, -2, -2, -2, -2, -2, -1, -1, -1, -1, -1, -1, 0,
    0, 0, 0, 0, 0, 0, 1, 1, 1, 1, 1, 1, 2, 2,
  ],
  /* 43 */ [
    -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3,
    -3, -3, -3, -3, -3, -3, -3, -2, -2, -2, -2, -2, -2, -1, -1, -1, -1, -1, -1,
    0, 0, 0, 0, 0, 0, 0, 1, 1, 1, 1, 1, 1, 2,
  ],
  /* 44 */ [
    -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3,
    -3, -3, -3, -3, -3, -3, -3, -3, -2, -2, -2, -2, -2, -2, -1, -1, -1, -1, -1,
    -1, 0, 0, 0, 0, 0, 0, 0, 1, 1, 1, 1, 1, 1,
  ],
  /* 45 */ [
    -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3,
    -3, -3, -3, -3, -3, -3, -3, -3, -3, -2, -2, -2, -2, -2, -2, -1, -1, -1, -1,
    -1, -1, 0, 0, 0, 0, 0, 0, 0, 1, 1, 1, 1, 1,
  ],
  /* 46 */ [
    -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3,
    -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -2, -2, -2, -2, -2, -2, -1, -1, -1,
    -1, -1, -1, 0, 0, 0, 0, 0, 0, 0, 1, 1, 1, 1,
  ],
  /* 47 */ [
    -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3,
    -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -2, -2, -2, -2, -2, -2, -1, -1,
    -1, -1, -1, -1, 0, 0, 0, 0, 0, 0, 0, 1, 1, 1,
  ],
  /* 48 */ [
    -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3,
    -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -2, -2, -2, -2, -2, -2, -1,
    -1, -1, -1, -1, -1, 0, 0, 0, 0, 0, 0, 0, 1, 1,
  ],
  /* 49 */ [
    -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3,
    -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -2, -2, -2, -2, -2, -2,
    -1, -1, -1, -1, -1, -1, 0, 0, 0, 0, 0, 0, 0, 0,
  ],
  /* 50 */ [
    -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3,
    -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -3, -2, -2, -2, -2, -2,
    -2, -1, -1, -1, -1, -1, -1, 0, 0, 0, 0, 0, 0, 0,
  ],
];

const getItemConColorClass = (conLevel: number) => {
  switch (conLevel) {
    case -3:
      return "daoc-gray";
    case -2:
      return "daoc-green";
    case -1:
      return "daoc-blue";
    case 0:
      return "daoc-yellow";
    case 1:
      return "daoc-orange";
    case 2:
      return "daoc-red";
    case 3:
      return "daoc-purple";
    default:
      return "daoc-gray";
  }
};

export const getItemConLevel = (itemLevel: number, playerLevel: number) => {
  const clampedItemLevel = Math.max(0, Math.min(51, itemLevel));
  const clampedPlayerLevel = Math.max(0, Math.min(50, playerLevel));

  return getItemConColorClass(
    itemConLevelRaw[clampedPlayerLevel][clampedItemLevel],
  );
};
export type IconVersion = "old" | "new";

export const getItemSpriteSheetFile = (page: number) => {
  if (page === 2) return `WPN_${700 + page * 100}.webp`;
  if (page === 9) return "WPN_900.webp";
  // The two pages above it follow the same naming; without these they resolve
  // to itm10_b/itm11_b, which have never existed on disk.
  if (page === 10) return "WPN_1000.webp";
  if (page === 11) return "WPN_1100.webp";
  if (page === 25) return "WPN_1100.webp";
  if (page === 5 || page === 13) return "itm1300.webp";
  if (page === 15) return "itm1500.webp";
  if (page === 1 || page === 12) return "itm1_b.webp";
  if (page === 3) return "itm3_b.webp";
  // Pages 3 and 14 are byte-identical in both icon sets.
  if (page === 14) return "itm3_b.webp";
  return `itm${page}_b.webp`;
};

/** Maps borderId (from icon_data.json) to an inset box-shadow color. */
export const BORDER_COLOR: Record<number, string> = {
  [-1]: "rgba(255,255,255,0.25)",
  0: "#00ff00",
  1: "#00ffff",
  2: "#ffff00",
  3: "#ff00ff",
};

/**
 * Resolves the sprite-sheet BMP path for a given iconLocation.
 * Pages 0–400   → /icons/spells/spl_*.bmp   (old) | /icons/spells/new/  (new)
 * Pages 500–800 → /icons/styles/cbt_*.bmp   (old) | /icons/styles/new/  (new)
 * Page 1800     → spl_1800.bmp
 * Page 1600     → skl_1600.bmp (new only)
 */
export const resolveSheet = (
  baseIconId: number,
  version: IconVersion = "old",
): string | null => {
  const page = Math.floor(baseIconId / 100) * 100;
  const prefix = version === "new" ? "/icons/spells/new" : "/icons/spells";
  const cbtPrefix = version === "new" ? "/icons/styles/new" : "/icons/styles";

  // These new/old sheets are byte-identical; keep one packaged copy.
  if (version === "new" && (page === 400 || page === 1800)) {
    return `/icons/spells/spl_${page}.webp`;
  }
  if (page >= 0 && page <= 400) return `${prefix}/spl_${page}.webp`;
  if (page >= 500 && page <= 800) return `${cbtPrefix}/cbt_${page}.webp`;
  if (page === 1800) return `${prefix}/spl_1800.webp`;
  if (page === 1600) return `${prefix}/skl_1600.webp`;
  return null;
};

/**
 * Returns a CSS `background` shorthand string that slices one icon cell out of
 * the given sheet. Every sheet is a 10×10 grid addressed row-major by the last
 * two digits of the iconLocation; `size` is the cell edge in pixels.
 */
export const spriteCellCss = (
  sheet: string,
  baseIconId: number,
  size: number,
): string => {
  const loc = baseIconId % 100;
  const col = loc % 10;
  const row = Math.floor(loc / 10);
  return `url(${sheet}) -${col * size}px -${row * size}px/${size * 10}px ${size * 10}px border-box`;
};

/**
 * The same, for an iconLocation on one of the spell, style or skill sheets.
 * Returns null when the iconLocation maps to no known sheet.
 */
export const iconBgCss = (
  baseIconId: number,
  size: number = 64,
  version: IconVersion = "old",
): string | null => {
  const sheet = resolveSheet(baseIconId, version);
  if (!sheet) return null;
  return spriteCellCss(sheet, baseIconId, size);
};

export const renderItemIcon = (iconLocation: number, sizeInPx: number = 32) => {
  const scale = sizeInPx / 32;
  let page = Math.floor(iconLocation / 100);
  const loc = iconLocation - page * 100;
  const x = loc * (32 * scale);
  const y = Math.floor(loc / 10) * (32 * scale);
  const sheetSize = 320 * scale;

  if (page !== 0 && page > 51) page *= 100;

  return `url(/icons/items/${getItemSpriteSheetFile(page)}) -${x}px -${y}px/${sheetSize}px ${sheetSize}px`;
};

// Style icons: iconLocation from icon_data.json is already in 500–899 range → cbt_*.bmp.
// renderStyleIcon is kept for any call sites that pass the raw server icon index (0–399);
// add 500 to land in the correct cbt page range.
export const renderStyleIcon = (
  iconLocation: number,
  sizeInPx: number = 32,
): string => {
  return iconBgCss(iconLocation + 500, sizeInPx) ?? "";
};

// Spell icons: iconLocation from icon_data.json is in 0–1800 range → spl_*.bmp.
export const renderSpellIcon = (
  iconLocation: number,
  sizeInPx: number = 32,
  version: IconVersion = "old",
): string => {
  return iconBgCss(iconLocation, sizeInPx, version) ?? "";
};
export const getItemImageUrl2 = (
  itemModel: number,
  scale: number,
  version: "old" | "new" = "old",
) => {
  const dir = version === "new" ? "/icons/items/new" : "/icons/items";
  const iconLocation =
    itemIconLocations[itemModel as unknown as keyof typeof itemIconLocations];
  if (iconLocation !== undefined) {
    let page = Math.floor(iconLocation / 100);
    let loc = iconLocation - page * 100;
    let x = (loc % 10) * (32 * scale);
    let y = Math.floor(loc / 10) * (32 * scale);

    //x *= 1.5;
    //y *= 1.5;
    // console.log("page for " + icon.iconLocation, page);
    if (page !== 0 && page > 51) {
      page *= 100;
    }

    let sheetSize = 320 * scale;

    return `url(${dir}/${getItemSpriteSheetFile(page)}) -${x}px -${y}px/${sheetSize}px ${sheetSize}px border-box`;
  }
  return "";
};
export function GetShortString(money: number): string {
  if (money === 0) {
    return "Free";
  }

  function GetCopper(money: number) {
    return Math.floor(money % 100);
  }

  function GetSilver(money: number) {
    return Math.floor((money / 100) % 100);
  }

  function GetGold(money: number) {
    return Math.floor((money / 100 / 100) % 1000);
  }

  function GetPlatinum(money: number) {
    return Math.floor((money / 100 / 100 / 1000) % 1000);
  }

  function GetMithril(money: number) {
    return Math.floor((money / 100 / 100 / 1000 / 1000) % 1000);
  }

  const copper: number = GetCopper(money);
  const silver: number = GetSilver(money);
  const gold: number = GetGold(money);
  const platin: number = GetPlatinum(money);
  const mithril: number = GetMithril(money);

  const res: string[] = [];

  if (mithril !== 0) {
    res.push(`${mithril}m`);
  }
  if (platin !== 0) {
    res.push(`${platin}p`);
  }
  if (gold !== 0) {
    res.push(`${gold}g`);
  }
  if (silver !== 0) {
    res.push(`${silver}s`);
  }
  if (copper !== 0) {
    res.push(`${copper}c`);
  }

  // Join elements with ', ' and remove last comma
  const result: string = res.join(" ").replace(/,([^,]*)$/, "$1");

  return result;
}

export enum eDamageType {
  _FirstResist = 0,
  Natural = 0,
  Crush = 1,
  Slash = 2,
  Thrust = 3,

  Body = 10,
  Cold = 11,
  Energy = 12,
  Heat = 13,
  Matter = 14,
  Spirit = 15,
  _LastResist = 15,
  /// <summary>
  /// Damage is from a GM via a command
  /// </summary>
  GM = 254,
  /// <summary>
  /// Player is taking falling damage
  /// </summary>
  Falling = 255,
}

export enum eObjectType {
  GenericItem = 0,
  GenericWeapon = 1,
  // Albion weapons
  CrushingWeapon = 2,
  SlashingWeapon = 3,
  ThrustWeapon = 4,
  Bow = 5,
  TwoHandedWeapon = 6,
  PolearmWeapon = 7,
  Staff = 8,
  Longbow = 9,
  Crossbow = 10,
  Flexible = 24,
  // Midgard weapons
  Sword = 11,
  Hammer = 12,
  Axe = 13,
  Spear = 14,
  CompositeBow = 15,
  Thrown = 16,
  LeftAxe = 17,
  HandToHand = 25,
  // Hibernia weapons
  RecurvedBow = 18,
  Blades = 19,
  Blunt = 20,
  Piercing = 21,
  LargeWeapons = 22,
  CelticSpear = 23,
  Scythe = 26,
  // Mauler weapons
  FistWraps = 27,
  MaulerStaff = 28,

  // Armor

  GenericArmor = 31,
  Cloth = 32,
  Leather = 33,
  Studded = 34,
  Chain = 35,
  Plate = 36,
  Reinforced = 37,
  Scale = 38,

  // Misc
  Magical = 41,
  Shield = 42,
  Arrow = 43,
  Bolt = 44,
  Instrument = 45,
  Poison = 46,
  AlchemyTincture = 47,
  SpellcraftGem = 48,
  // housing
  GardenObject = 49,
  HouseWallObject = 50,
  HouseFloorObject = 51,
  HouseCarpetFirst = 52,
  HouseNPC = 53,
  HouseVault = 54,
  HouseInteriorObject = 55,
  HouseTentColor = 56,
  HouseExteriorBanner = 57,
  HouseExteriorShield = 58,
  HouseRoofMaterial = 59,
  HouseWallMaterial = 60,
  HouseDoorMaterial = 61,
  HousePorchMaterial = 62,
  HouseWoodMaterial = 63,
  HouseShutterMaterial = 64,
  HouseInteriorBanner = 66,
  HouseInteriorShield = 67,
  HouseBindstone = 68,
  HouseCarpetSecond = 69,
  HouseCarpetThird = 70,
  HouseCarpetFourth = 71,
  // siege weapons
  SiegeBalista = 80,
  SiegeCatapult = 81,
  SiegeCauldron = 82,
  SiegeRam = 83,
  SiegeTrebuchet = 84,
}
export enum eProperty {
  Undefined = 0,
  Stat_First = 1,
  Strength = 1,
  Dexterity = 2,
  Constitution = 3,
  Quickness = 4,
  Intelligence = 5,
  Piety = 6,
  Empathy = 7,
  Charisma = 8,
  Stat_Last = 8,

  MaxMana = 9,
  MaxHealth = 10,

  // resists
  Resist_First = 11,
  Resist_Body = 11,
  Resist_Cold = 12,
  Resist_Crush = 13,
  Resist_Energy = 14,
  Resist_Heat = 15,
  Resist_Matter = 16,
  Resist_Slash = 17,
  Resist_Spirit = 18,
  Resist_Thrust = 19,
  Resist_Last = 19,

  // skills
  Skill_First = 20,
  Skill_Two_Handed = 20,
  Skill_Body = 21,
  Skill_Chants = 22,
  Skill_Critical_Strike = 23,
  Skill_Cross_Bows = 24,
  Skill_Crushing = 25,
  Skill_Death_Servant = 26,
  Skill_DeathSight = 27,
  Skill_Dual_Wield = 28,
  Skill_Earth = 29,
  Skill_Enhancement = 30,
  Skill_Envenom = 31,
  Skill_Fire = 32,
  Skill_Flexible_Weapon = 33,
  Skill_Cold = 34,
  Skill_Instruments = 35,
  Skill_Long_bows = 36,
  Skill_Matter = 37,
  Skill_Mind = 38,
  Skill_Pain_working = 39,
  Skill_Parry = 40,
  Skill_Polearms = 41,
  Skill_Rejuvenation = 42,
  Skill_Shields = 43,
  Skill_Slashing = 44,
  Skill_Smiting = 45,
  Skill_SoulRending = 46,
  Skill_Spirit = 47,
  Skill_Staff = 48,
  Skill_Stealth = 49,
  Skill_Thrusting = 50,
  Skill_Wind = 51,
  Skill_Sword = 52,
  Skill_Hammer = 53,
  Skill_Axe = 54,
  Skill_Left_Axe = 55,
  Skill_Spear = 56,
  Skill_Mending = 57,
  Skill_Augmentation = 58,
  //Skill_Cave_Magic = 59,
  Skill_Darkness = 60,
  Skill_Suppression = 61,
  Skill_Runecarving = 62,
  Skill_Stormcalling = 63,
  Skill_BeastCraft = 64,
  Skill_Light = 65,
  Skill_Void = 66,
  Skill_Mana = 67,
  Skill_Composite = 68,
  Skill_Battlesongs = 69,
  Skill_Enchantments = 70,
  // 71 Available for a Skill
  Skill_Blades = 72,
  Skill_Blunt = 73,
  Skill_Piercing = 74,
  Skill_Large_Weapon = 75,
  Skill_Mentalism = 76,
  Skill_Regrowth = 77,
  Skill_Nurture = 78,
  Skill_Nature = 79,
  Skill_Music = 80,
  Skill_Celtic_Dual = 81,
  Skill_Celtic_Spear = 82,
  Skill_RecurvedBow = 83,
  Skill_Valor = 84,
  Skill_Subterranean = 85,
  Skill_BoneArmy = 86,
  Skill_Verdant = 87,
  Skill_Creeping = 88,
  Skill_Arboreal = 89,
  Skill_Scythe = 90,
  Skill_Thrown_Weapons = 91,
  Skill_HandToHand = 92,
  Skill_ShortBow = 93,
  Skill_Pacification = 94,
  Skill_Savagery = 95,
  Skill_Nightshade = 96,
  Skill_Pathfinding = 97,
  Skill_Summoning = 98,
  Skill_Dementia = 99,
  Skill_ShadowMastery = 100,
  Skill_VampiiricEmbrace = 101,
  Skill_EtherealShriek = 102,
  Skill_PhantasmalWail = 103,
  Skill_SpectralForce = 104,
  Skill_OdinsWill = 105,
  Skill_Cursing = 106,
  Skill_Hexing = 107,
  Skill_Witchcraft = 108,
  Skill_MaulerStaff = 109,
  Skill_FistWraps = 110,
  Skill_Power_Strikes = 111,
  Skill_Magnetism = 112,
  Skill_Aura_Manipulation = 113,
  Skill_SpectralGuard = 114,
  Skill_Archery = 115,
  Skill_Last = 115,

  // 116 - 119 Available

  CriticalDotHitChance = 119,

  Focus_Darkness = 120,
  Focus_Suppression = 121,
  Focus_Runecarving = 122,
  Focus_Spirit = 123,
  Focus_Fire = 124,
  Focus_Air = 125,
  Focus_Cold = 126,
  Focus_Earth = 127,
  Focus_Light = 128,
  Focus_Body = 129,
  Focus_Matter = 130,
  // 131 Available
  Focus_Mind = 132,
  Focus_Void = 133,
  Focus_Mana = 134,
  Focus_Enchantments = 135,
  Focus_Mentalism = 136,
  Focus_Summoning = 137,
  Focus_BoneArmy = 138,
  Focus_PainWorking = 139,
  Focus_DeathSight = 140,
  Focus_DeathServant = 141,
  Focus_Verdant = 142,
  Focus_CreepingPath = 143,
  Focus_Arboreal = 144,
  MaxSpeed = 145,
  ResIllnessReduction = 146,
  MaxConcentration = 147,
  ArmorFactor = 148,
  ArmorAbsorption = 149,
  HealthRegenerationRate = 150,
  PowerRegenerationRate = 151,
  EnduranceRegenerationRate = 152,
  SpellRange = 153,
  ArcheryRange = 154,
  MeleeSpeed = 155,
  Acuity = 156,
  Focus_EtherealShriek = 157,
  Focus_PhantasmalWail = 158,
  Focus_SpectralForce = 159,
  Focus_Cursing = 160,
  Focus_Hexing = 161,
  Focus_Witchcraft = 162,
  AllMagicSkills = 163,
  AllMeleeWeaponSkills = 164,
  AllFocusLevels = 165,
  LivingEffectiveLevel = 166,
  AllDualWieldingSkills = 167,
  AllArcherySkills = 168,
  EvadeChance = 169,
  BlockChance = 170,
  ParryChance = 171,
  FatigueConsumption = 172,
  MeleeDamage = 173,
  RangedDamage = 174,
  FumbleChance = 175,
  MesmerizeDurationReduction = 176,
  StunDurationReduction = 177,
  SpeedDecreaseDurationReduction = 178,
  BladeturnReinforcement = 179,
  DefensiveBonus = 180,
  SpellFumbleChance = 181,
  NegativeReduction = 182,
  PieceAblative = 183,
  ReactionaryStyleDamage = 184,
  SpellPowerCost = 185,
  StyleCostReduction = 186,
  ToHitBonus = 187,

  //TOA
  ToABonus_First = 188,
  ArcherySpeed = 188,
  ArrowRecovery = 189,
  BuffEffectiveness = 190,
  CastingSpeed = 191,
  OffhandDamageAndChance = 192,
  DebuffEffectivness = 193,
  Fatigue = 194,
  HealingEffectiveness = 195,
  PowerPool = 196,
  ResistPierce = 197,
  SpellDamage = 198,
  SpellDuration = 199,
  StyleDamage = 200,
  ToABonus_Last = 200,
  //Caps bonuses
  StatCapBonus_First = 201,
  StrCapBonus = 201,
  DexCapBonus = 202,
  ConCapBonus = 203,
  QuiCapBonus = 204,
  IntCapBonus = 205,
  PieCapBonus = 206,
  EmpCapBonus = 207,
  ChaCapBonus = 208,
  AcuCapBonus = 209,
  MaxHealthCapBonus = 210,
  PowerPoolCapBonus = 211,
  StatCapBonus_Last = 211,
  WeaponSkill = 212,
  AllSkills = 213,
  CriticalMeleeHitChance = 214,
  CriticalArcheryHitChance = 215,
  CriticalSpellHitChance = 216,
  WaterSpeed = 217,
  SpellLevel = 218,
  MissHit = 219,
  KeepDamage = 220,

  //Resist cap increases
  ResCapBonus_First = 221,
  BodyResCapBonus = 221,
  ColdResCapBonus = 222,
  CrushResCapBonus = 223,
  EnergyResCapBonus = 224,
  HeatResCapBonus = 225,
  MatterResCapBonus = 226,
  SlashResCapBonus = 227,
  SpiritResCapBonus = 228,
  ThrustResCapBonus = 229,
  ResCapBonus_Last = 229,
  DPS = 230,
  MagicAbsorption = 231,
  CriticalHealHitChance = 232,

  MythicalSafeFall = 233,
  MythicalDiscumbering = 234,
  MythicalCoin = 235,
  // 236 - 246 used for Mythical Stat Cap
  MythicalStatCapBonus_First = 236,
  MythicalStrCapBonus = 236,
  MythicalDexCapBonus = 237,
  MythicalConCapBonus = 238,
  MythicalQuiCapBonus = 239,
  MythicalIntCapBonus = 240,
  MythicalPieCapBonus = 241,
  MythicalEmpCapBonus = 242,
  MythicalChaCapBonus = 243,
  MythicalAcuCapBonus = 244,
  MythicalStatCapBonus_Last = 244,

  OffhandDamage = 245,
  OffhandChance = 246,
  BountyPoints = 247,
  XpPoints = 248,
  Resist_Natural = 249,
  ExtraHP = 250,
  Conversion = 251,
  StyleAbsorb = 252,
  RealmPoints = 253,
  ArcaneSyphon = 254,
  LivingEffectiveness = 255,
  MaxProperty = 255,
}

export class BasicItem {
  Slot!: number;
  Name!: string;
  Model!: number;
  ObjectType!: number;
  ItemType!: number;
  SPD_ABS!: number;
  DPS_AF!: number;
  Bonuses!: any;
  BonusTypes!: any;
}
export enum eInventorySlot {
  LastEmptyBagHorse = -8,
  FirstEmptyBagHorse = -7,
  LastEmptyQuiver = -6,
  FirstEmptyQuiver = -5,
  LastEmptyVault = -4,
  FirstEmptyVault = -3,
  LastEmptyBackpack = -2,
  FirstEmptyBackpack = -1,
  Invalid = 0,
  Ground = 1,
  Min_Inv = 7,
  HorseArmor = 7,
  HorseBarding = 8,
  Horse = 9,
  MinEquipable = 10,
  RightHandWeapon = 10,
  LeftHandWeapon = 11,
  TwoHandWeapon = 12,
  DistanceWeapon = 13,
  FirstQuiver = 14,
  SecondQuiver = 15,
  ThirdQuiver = 16,
  FourthQuiver = 17,
  HeadArmor = 21,
  HandsArmor = 22,
  FeetArmor = 23,
  Jewellery = 24,
  TorsoArmor = 25,
  Cloak = 26,
  LegsArmor = 27,
  ArmsArmor = 28,
  Neck = 29,
  Waist = 32,
  LeftBracer = 33,
  RightBracer = 34,
  LeftRing = 35,
  RightRing = 36,
  Mythical = 37,
  MaxEquipable = 37,
  FirstBackpack = 40,
  LastBackpack = 79,
  FirstBagHorse = 80,
  LastBagHorse = 95,
  LeftFrontSaddleBag = 96,
  RightFrontSaddleBag = 97,
  LeftRearSaddleBag = 98,
  RightRearSaddleBag = 99,
  PlayerPaperDoll = 100,
  Mithril = 101,
  Platinum = 102,
  Gold = 103,
  Silver = 104,
  Copper = 105,
  FirstVault = 110,
  LastVault = 149,
  HousingInventory_First = 150,
  HousingInventory_Last = 249,
  HouseVault_First = 1000,
  HouseVault_Last = 1399,
  Consignment_First = 1500,
  Consignment_Last = 1599,
  MarketExplorerFirst = 1000,
  Mithril178 = 500,
  Platinum178 = 501,
  Gold178 = 502,
  Silver178 = 503,
  Copper178 = 504,
  NewPlayerPaperDoll = 600,
  Max_Inv = 249,
}

// The weapon set a player has drawn. Standard covers both hands (weapon plus
// shield / off-hand); the other two are their single slot.
export enum eActiveWeaponSlot {
  Standard = 0,
  TwoHanded = 1,
  Distance = 2,
}

export function getItemHandLabel(hand?: number | null) {
  switch (hand) {
    case 1:
      return "Two-handed";
    case 2:
      return "Useable in Left Hand";
    default:
      return "Main Hand";
  }
}

export function canUseItemInLeftHand(hand?: number | null) {
  return hand === 2;
}

export function isTwoHandedItem(hand?: number | null) {
  return hand === 1;
}

export enum eCraftingSkill {
  NoCrafting = 0,
  WeaponCrafting = 1,
  ArmorCrafting = 2,
  SiegeCrafting = 3,
  Alchemy = 4,
  MetalWorking = 6,
  LeatherCrafting = 7,
  ClothWorking = 8,
  GemCutting = 9,
  HerbalCrafting = 10,
  Tailoring = 11,
  Fletching = 12,
  SpellCrafting = 13,
  WoodWorking = 14,
  BasicCrafting = 15,
  _Last = 15,
}
export const groupByKey = (list: any[], key: string) =>
  list.reduce(
    (hash: any, obj: any) => ({
      ...hash,
      [obj[key]]: (hash[obj[key]] || []).concat(obj),
    }),
    {},
  );

export function getCraftSkillName(skill: eCraftingSkill) {
  const existing = craftSkills.find((a) => a.value === skill);
  if (existing) {
    return existing.name;
  }
  return "Not Found";
}
export class CraftSkill {
  name!: string;
  value!: eCraftingSkill;
}
export const craftSkills: CraftSkill[] = [
  {
    name: "Alchemy",
    value: eCraftingSkill.Alchemy,
  },
  {
    name: "Armorcrafting",
    value: eCraftingSkill.ArmorCrafting,
  },
  {
    name: "Weaponcrafting",
    value: eCraftingSkill.WeaponCrafting,
  },
  {
    name: "Spellcrafting",
    value: eCraftingSkill.SpellCrafting,
  },
  {
    name: "Tailoring",
    value: eCraftingSkill.Tailoring,
  },
  {
    name: "Metalworking",
    value: eCraftingSkill.MetalWorking,
  },
  {
    name: "Leathercrafting",
    value: eCraftingSkill.LeatherCrafting,
  },
  {
    name: "Clothworking",
    value: eCraftingSkill.ClothWorking,
  },
  {
    name: "Woodworking",
    value: eCraftingSkill.WoodWorking,
  },
  {
    name: "Fletching",
    value: eCraftingSkill.Fletching,
  },
];

export const setWindowHasFocus = async (hasFocus: boolean) => {
  if (isInExecutable()) {
    //await invoke("set_btwindow_has_focus", { val: hasFocus });
    const view = getCurrentWebview();
    if (hasFocus) {
      view.setFocus();
    }
  }
};

craftSkills.sort((a, b) => {
  return a.name.localeCompare(b.name);
});

export function getDevMode() {
  const last_username = localStorage.getItem("last_username") || "";
  return last_username.includes("_dev");
}

export function sum(numbers: number[]): number {
  return numbers.reduce((total, current) => total + current, 0);
}
