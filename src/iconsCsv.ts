import iconsCsv from "./data/icons.csv?raw";
import {
  getItemSpriteSheetFile,
  iconBgCss,
  spriteCellCss,
  type IconVersion,
} from "./util";

/**
 * The client's own icon table, parsed once when the module is first loaded.
 *
 * An icon id the server sends is a row id in here, not a sprite index: Stealth
 * arrives as 403, whose row gives `baseIconId` 1601, which is cell 1 of the
 * 1600 sheet. Everything past that is the ordinary sheet arithmetic — page from
 * the hundreds, row and column from the last two digits.
 */
export interface IconRow {
  name: string;
  baseIconId: number;
  borderId: number;
}

// Most rows are left unnamed, and the placeholders stand in for a name rather
// than being one, so they are no use as a key.
const PLACEHOLDER_NAMES = new Set(["", "iconname", "blank"]);
const nameKey = (name: string) => {
  const key = name.trim().toLowerCase();
  return PLACEHOLDER_NAMES.has(key) ? "" : key;
};

const ICON_ROWS = new Map<number, IconRow>();
/** The 1858 rows that carry a real name, keyed by it. */
const ICON_ROWS_BY_NAME = new Map<string, IconRow>();
for (const line of iconsCsv.split(/\r?\n/).slice(1)) {
  if (!line) continue;

  // Only the first four columns are read, and no value in them is ever quoted,
  // so splitting on commas is safe here — the one row that does quote a comma
  // does it in a later column, past everything taken below.
  const [id, name, baseIconId, borderId] = line.split(",");
  const iconId = Number(id);
  const base = Number(baseIconId);
  if (!Number.isFinite(iconId) || !Number.isFinite(base)) continue;

  const row: IconRow = { name, baseIconId: base, borderId: Number(borderId) };

  // First row wins: one id is listed twice, with the same sprite both times.
  // The two rows carry different names, though, so the name index takes both.
  if (!ICON_ROWS.has(iconId)) ICON_ROWS.set(iconId, row);

  const key = nameKey(name);
  if (key && !ICON_ROWS_BY_NAME.has(key)) ICON_ROWS_BY_NAME.set(key, row);
}

export const getIconRow = (iconId: number) => ICON_ROWS.get(iconId);

/** An icon on none of the spell, style or skill sheets is on one of the item
 *  sheets — potions, charges and the like carry an item icon rather than a
 *  spell one, and the pages they sit on are what says so. */
const itemSpriteCss = (
  baseIconId: number,
  size: number,
  version: IconVersion,
): string | null => {
  if (iconBgCss(baseIconId, size, version)) return null;

  const directory = version === "new" ? "/icons/items/new" : "/icons/items";
  const sheet = getItemSpriteSheetFile(Math.floor(baseIconId / 100));
  return spriteCellCss(`${directory}/${sheet}`, baseIconId, size);
};

/** The sprite for a base icon id, from whichever family of sheets it falls on. */
export const spriteCssForBaseIcon = (
  baseIconId: number,
  size: number,
  version: IconVersion,
): string =>
  iconBgCss(baseIconId, size, version) ??
  (itemSpriteCss(baseIconId, size, version) as string);

export interface IconSprite {
  background: string;
  borderId: number;
}

/** Everything needed to draw one icon id, or null when the table has no row
 *  for it and the caller has to fall back to whatever else it knows. */
export const lookupIconSprite = (
  iconId: number,
  size: number,
  version: IconVersion,
): IconSprite | null => {
  const row = ICON_ROWS.get(iconId);
  if (!row) return null;

  return {
    background: spriteCssForBaseIcon(row.baseIconId, size, version),
    borderId: row.borderId,
  };
};

/**
 * The same, for an effect the table happens to name.
 *
 * A name is the one key that crosses between the two id spaces intact, which is
 * what makes it worth asking at all: Boreal Guard arrives carrying icon 15238,
 * a ClientEffect id held in no table here, and the row named "Boreal Guard" is
 * the only thing that knows its sprite is 110.
 */
export const lookupIconSpriteByName = (
  name: string,
  size: number,
  version: IconVersion,
): IconSprite | null => {
  const row = ICON_ROWS_BY_NAME.get(nameKey(name));
  if (!row) return null;

  return {
    background: spriteCssForBaseIcon(row.baseIconId, size, version),
    borderId: row.borderId,
  };
};
