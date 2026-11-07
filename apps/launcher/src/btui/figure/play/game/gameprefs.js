import { apiUrl } from '../zone-viewer/api.js';
// The client's interface skin and figure version choices (game1127 options menu 0x55cddc and its Figure Version
// Config window 0x5a56ac), with the user.dat keys they live under. The browser cannot write user.dat, so a choice made
// here is kept in localStorage; user.dat's value is the default until one is made.

// ------------------------------------------------------------------ Interface: Skin Choice
// The "Skin Choice:" combo (option 9 of 0x55cddc; filled by 0x55e31d): "Atlantis Skin" is skin 0 and, when the install
// has every expansion's zones (0xf93894 clear), "Custom Skin" is skin 8. The choice is user.dat [interface] item1
// (0x55f6be saves the skin id of the picked entry; 0x55f32e shows it). At startup 0x40ffbe resets any other value to 0.
export const SKIN_CHOICES = [{ id: 0, label: 'Atlantis Skin' }, { id: 8, label: 'Custom Skin' }];

// user.dat [interface] item1 as the client takes it (0x40ffbe): 0 or 8, anything else 0.
export function skinFromUserDat(value) {
  const v = Number(value);
  return v === 8 ? 8 : 0;
}

export const skinComboIndex = (skin) => Math.max(0, SKIN_CHOICES.findIndex((c) => c.id === skin));
export const skinFromCombo = (i) => SKIN_CHOICES[i]?.id ?? 0;

// The ui/<folder> a skin's XML templates and art are read from (the interface's constructor 0x4b96bd, skin from
// 0x47e10f): 1 minimal, 2 classic, 3 atlantis, 4 albion, 5 midgard, 6 hibernia, 8 custom, anything else isles
// (skin 7 is made 3 by 0x4fb6ac). A file the folder lacks is read from ui/Atlantis instead (0x4f7719: "File '%s/%s'
// was not found, defaulting to '%s/%s'!"), so the Custom Skin without a ui/custom folder is the Atlantis one.
// The skin is read only when the interface is made: a new choice shows the next time the game starts (the option
// has no description and no restart notice in 0x55dd55).
export function skinFolder(skin) {
  return { 1: 'minimal', 2: 'classic', 3: 'atlantis', 4: 'albion', 5: 'midgard', 6: 'hibernia', 7: 'atlantis', 8: 'custom' }[skin] ?? 'isles';
}

// The skin this session's interface was made with (clientui setUiSkin), for the interface art requests: the server
// reads a legacy bitmap page from that skin's data folders (ui-art.ts legacyDataDirs, 0x4fb6ac: skin 0 data/skin1,
// the Custom Skin data/atlantis). `uiArtPath('legacy_trade')` -> 'ui/legacy_trade?skin=isles'.
let uiSkin = 'atlantis';
export function setUiSkin(folder) { uiSkin = folder || 'atlantis'; }
export const uiArtPath = (name) => (uiSkin !== 'atlantis' ? `ui/${name}?skin=${encodeURIComponent(uiSkin)}` : `ui/${name}`);

// ------------------------------------------------------------------ Configure Figure Versions
// The figure each race and gender is drawn with: 1 Catacombs (fig3), 0 Classic. user.dat [character_version] "<r>-<g>"
// for slot r = race - 1 (0..20) and gender g (0 male, 1 female), and "500-0" for horses (0x441a63 reads them, default
// 1; 0x5af0c9 writes them). 0x5af03f answers 1 for a slot or gender out of range.
export const FIGURE_SLOTS = 21;
export const HORSE_KEY = '500-0';

