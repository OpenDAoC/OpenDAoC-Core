// The stats window's inventory tab as game1127 lays it out (no XML: the stats window class, vtable 0x954f64, draws it
// itself while its tab is 1, [+0x5bce0]). Coordinates are from the stats window's top left, the tab strip included
// (the background pperdoll.bmp is 192 x 448 and its first 32 rows lie under the strip).
//
// 0x543b61 (the tab's layout, run by the draw 0x5422f2) adds a hot spot per thing (x0, x1, y0, y1, kind, id):
//   kind 0xbbb buttons: 0x3fe the doll (57-135, 68-230), 0x3f2-0x3f6 the five bags (172-187 x 277-303, 304-330,
//     331-357, 356-382, 385-411); kind 0xbb9 item slots: the 19 paper doll slots at the table 0x99e79c (x, y each; 32 x 32,
//     16 x 16 for ids 13 and 21-26) with ids 0-3 (= inventory slots 10-13) and 10-26 (= slots 21-37; 0x40808e /
//     0x407ee3: id + 10 for 0-3, id + 11 for 10-25), and the 8 backpack rows' icons (12-28 x y - 16..y, y = 294 + 17
//     row) with ids 0x28 + page * 8 + row (= slots 40-79); kind 0xbba: each row's name (29-149) and the five coins.
//   It writes "Enc: %d/%d" (string 0x38f, [+0x7c] / [+0x80] = Encumberance 0xBD weight / max via 0x47f082 -> 0x4cf678 ->
//     0x542324) at (44, 216) in font 6 (brit9gry.bmp), colour 0; each row's item name at (29, y - 14) in font 12
//     (9font.bmp), colour 2 when it is the item in hand (+0x14 [+4] = slot), else 0; each coin's "%d" in font 0
//     (9font.bmp) right aligned 3 px left of its coin, one row up: mithril [+0x4cbb4] at (167, 435), platinum at (43,
//     420), gold (85, 420), silver (126, 420), copper (167, 420) (table 0x99e874, MoneyUpdate 0xFA 0x41a3fc).
//   0x544fd8 lights the active weapon slots from hldbrite.bmp (40 x 38 each at (10 + 44 i, 231)); 0x544f51 lights the
//     shown bag from sacks.bmp (14 x 14 at row page * 14) at (172, 287 / 313 / 339 / 364 / 389).
// The constructor 0x5424fc blits coins.bmp's five 10 x 10 coins (mithril, platinum, gold, silver, copper; green is
// see-through) to the coin places once. The active weapons come from 0x420a5f -> 0x47f23f -> 0x54390b: the right hand
// lit when [0x998014] = 0 (right hand) / 2 (two-handed), the left when [0x998010] = 1 (left hand) / 3 (ranged).

export const STRIP_H = 32;
export const INV_W = 192, INV_H = 448;

// The paper doll: inventory slot, hot spot id, place, size (the hot spot's; the art of neck / cloak is 16 x 16 inside
// a 32 x 32 spot) and the slot's label as the bitmap spells it.
export const DOLL_SLOTS = [
  { slot: 10, id: 0, x: 14, y: 235, size: 32, label: 'R HAND' },
  { slot: 11, id: 1, x: 58, y: 235, size: 32, label: 'L HAND' },
  { slot: 12, id: 2, x: 102, y: 235, size: 32, label: '2-HAND' },
  { slot: 13, id: 3, x: 146, y: 235, size: 32, label: 'RANGED' },
  { slot: 21, id: 10, x: 154, y: 36, size: 32, label: 'HELM' },
  { slot: 22, id: 11, x: 154, y: 75, size: 32, label: 'HANDS' },
  { slot: 23, id: 12, x: 154, y: 195, size: 32, label: 'FEET' },
  { slot: 24, id: 13, x: 6, y: 116, size: 16, label: 'JWLRY' },
  { slot: 25, id: 14, x: 6, y: 36, size: 32, label: 'TORSO' },
  { slot: 26, id: 15, x: 136, y: 36, size: 16, spot: 32, label: 'CLOAK' },
  { slot: 27, id: 16, x: 6, y: 195, size: 32, label: 'LEGS' },
  { slot: 28, id: 17, x: 6, y: 75, size: 32, label: 'ARMS' },
  { slot: 29, id: 18, x: 40, y: 36, size: 16, spot: 32, label: 'NECK' },
  { slot: 32, id: 21, x: 170, y: 116, size: 16, label: 'WAIST' },
  { slot: 33, id: 22, x: 6, y: 169, size: 16, label: 'L WRIST' },
  { slot: 34, id: 23, x: 170, y: 169, size: 16, label: 'R WRIST' },
  { slot: 35, id: 24, x: 6, y: 143, size: 16, label: 'L RING' },
  { slot: 36, id: 25, x: 170, y: 143, size: 16, label: 'R RING' },
  // only with the mythical slot on (0x5458d8: [0xf93892])
  { slot: 37, id: 26, x: 70, y: 36, size: 16, label: 'MYTHICAL' },
];

