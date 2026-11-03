/**
 * The sprite sheets, and the arithmetic that addresses a cell on one.
 *
 * Every sheet is a 10×10 grid addressed row-major: the page comes from the
 * hundreds of a sprite cell id and the row and column from the last two digits.
 *
 * Kept apart from the lookup tables in ./index so that util.ts can re-export
 * the item helper without the two files importing each other.
 */

export type IconVersion = "old" | "new";

/**
 * Item sheets are named inconsistently enough that the mapping is a table
 * rather than a formula. Several pages deliberately share a sheet.
 */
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
  if (page === 14) return "itm14_b.webp";
  return `itm${page}_b.webp`;
};

/**
 * The spell, style or skill sheet a sprite cell lives on, or null when it is on
 * neither — which means it is on an item sheet instead.
 *
 * Pages 0–400   → spl_*        Pages 500–800 → cbt_*
 * Page 1600     → skl_1600     Page 1800     → spl_1800
 */
export const resolveSheet = (
  baseIconId: number,
  version: IconVersion = "old",
): string | null => {
  const page = Math.floor(baseIconId / 100) * 100;
  const prefix = version === "new" ? "/icons/spells/new" : "/icons/spells";
  const cbtPrefix = version === "new" ? "/icons/styles/new" : "/icons/styles";

  if (page >= 0 && page <= 400) return `${prefix}/spl_${page}.webp`;
  if (page >= 500 && page <= 800) return `${cbtPrefix}/cbt_${page}.webp`;
  if (page === 1800) return `${prefix}/spl_1800.webp`;
  if (page === 1600) return `${prefix}/skl_1600.webp`;
  return null;
};

/**
 * A CSS `background` shorthand slicing one cell out of a sheet. `size` is the
 * cell edge in pixels, which the whole sheet is scaled to match.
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