// The race records the Figure Version Config window lists (0x5a5827 walks the race table, filled by 0x5b05cc Albion,
// 0x5b1c4d Midgard, 0x5b3150 Hibernia, indexed by race id): record +0x00 race id, +0x08 a string id, +0x0c the name,
// +0x50 a hidden flag, +0x54 a mask. A row is made unless +0x50 != 0 or (+0x54 == 0 and [0x104a70c] & 1)
// (0x5a58a8..0x5a58bf: `cmp [edi+0x50], 0 / jne skip; sete al <- [edi+0x54] == 0; test [0x104a70c], eax / jne
// skip`). Every record's mask is 7 or 1, so only +0x50 decides: the three Minotaur records (19 Albion, 20 Midgard,
// 21 Hibernia) have it set and are the only ones left out; their slots keep their user.dat value. The label is
// 0x7303fb(name, string id) on the string table [0x104c0ec]: a translation when that table is loaded, else the
// record's own name, which is what an English client shows (every 0x7303fb call passes the English text as the
// fallback), hence "HalfOgre". Rows go in race id order (the table's order), 25 px apart from y 50, then Horses
// (0x5a5be1).
export const RACE_RECORDS = [
  [1, 'Briton', 0], [2, 'Avalonian', 0], [3, 'Highlander', 0], [4, 'Saracen', 0], [5, 'Norseman', 0], [6, 'Troll', 0], [7, 'Dwarf', 0],
  [8, 'Kobold', 0], [9, 'Celt', 0], [10, 'Firbolg', 0], [11, 'Elf', 0], [12, 'Lurikeen', 0], [13, 'Inconnu', 0], [14, 'Valkyn', 0],
  [15, 'Sylvan', 0], [16, 'HalfOgre', 0], [17, 'Frostalf', 0], [18, 'Shar', 0], [19, 'Minotaur', 1], [20, 'Minotaur', 1], [21, 'Minotaur', 1],
].map(([race, name, hidden]) => ({ race, name, hidden }));
export const FIGURE_RACES = RACE_RECORDS.filter((r) => !r.hidden).map(({ race, name }) => ({ race, name }));

// The value shown for a choice (0x5a5de7): 1 is "Catacombs", anything else "Classic".
export const versionLabel = (v) => (v === 1 ? 'Catacombs' : 'Classic');

export function defaultFigureVersions() {
  return { races: Array.from({ length: FIGURE_SLOTS }, () => [1, 1]), horses: 1 };
}

// user.dat's [character_version] section (key -> value strings) as the versions.
export function parseFigureVersions(section) {
  const v = defaultFigureVersions();
  for (const [key, raw] of Object.entries(section ?? {})) {
    const n = Number(raw);
    if (!Number.isInteger(n)) continue;
    if (key === HORSE_KEY) { v.horses = n; continue; }
    const m = /^(\d+)-([01])$/.exec(key);
    if (m && +m[1] < FIGURE_SLOTS) v.races[+m[1]][+m[2]] = n;
  }
  return v;
}

// The versions as user.dat writes them (0x5af0c9): every "<slot>-<gender>", then "500-0".
export function figureVersionsSection(v) {
  const out = {};
  for (let r = 0; r < FIGURE_SLOTS; r++) for (let g = 0; g < 2; g++) out[`${r}-${g}`] = String(v.races[r]?.[g] ?? 1);
  out[HORSE_KEY] = String(v.horses ?? 1);
  return out;
}