// The backpack list: 8 rows a page, 5 pages (the bags) = slots 40-79.
export const BAG = {
  rows: 8, pages: 5, first: 40, rowY: 294, rowH: 17, iconX: 12, icon: 16, nameX: 29, nameRight: 149,
  sackX: 172, sackW: 16, sackSpots: [[277, 303], [304, 330], [331, 357], [356, 382], [385, 411]], sackLit: [287, 313, 339, 364, 389], sackCell: 14,
};
export const bagSlot = (page, row) => BAG.first + page * BAG.rows + row;
export const rowTop = (row) => BAG.rowY + row * BAG.rowH - 16;

export const ENC = { x: 44, y: 216 };
// The coins: value, place of the coin (the number ends 3 px left of it, one row up) and its cell in coins.bmp.
export const COINS = [
  { key: 'mithril', x: 167, y: 435, cell: 0 },
  { key: 'platinum', x: 43, y: 420, cell: 1 },
  { key: 'gold', x: 85, y: 420, cell: 2 },
  { key: 'silver', x: 126, y: 420, cell: 3 },
  { key: 'copper', x: 167, y: 420, cell: 4 },
];
export const COIN = 10;
// The active weapon frames (hldbrite.bmp cells of 40 x 38).
export const WEAPON_LIT = [{ slot: 10, x: 10 }, { slot: 11, x: 54 }, { slot: 12, x: 98 }, { slot: 13, x: 142 }].map((w, i) => ({ ...w, y: 231, sx: i * 40, w: 40, h: 38 }));

// Copper as the five coins (DOL Money: 100 copper a silver, 100 silver a gold, 1000 gold a platinum, 1000 platinum a
// mithril).
export function moneyParts(copper) {
  const c = Math.max(0, Math.floor(copper || 0));
  return { copper: c % 100, silver: Math.floor(c / 100) % 100, gold: Math.floor(c / 1e4) % 1000, platinum: Math.floor(c / 1e7) % 1000, mithril: Math.floor(c / 1e10) };
}

// The slots the active weapons light (rig.js activeWeaponSlots: { right: 10 | 12 | null, left: 11 | 13 | 12 | null }).
export function litWeaponSlots(active) {
  const lit = new Set();
  if (active?.right === 10 || active?.right === 12) lit.add(active.right);
  if (active?.left === 11 || active?.left === 13) lit.add(active.left);
  return lit;
}

// Where an item of ours is: a server item's slot ('server-<slot>'), else the worn key's slot (offline).
const KEY_SLOT = { weapon: 10, offhand: 11, ranged: 13, head: 21, hands: 22, feet: 23, jewel: 24, torso: 25, cloak: 26, legs: 27, arms: 28, neck: 29, waist: 32, bracer1: 33, bracer2: 34, ring1: 35, ring2: 36, mythical: 37 };
export function serverSlot(item) {
  const m = /^server-(\d+)$/.exec(item?.id ?? '');
  return m ? Number(m[1]) : null;
}
export function wornSlot(key, item) {
  const s = serverSlot(item);
  if (s !== null) return s;
  if (key === 'weapon' && item && (item.itemType === 12 || item.hand === 1)) return 12;
  return KEY_SLOT[key] ?? null;
}

