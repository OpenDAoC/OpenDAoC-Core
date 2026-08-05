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

const ICON_ROWS = new Map<number, IconRow>();
for (const line of iconsCsv.split(/\r?\n/).slice(1)) {
  if (!line) continue;

  // Only the first four columns are read, and no value in them is ever quoted,
  // so splitting on commas is safe here — the one row that does quote a comma
  // does it in a later column, past everything taken below.
  const [id, name, baseIconId, borderId] = line.split(",");
  const iconId = Number(id);
  const base = Number(baseIconId);
  if (!Number.isFinite(iconId) || !Number.isFinite(base)) continue;
  // First row wins: one id is listed twice, with the same sprite both times.
  if (ICON_ROWS.has(iconId)) continue;

  ICON_ROWS.set(iconId, {
    name,
    baseIconId: base,
    borderId: Number(borderId),
  });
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
 * The same, but only for an icon that turns out to be an item.
 *
 * For anything drawn from the spell sheets the game's own spell table is the
 * better source and this says nothing, so a caller that already has a spell can
 * ask this without having its icon taken away from it.
 */
export const lookupItemIconSprite = (
  iconId: number,
  size: number,
  version: IconVersion,
): IconSprite | null => {
  const row = ICON_ROWS.get(iconId);
  if (!row) return null;

  const background = itemSpriteCss(row.baseIconId, size, version);
  return background ? { background, borderId: row.borderId } : null;
};