// The player character models by race (rows, race 1..21) and class column, male (0x928be8) and female (0x928fd8):
// 0x4027c6 finds a model in them for its race (row + 1) and gender.
const MALE_MODELS = [
  [14, 32, 33, 34, 471, 472, 254, 255, 256, 257, 473, 474], [61, 62, 63, 64, 495, 496, 278, 279, 280, 281, 497, 498],
  [39, 40, 41, 42, 487, 488, 262, 263, 264, 265, 489, 490], [48, 49, 50, 51, 479, 480, 270, 271, 272, 273, 481, 482],
  [153, 154, 155, 156, 503, 504, 157, 158, 159, 160, 505, 506], [137, 138, 139, 140, 511, 512, 141, 142, 143, 144, 513, 514],
  [185, 186, 187, 188, 519, 520, 189, 190, 191, 192, 521, 522], [169, 170, 171, 172, 527, 528, 173, 174, 175, 176, 529, 530],
  [302, 303, 304, 305, 535, 536, 306, 307, 308, 309, 537, 538], [286, 287, 288, 289, 552, 552, 290, 291, 292, 293, 553, 554],
  [334, 335, 336, 337, 559, 560, 338, 339, 340, 341, 561, 562], [318, 319, 320, 321, 543, 544, 322, 323, 324, 325, 545, 546],
  [716, 717, 720, 721, 805, 806, 718, 719, 722, 723, 807, 808], [773, 774, 775, 776, 832, 833, 777, 778, 779, 780, 834, 835],
  [700, 701, 702, 703, 849, 850, 704, 705, 706, 707, 851, 852], [1008, 1009, 1010, 1011, 1012, 1013, 1014, 1015, 1016, 1017, 1018, 1019],
  [1051, 1052, 1053, 1054, 1055, 1056, 1057, 1058, 1059, 1060, 1061, 1062], [1075, 1076, 1077, 1078, 1079, 1080, 1081, 1082, 1083, 1084, 1085, 1086],
  [1395, 1396, 1397, 1398, 1399, 1400, 1401, 1402, 1403, 1404, 1405, 1406], [1407, 1408, 1409, 1410, 1411, 1412, 1413, 1414, 1415, 1416, 1417, 1418],
  [1419, 1420, 1421, 1422, 1423, 1424, 1425, 1426, 1427, 1428, 1429, 1430],
];
const FEMALE_MODELS = [
  [35, 36, 37, 38, 475, 476, 258, 259, 260, 261, 477, 478], [65, 66, 67, 68, 499, 500, 282, 283, 284, 285, 501, 502],
  [43, 44, 45, 46, 491, 492, 266, 267, 268, 269, 493, 494], [52, 53, 54, 55, 483, 484, 274, 275, 276, 277, 485, 486],
  [161, 162, 163, 164, 507, 508, 165, 166, 167, 168, 509, 510], [145, 146, 147, 148, 515, 516, 149, 150, 151, 152, 517, 518],
  [193, 194, 195, 196, 523, 524, 197, 198, 199, 200, 525, 526], [177, 178, 179, 180, 531, 532, 181, 182, 183, 184, 533, 534],
  [310, 311, 312, 313, 539, 540, 314, 315, 316, 317, 541, 542], [294, 295, 296, 297, 555, 556, 298, 299, 300, 301, 557, 558],
  [342, 343, 344, 345, 563, 564, 346, 347, 348, 349, 565, 566], [326, 327, 328, 329, 547, 548, 330, 331, 332, 333, 549, 550],
  [724, 725, 728, 729, 809, 810, 726, 727, 730, 731, 811, 812], [781, 782, 783, 784, 836, 837, 785, 786, 787, 788, 836, 837],
  [708, 709, 710, 711, 853, 854, 712, 713, 714, 715, 855, 856], [1020, 1021, 1022, 1023, 1024, 1025, 1026, 1027, 1028, 1029, 1030, 1031],
  [1063, 1064, 1065, 1066, 1067, 1068, 1069, 1070, 1071, 1072, 1073, 1074], [1087, 1088, 1089, 1090, 1091, 1092, 1093, 1094, 1095, 1096, 1097, 1098],
];

// The race (1..21) and gender (0 male, 1 female) of a player character model, or null (0x4027c6: the male table
// first, row = index / 12).
export function raceGenderOf(model) {
  if (!model) return null;
  for (const [gender, table] of [[0, MALE_MODELS], [1, FEMALE_MODELS]]) {
    const row = table.findIndex((r) => r.includes(model));
    if (row >= 0) return { race: row + 1, gender };
  }
  return null;
}

// Whether a figure of monsters.csv `model` is drawn with its Catacombs figure (0x433d44: 0x434599 takes the classic
// NIF when 0x5af03f(race - 1, gender) is 0; a model of no race is slot -1, which answers 1). A player's own horse takes
// "500-0" (0x435afa callers: 0x434599 / 0x434633 with DAT_00f8dbcc).
export function usesCatacombs(versions, model, { horse = false } = {}) {
  if (!versions) return true;
  if (horse) return versions.horses !== 0;
  const rg = raceGenderOf(model);
  if (!rg) return true;
  return (versions.races[rg.race - 1]?.[rg.gender] ?? 1) !== 0;
}