// The inventory as slots: slot -> { item, count, key (worn) | index (backpack row) }. Offline the backpack is packed
// from slot 40.
export function inventorySlots(inv) {
  const out = new Map();
  for (const [key, item] of Object.entries(inv?.equip ?? {})) {
    if (!item) continue;
    const s = wornSlot(key, item);
    if (s !== null && !out.has(s)) out.set(s, { item, count: 1, key });
  }
  (inv?.bag ?? []).forEach((row, i) => {
    const s = serverSlot(row.item) ?? BAG.first + i;
    if (!out.has(s)) out.set(s, { item: row.item, count: row.count ?? 1, index: i });
  });
  return out;
}

// ---- the doll's view (inventory-doll.js)
export const DOLL_W = 112, DOLL_H = 192;
// The DLL's view: tan(half angle) = 0.1 / 2.
export const DOLL_FOV = (2 * Math.atan(0.05) * 180) / Math.PI;
// The real client's framing (Emptyfoo, real-82; inventory-doll.js): its figure's height in pixels, its feet's row and its
// middle column in the mask. Emptyfoo is a Briton woman (model 35, monsters.csv Tall 78) whose idle figure stands
// 68 units tall in ours (measured from a render, 2026-10-13).
export const DOLL_FRAME = { height: 141, feet: 168, centre: 53.3, figure: 68, tall: 78 };
// The view's height at the figure per unit of Tall: 192 rows of 68 / 78 x 192 / 141 (about 1.19). game1127's own
// constant is 0.95 of the 256 x 256 target (camera 9.5 x h away, tan 0.05); how the target lands in the arch is not
// traced, so the real capture sets the scale.
export const DOLL_VIEW = (DOLL_H / DOLL_FRAME.height) * (DOLL_FRAME.figure / DOLL_FRAME.tall);

// Where the camera stands and looks for a figure of monsters.csv Tall `tall` standing on the origin (scene units, y
// up, facing +z). game1127 does not fit the figure: 0x498b24 puts the doll camera at (-9.5, -0.15, 0.1) x h from the
// figure's origin, h = [obj+0x177c] = Tall x size % / 100 (0x412031 etc.; passed by 0x416c75 -> 0x480e5a ->
// 0x4cfb04 -> 0x4d31ed -> 0x4d3427). The view is so many h tall and the feet sit on a fixed row whatever the race:
// a kobold (Tall 63, 54 units) and a troll (Tall 110, 94 units) fill the arch alike. Our doll figure is not scaled by
// the size %, so Tall alone is h here. (The figure's bind-pose geometry bounds are no use: GPU-skinned parts keep
// their bind pose, boots at head height, see rig.js GPU_GEOMETRY.)
export function dollCamera(tall, frame = DOLL_FRAME, w = DOLL_W, h = DOLL_H) {
  const viewH = Math.max(1, tall) * DOLL_VIEW; // world units the canvas' rows cover
  const dist = viewH / (2 * Math.tan(((DOLL_FOV / 2) * Math.PI) / 180));
  const unit = viewH / h; // world units per pixel
  // the canvas' middle row is h / 2: the feet (y 0) are (frame.feet - h / 2) pixels below it
  const lookY = (frame.feet - h / 2) * unit;
  // the figure's middle (x 0) sits frame.centre columns from the left: the view's middle is (w / 2 - frame.centre) px right of it
  const cx = (w / 2 - frame.centre) * unit;
  return { position: [cx, lookY, dist], target: [cx, lookY, 0], near: Math.max(0.1, dist - viewH * 2), far: dist + viewH * 2 };
}
