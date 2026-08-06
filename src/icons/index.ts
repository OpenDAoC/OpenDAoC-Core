/**
 * Turning an id the server sends into a sprite.
 *
 * ── Why a kind is needed ────────────────────────────────────────────────────
 *
 * The client stacks three numbering schemes, and they overlap almost entirely:
 *
 *   sprite cell   0–1687   page = floor(n/100)*100, cell = n%100
 *   icons.csv row 0–4578   the sprite table: row → cell, border, overlay
 *   client spell  0–15251  spells.csv row → an icons.csv row
 *
 * So a bare number says nothing on its own — 4275 is "Galaxy of Scintillation"
 * read as a spell id and "Concentration" read as an icon id. Reading one as the
 * other lands on real artwork rather than on nothing, which is why the old
 * spell-id-for-everything lookup looked like it worked: it was silently wrong
 * for every ability (0 of 177 correct), not visibly broken for any.
 *
 * The game client is told which space to use — the byte after the icon index in
 * SendUpdateIcons — and now so is the launcher, via `Kind` on the effect push
 * and `iconKind` on the macro editor payload. Never guess it here.
 *
 * ── The tables ──────────────────────────────────────────────────────────────
 *
 * `icon_tables.json` is generated from the client's own MPK data by
 * `blackthorn-website/scripts/gen_icon_tables.ts`. The icons.csv row is the one
 * key everything translates into, so the other three tables are each just
 * `id → icons.csv row`. Abilities need no table: their icon already is one.
 */

import tables from "../data/icon_tables.json";
import {
  getItemSpriteSheetFile,
  resolveSheet,
  spriteCellCss,
  type IconVersion,
} from "./sheets";

export {
  getItemSpriteSheetFile,
  resolveSheet,
  spriteCellCss,
  type IconVersion,
} from "./sheets";

/** Which table an id is a row in. Mirrors `IconKind` on the server. */
export type IconKind = "icon" | "spell" | "style" | "item";

/**
 * Above this, an ability's icon is a spell id rather than an icons.csv row.
 * The client's own threshold; it works because icons.csv stops at 4578. Only
 * needed where the server has not already said which it is.
 */
export const ABILITY_ICON_MAX = 5000;

export interface IconRow {
  /** The sprite cell: page from the hundreds, row and column from the rest. */
  baseIconId: number;
  /** Drives the border colour. -1 for none. */
  borderId: number;
  /** Badge index into the overlay sheet, 100+. -1 for none. */
  overlay: number;
}

const ICONS = new Map<number, IconRow>(
  (tables.icons as number[][]).map(([row, baseIconId, borderId, overlay]) => [
    row,
    { baseIconId, borderId, overlay },
  ]),
);

const toRow = (pairs: number[][]) =>
  new Map<number, number>(pairs as [number, number][]);

/** `id → icons.csv row`, one per id space that needs translating. */
const LOOKUPS: Record<Exclude<IconKind, "icon">, Map<number, number>> = {
  spell: toRow(tables.spell),
  style: toRow(tables.style),
  item: toRow(tables.item),
};

/** The icons.csv row an id resolves to, or null when nothing answers for it. */
export const iconRowFor = (kind: IconKind, id: number): number | null => {
  if (!Number.isFinite(id) || id <= 0) return null;
  if (kind === "icon") return ICONS.has(id) ? id : null;
  return LOOKUPS[kind].get(id) ?? null;
};

/** Everything known about an id's artwork, or null when nothing answers. */
export const resolveIcon = (kind: IconKind, id: number): IconRow | null => {
  const row = iconRowFor(kind, id);
  return row === null ? null : (ICONS.get(row) ?? null);
};

/**
 * The sheet a sprite cell lives on.
 *
 * `resolveSheet` covers the spell, style and skill sheets. A cell it does not
 * recognise is on one of the item sheets — potions and charges carry item
 * artwork rather than spell artwork, and the page they sit on is what says so.
 * Item ids go straight to the item sheets: a few hundred of them sit on pages
 * that would otherwise be read as spell pages.
 */
const sheetFor = (
  baseIconId: number,
  kind: IconKind,
  version: IconVersion,
): string => {
  if (kind !== "item") {
    const sheet = resolveSheet(baseIconId, version);
    if (sheet) return sheet;
  }

  const directory = version === "new" ? "/icons/items/new" : "/icons/items";
  return `${directory}/${getItemSpriteSheetFile(Math.floor(baseIconId / 100))}`;
};

export interface IconSprite {
  /** A CSS `background` shorthand slicing the one cell out of its sheet. */
  background: string;
  borderId: number;
  overlay: number;
}

/**
 * Everything needed to draw one id, or null when no table answers for it — in
 * which case draw a blank rather than falling back to another reading of the
 * number, which is how the wrong artwork got on screen before.
 */
export const iconSprite = (
  kind: IconKind,
  id: number,
  size: number,
  version: IconVersion = "old",
): IconSprite | null => {
  const row = resolveIcon(kind, id);
  if (!row) return null;

  return {
    background: spriteCellCss(
      sheetFor(row.baseIconId, kind, version),
      row.baseIconId,
      size,
    ),
    borderId: row.borderId,
    overlay: row.overlay,
  };
};

/** Just the `background`, for the many call sites that want only that. */
export const iconBackground = (
  kind: IconKind,
  id: number,
  size: number,
  version: IconVersion = "old",
): string | undefined => iconSprite(kind, id, size, version)?.background;

/**
 * An item's icon from its model id, at a scale rather than a pixel size.
 *
 * Kept in its old shape because it has a few hundred call sites; `util.ts`
 * re-exports it from here so none of them had to change.
 */
export const getItemImageUrl2 = (
  itemModel: number,
  scale: number,
  version: IconVersion = "old",
): string => iconBackground("item", itemModel, 32 * scale, version) ?? "";

/**
 * Every id that resolves to a distinct sprite, for the macro icon picker.
 * Deduplicated by sprite so the grid does not repeat the same artwork under the
 * dozen spell ids that share it.
 */
export const distinctSpellIcons = (): {
  spellId: number;
  baseIconId: number;
}[] => {
  const seen = new Set<number>();
  const choices: { spellId: number; baseIconId: number }[] = [];

  for (const [spellId, row] of LOOKUPS.spell) {
    const icon = ICONS.get(row);
    if (!icon || seen.has(icon.baseIconId)) continue;

    // Only cells that land on a sheet that ships with the launcher.
    if (!resolveSheet(icon.baseIconId, "old")) continue;

    seen.add(icon.baseIconId);
    choices.push({ spellId, baseIconId: icon.baseIconId });
  }

  return choices;
};