// ------------------------------------------------------------------ the browser's copy
const SKIN_KEY = 'daoc.interfaceSkin', VERSIONS_KEY = 'daoc.figureVersions';
const store = () => { try { return globalThis.localStorage ?? null; } catch { return null; } };

// The saved skin id, or null when none was picked here.
export function savedSkin() {
  try { const v = store()?.getItem(SKIN_KEY); return v == null ? null : skinFromUserDat(v); } catch { return null; }
}
export function saveSkin(skin) { try { store()?.setItem(SKIN_KEY, String(skinFromUserDat(skin))); } catch { /* not kept */ } }

// The saved versions, or null when none were saved here.
export function savedFigureVersions() {
  try { const v = store()?.getItem(VERSIONS_KEY); return v ? parseFigureVersions(JSON.parse(v)) : null; } catch { return null; }
}
export function saveFigureVersions(v) { try { store()?.setItem(VERSIONS_KEY, JSON.stringify(figureVersionsSection(v))); } catch { /* not kept */ } }

// user.dat's sections (game-api 'userdat'), fetched once.
let userDatSections;
export function userDatSectionsOnce() {
  userDatSections ??= fetch(apiUrl('userdat')).then((r) => (r.ok ? r.json() : null)).then((d) => d?.options ?? null).catch(() => null);
  return userDatSections;
}

// The skin to build the interface with: the one picked here, else user.dat's.
export async function currentSkin() {
  const saved = savedSkin();
  if (saved !== null) return saved;
  const u = await userDatSectionsOnce();
  return skinFromUserDat(u?.interface?.item1 ?? 0);
}

// The figure versions in force: the ones saved here, else user.dat's.
export async function currentFigureVersions() {
  return savedFigureVersions() ?? parseFigureVersions((await userDatSectionsOnce())?.character_version);
}

// "Classic" / "Catacombs" (controls 1004 / 1005 -> 0x5a5f9a): every listed race's choices and Horses take the value;
// the slots of races the window does not list are set to 1.
export function setAllFigureVersions(v, value) {
  const listed = new Set(FIGURE_RACES.map((r) => r.race - 1));
  return { races: v.races.map((pair, slot) => (listed.has(slot) ? [value, value] : [1, 1])), horses: value };
}

// One race's (or Horses') choice flipped: the row's left and right arrows (0x5a554e) step between the two values.
export function toggleFigureVersion(v, slot, gender) {
  if (slot === 'horses') return { ...v, horses: v.horses === 1 ? 0 : 1 };
  return { ...v, races: v.races.map((pair, s) => (s === slot ? pair.map((x, g) => (g === gender ? (x === 1 ? 0 : 1) : x)) : pair)) };
}

// ------------------------------------------------------------------ the windows
// The Game Options window (ui options_window.xml) with the two choices of the client's Options Menu "Interface" and
// Graphics sections (0x55cddc) put under its own Interface rows: "Skin Choice:" and its combo (combo@545, the label
// at x 40 like the window's other rows), then the "[Configure Figure Versions...]" link (option 0x14, a label the
// client clicks; here the label and a hotspot firing ConfigureFigureVersions). The window grows by the two rows, its
// OK button moving down with the bottom.
export const SKIN_ROW_Y = 545, FIGVER_ROW_Y = 567, OPTIONS_GROW = 45;
export function optionsWindowWithChoices(win) {
  if (!win || win.controls?.some((c) => c.OnClickEvent === 'ConfigureFigureVersions')) return win;
  const height = Number(win.Height) || 600;
  const grow = (c) => {
    if (c.def === 'FullResizeImageDef' && Number(c.Height) >= height - 1) return { ...c, Height: Number(c.Height) + OPTIONS_GROW };
    if (c.def === 'ButtonDef' && c.Label === 'OK') return { ...c, Position: { ...c.Position, Y: (c.Position?.Y ?? 0) + OPTIONS_GROW } };
    return c;
  };
  // the window's own option rows are 192,192,192 (its section headers 255); the client draws its Options Menu links
  // ("[Configure Figure Versions...]", "[Configure Keyboard...]") in DAT_0099e8a4 = 1,1,1,1 - white - and its option
  // labels in DAT_0099e8b4 (147,145,145), dimmer than this window's rows, so "Skin Choice:" takes the rows' grey.
  const grey = { R: 192, G: 192, B: 192, A: 255 }, link = { R: 255, G: 255, B: 255, A: 255 };
  const row = (Data, Y, Width = 150, Color = grey) => ({ def: 'LabelDef', Color, FontName: 'arial11', Width, Height: 15, MaxCharacters: 50, Data, Position: { X: 40, Y } });
  return {
    ...win,
    Height: height + OPTIONS_GROW,
    controls: [
      ...win.controls.map(grow),
      row('Skin Choice:', SKIN_ROW_Y),
      { def: 'ComboBoxDef', Position: { X: 215, Y: SKIN_ROW_Y }, ControlId: 1032, Templatename: 'generic_combobox' },
      row('[Configure Figure Versions...]', FIGVER_ROW_Y, 200, link),
      { def: 'InvisibleButtonDef', Position: { X: 40, Y: FIGVER_ROW_Y }, Width: 170, Height: 15, OnClickEvent: 'ConfigureFigureVersions' },
    ],
  };
}

// The Figure Version Config window: pregame/figure_version_config.xml (title, Male / Female, Classic, Catacombs and
// Done) and the rows 0x5a5827 / 0x5a5be1 add: at y = (row + 2) x 25 the name (x 25, 60 x 16) and for each gender g the
// left arrow (x 101 + 185g), the value (x 112 + 185g, 130 x 16, centred) and the right arrow (x 240 + 185g), in
// 147,145,145 (0x3f139394 / 0x3f119192). Each arrow fires FigVersion:<slot>:<gender> (or FigVersion:horses:0); value
// labels are controls 2000 + row x 2 + gender (the bind's 'fig_version_config#<id>' text).
export const FIGVER_VALUE_ID = 2000;
export function figureRows() {
  return [...FIGURE_RACES.map((r) => ({ name: r.name, slot: r.race - 1, genders: 2 })), { name: 'Horses', slot: 'horses', genders: 1 }];
}
export function figureVersionWindow(base) {
  if (!base) return null;
  const color = { R: 147, G: 145, B: 145, A: 255 };
  const controls = [...(base.controls ?? [])];
  figureRows().forEach((r, i) => {
    const Y = (i + 2) * 25;
    controls.push({ def: 'LabelDef', Color: color, FontName: 'arial11', Width: 60, Height: 16, MaxCharacters: 64, Data: r.name, Position: { X: 25, Y } });
    for (let g = 0; g < r.genders; g++) {
      const event = `FigVersion:${r.slot}:${g}`;
      controls.push({ def: 'ButtonDef', TemplateName: 'button_left', OnClickEvent: event, Position: { X: 101 + 185 * g, Y } });
      controls.push({ def: 'LabelDef', Color: color, FontName: 'arial11', Width: 130, Height: 16, MaxCharacters: 64, Data: '', ControlId: FIGVER_VALUE_ID + i * 2 + g, Alignment: { CenterHorizontally: true, CenterVertically: true }, Position: { X: 112 + 185 * g, Y } });
      controls.push({ def: 'ButtonDef', TemplateName: 'button_right', OnClickEvent: event, Position: { X: 240 + 185 * g, Y } });
    }
  });
  return { ...base, controls };
}

// The value a row's label shows (see figureVersionWindow).
export function figureRowValue(v, row, gender) {
  return versionLabel(row.slot === 'horses' ? v.horses : (v.races[row.slot]?.[gender] ?? 1));
}
