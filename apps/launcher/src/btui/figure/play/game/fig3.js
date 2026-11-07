// Which meshes a Catacombs ("fig3") figure shows, as game1127.dll decides it. No rendering here: the figure
// tables come from the server (server/zone-viewer/fig3.ts), the meshes are put together in zone-viewer/fig3mesh.js.
//
// A creature keeps one value per fig3 part ("cut"). They start at 0x4244c7, each worn item sets some
// (equipment handler 0x41b68d -> 0x41b660 -> 0x424633 -> 0x4247f6, Catacombs branch 0x424881), and 0x424c58
// copies them into the figure ([obj + 0x120 + part * 4]), where the part loader 0x475e25 turns each into a
// fig3map cut. Parts: 0 head, 1 body, 2 lbody, 3 legs, 4 boots, 5 arms, 6 gloves, 7 cloak, 8 hair, 9 full helm.

export const PART_NAMES = ['head', 'body', 'lbody', 'legs', 'boots', 'arms', 'gloves', 'cloak', 'hair', 'helm'];
export const UNSET = 0x22; // 0x4244c7's start value: no mesh
export const NONE = 0x23; // "leave the part off" (cloak, and hair under a head-swap helmet)

// Inventory slot (21 helm ... 28 arms) -> the client's equipment index (0x41b8e1: slot - 0x15).
export const slotIndexOf = (slot) => slot - 21;

// 0x4244c7 / 0x42448e: the parts before anything is worn. A figure whose monster row has a boots skin (part 4 of
// the getter 0x425c02, monsters.csv col 74) shows head, body, lbody, legs, boots, arms and gloves at cut 1 and no
// cloak; hair is the creature's hair style (+0x1846, players) or 1.
export function defaultCuts(fig3, { hairStyle = 0 } = {}) {
  const cuts = new Array(10).fill(UNSET);
  cuts[9] = 0; // never set by 0x424c58; only a head-swap helmet reaches part 9 (see partMeshes)
  if (fig3?.skins?.boots) {
    for (const p of [0, 1, 2, 3, 4, 5, 6]) cuts[p] = 1;
    cuts[7] = NONE;
  }
  cuts[8] = hairStyle || 1;
  return cuts;
}

// A classic (single NIF) figure gets the same part values, but they pick its nodes by name (0x4768fc, run on the
// figure's shared template before each copy, 0x475e25 type 0): for every part with a value but hair (8), the wanted
// name is the part name (0x476bb0) + the value's suffix (0x476964), and 0x4813cb walks the tree from the root,
// showing the node named exactly that (any case) and hiding (AppCulled) any other node whose name starts with the
// part name, without looking below either; other NiNodes are searched on. Part 10 is 'Lod' (+0x100).
export const CLASSIC_PART_NAMES = ['Head', 'Body', 'Lbody', 'Legs', 'Boots', 'Arms', 'Gloves', 'Cloak', 'Hair', 'FullHelm', 'Lod'];
const CUT_SUFFIX = ['0', '1', '2', '3', '4', '5', '6', '1b', '2b', '3b', '4b', '5b', '6b', '1a', '1c', '1d',
  'A1', 'A2', 'A3', 'A4', 'A5', 'A6', 'A7', 'A8', 'A9', 'A10', 'A11', 'A12', 'B1', 'B2', 'B3', 'B4', 'B5', 'B6', '', 'XX'];
export const cutSuffix = (v) => CUT_SUFFIX[v >= 0 && v <= 0x22 ? v : 0x23];

// The values of a creature whose classic monster row has no boots skin (0x4244c7 leaves them all 0x22, hair 0x23, the
// helm and Lod parts 0): only parts named exactly Head, Body, Lbody, Legs, Boots, Arms, Gloves or Cloak stay. Live in
// the real client (2026-10-12) the Mularn Bind Stone (model 1 figures/Dem.NIF, whose one mesh sits under 'Body1')
// had every part 0x22, its template's 'Body1' flags 2 -> 3 and its figure no body, while rat.nif's 'Body' stayed.
export const MONSTER_PART_VALUES = [UNSET, UNSET, UNSET, UNSET, UNSET, UNSET, UNSET, UNSET, NONE, 0, 0];

// Whether 0x4768fc hides the mesh at the end of `path` (node names from the root down) for these part values.
export function classicPartHidden(path, values = MONSTER_PART_VALUES) {
  for (let s = 0; s < CLASSIC_PART_NAMES.length; s++) {
    if (!values[s] || s === 8) continue;
    const prefix = CLASSIC_PART_NAMES[s].toLowerCase();
    const wanted = prefix + cutSuffix(values[s]).toLowerCase();
    for (const raw of path) {
      const name = (raw || '').toLowerCase();
      if (name === wanted) break;
      if (name.startsWith(prefix)) return true;
    }
  }
  return false;
}

// The part values of a classic figure (indices as CLASSIC_PART_NAMES), as game1127 sets them on the creature:
// 0x4244c7 starts every part at 0x22 (hair 0x23, classic figures never get a hair value: 0x42448e); a monsters.csv
// row with a boots skin (col 9, `partCuts`) gets head, body, lbody, legs, boots, arms, gloves 1 and cloak 0x23
// ('CloakXX': no cloak). Then, whatever the row (0x424594-0x4245ec): col 16 'Kilt' (+0x7c) lbody 2; col 17 'Sarac.'
// (+0x80) body, arms, lbody 2; col 24 'Norse' (+0x9c) body, arms 2; col 20 'Head Geom.' (+0x8c) 1 / 2 head 0x10 /
// 0x1c (HeadA1 / HeadB1; 0: 'Head1', which no humanoid NIF has). The full helm (9) and Lod (10, creature +0x100,
// not traced) values are left 0, which 0x4768fc skips.
// Then each worn item (0x424633 -> 0x4247f6, classic branch 0x424936) in equipment order (inventory slot 21 + i,
// i = 0..16). `items`: [{ slot, object }] with `object` the server's classic record (figures.ts appearance
// `classic`: objects.csv '#' columns). `opts`: hoodUp (+0xdf2), cloakHidden (+0xd90), helmHidden (+0xdb4).
// `figure`: the MobFigure (partCuts, headGeom, female, helmWear { armour col 28, noArmor col 61 }, partFlags
// { kilt, saracen, norse, noHelm col 87 }).
export function classicPartValues(figure, items = [], opts = {}) {
  const v = [UNSET, UNSET, UNSET, UNSET, UNSET, UNSET, UNSET, UNSET, NONE, 0, 0];
  const [HEAD, BODY, LBODY, LEGS, BOOTS, ARMS, GLOVES, CLOAK] = [0, 1, 2, 3, 4, 5, 6, 7];
  if (figure?.partCuts) {
    for (const p of [HEAD, BODY, LBODY, LEGS, BOOTS, ARMS, GLOVES]) v[p] = 1;
    v[CLOAK] = NONE;
  }
  const f = figure?.partFlags ?? {};
  const geom = figure?.headGeom | 0;
  if (f.kilt) v[LBODY] = 2;
  if (f.saracen) v[BODY] = v[ARMS] = v[LBODY] = 2;
  if (f.norse) v[BODY] = v[ARMS] = 2;
  if (geom === 1) v[HEAD] = 0x10;
  else if (geom === 2) v[HEAD] = 0x1c;

  const byIndex = new Map();
  for (const it of items) {
    const i = slotIndexOf(it?.slot);
    if (it?.object && i >= 0 && i < 17) byIndex.set(i, it.object);
  }
  const cloakObj = byIndex.get(5), bodyObj = byIndex.get(4);
  const wear = figure?.helmWear ?? {};
  const armour = wear.armour ?? 1; // col 28 (+0xac); figures without the column dress as 1
  for (const i of [...byIndex.keys()].sort((a, b) => a - b)) {
    const o = byIndex.get(i);
    // 0x424633: which slots are dressed, and the 'wide' flag (6th argument): the body under a shown cloak, a cloak
    // without body armour
    let wide = false;
    if (i === 0) {
      if (opts.helmHidden) continue;
      if (f.noHelm === 1 && !o.noArmorHelm) continue; // col 87 vs objects col 97 (0x424770)
      if (cloakKind(cloakObj, opts) === 2) continue; // under a raised hood
      if (o.headSwap) continue; // col 96: fig3 only (0x4247aa)
    } else if (i === 4) {
      wide = !!cloakObj && cloakKind(cloakObj, opts) > 0;
    } else if (i === 5) {
      if (opts.cloakHidden) continue;
      wide = !bodyObj;
    } else if (i === 7 && bodyObj?.armsSkin) continue; // body armour with a classic arms skin covers them (0x4246c6)
    // 0x4247f6
    if (!armour) continue; // col 28 = 0: no equipment (0x424819)
    if (wear.noArmor && !o.cloakStyle) continue; // col 61 'No Armor': cloaks only (0x424830)
    if (armour === 2) continue; // 0x42493c
    if (wear.noArmor && v[BODY] >= 1 && v[BODY] <= 5) v[BODY] += 6; // 0x42494b: Body# -> Body#b
    const w = wide ? 6 : 0;
    switch (o.body | 0) { // col 14 'Body #' (+0x19)
      case 1: if (f.saracen) { v[BODY] = 2 + w; v[ARMS] = 2; } else { v[BODY] = 1 + w; v[ARMS] = 1; } break;
      case 2: v[BODY] = 2 + w; v[ARMS] = 2; break;
      case 3: v[BODY] = 3 + w; v[ARMS] = 3; break;
      case 4: v[BODY] = 2 + w; v[ARMS] = 4; break;
      case 5: v[BODY] = 5 + w; v[ARMS] = 2; break;
      default: break;
    }
    if (o.arms) v[ARMS] = o.arms; // col 32 'Arms #' (+0x38)
    if (o.gloves) v[GLOVES] = o.gloves; // col 33 (+0x3a)
    switch (o.lbody | 0) { // col 15 'Lbody #' (+0x1a)
      case 1: if (!f.kilt) v[LBODY] = 1; v[LEGS] = 1; v[BOOTS] = 1; break;
      case 2: if (!f.kilt) v[LBODY] = 2; v[LEGS] = 1; v[BOOTS] = 1; break;
      case 3: v[LBODY] = 3; v[LEGS] = NONE; v[BOOTS] = 2; break; // a robe
      default: break;
    }
    if (o.legs) v[LEGS] = o.legs; // col 34 (+0x3c)
    if (o.boots) v[BOOTS] = o.boots; // col 35 (+0x3e)
    const kind = cloakKind(o, opts); // this item's col 16 'Cloak #' (0x4245fd)
    if (kind === 1) v[CLOAK] = 1;
    else if (kind === 2) { v[HEAD] = geom === 1 ? 0x14 : geom === 2 ? 0x20 : 5; v[CLOAK] = 2; } // hood up: Head(A|B)5
    else if (kind === 3) v[CLOAK] = 3;
    if (o.cloakStyle && wide) v[BODY] = !f.saracen && !f.norse ? 7 : 8; // 0x424b66
    let head = o.head | 0; // col 13 'Head #' (+0x18)
    if (opts.helmHidden || kind === 1) head = 0;
    if (head) v[HEAD] = head + (geom === 1 ? 0xf : geom === 2 ? 0x1b : 0);
    if (figure?.female && o.fem) { // col 22 'Fem' (+0x94): cols 37-42 (+0x58..)
      if (o.fem.body) v[BODY] = o.fem.body + w;
      if (o.fem.gloves) v[GLOVES] = o.fem.gloves;
      if (o.fem.lbody) v[LBODY] = o.fem.lbody;
      if (o.fem.arms) v[ARMS] = o.fem.arms;
      if (o.fem.legs) v[LEGS] = o.fem.legs;
      if (o.fem.boots) v[BOOTS] = o.fem.boots;
    }
  }
  return v;
}

// 0x41b660: the value the equipment handler keeps for a worn item (index = slotIndexOf). Body armour whose
// classic "Lbody #" (objects.csv col 15) is 3, the robes, gets 7; arms and legs always 1; the rest the item's
// extension byte from the server.
export function slotValue(index, extension, object) {
  if (index === 4) return object?.lbodyStyle === 3 ? 7 : extension;
  if (index === 6 || index === 7) return 1;
  return extension;
}

// 0x4245fd: the cloak part's value. Nothing while the cloak is hidden (+0xd90); a classic "Cloak #" (col 16) of 0
// or 3 as it is, otherwise 1 with the hood down and 2 with it up (+0xdf2).
export function cloakKind(object, { hoodUp = false, cloakHidden = false } = {}) {
  if (!object || cloakHidden) return 0;
  const c = object.cloakStyle | 0;
  if (c === 0 || c === 3) return c;
  return hoodUp ? 2 : 1;
}

// Whether the worn cloak's hood is raised (0x4245fd gives 2). game1127 then equips no helmet at all: the equip
// loops 0x422cb0 (worn figures) and 0x450c60 (inventory doll / character preview) skip slot 0 under a raised hood,
// so neither its model (rig.js helmModelFor) nor its head value (dressCuts, classicPartValues) is drawn.
export function hoodRaised(items = [], opts = {}) {
  const cloak = items.find((it) => it?.object && slotIndexOf(it.slot) === 5)?.object;
  return cloakKind(cloak, opts) === 2;
}

// A fig3 hair NIF's morph targets say what they are for in the hair shape's "UserPropBuffer" NiStringExtraData:
// lines "HM<k>=<channel>" (morph target k of its NiGeomMorpherController's relative NiMorphData). A positive channel
// follows a face morph (not drawn here); -1 is the raised hood, -2..-5 a helmet's 'Cata Helm Hair' type. E.g.
// bri_f_hair01 "HM1=-1 HM2=-2 HM3=-3". Returns [{ morph, channel }].
export function parseHairMorphs(text) {
  const out = [];
  for (const m of String(text ?? '').matchAll(/HM(\d+)\s*=\s*(-?\d+)/gi)) out.push({ morph: Number(m[1]), channel: Number(m[2]) });
  return out;
}

// The weights game1127 puts on a fig3 figure's hair morph channels (0x473244, the hair half 0x47356b-0x473661; the
// doll/preview twin 0x4736af is the same): nothing for a "Cat No Helm" figure (monsters col 87, +0x19c). Otherwise
// - -1 (hood) at 1 while the hood is raised;
// - the helmet (slot 0, unless hidden +0xdb4): its model for the figure (items.csv id: objects col 2, or the "Cata
//   Helm Choice" model, as helmModelFor) carries items.csv col 23 'Cata Helm Hair' type t (+0x8c, 0x45da19) and
//   col 24 'Cata % Helm Hair' (+0x90, 0x45da3c; weight w = % / 100, 0 -> 1). Without a raised hood channel -2 takes
//   w when t is 2 (or t is 0 and the object's 'Head #' col 13 is 2), -3 when t is 3 (or 0 and Head # is not 2);
//   -4 / -5 take w when t is 4 / 5, hood or not. Type 1 morphs nothing.
// This is how helmets and hoods keep hair from showing through: the hair is squashed under them, not removed (only
// a head-swap helmet removes it, dressCuts). Returns { [channel]: weight }.
export function hairMorphChannels(fig3, items = [], opts = {}) {
  const out = {};
  if (!fig3 || fig3.noHelm) return out;
  const hood = hoodRaised(items, opts);
  if (hood) out[-1] = 1;
  const helm = items.find((it) => it?.object && slotIndexOf(it.slot) === 0)?.object;
  if (!helm || opts.helmHidden) return out;
  const choice = fig3.helmChoice | 0;
  // the helmet slot's model by 'Cata Helm Choice' (0x47353a), with or without a classic helm skin (col 12): hairHelm
  const h = helm.hairHelm?.hairs ? helm.hairHelm : helm.helm;
  if (!(h?.models?.[choice] > 0)) return out;
  const [type = 0, pct = 0] = h.hairs?.[choice] ?? [];
  const w = pct > 0 ? pct * 0.01 : 1;
  const head2 = (helm.head | 0) === 2;
  if (!hood && (type === 2 || (type === 0 && head2))) out[-2] = w;
  if (!hood && (type === 3 || (type === 0 && !head2))) out[-3] = w;
  if (type === 4) out[-4] = w;
  if (type === 5) out[-5] = w;
  return out;
}

// The weight of each morph target of a hair NIF (`morphs` from parseHairMorphs) for `channels`
// (hairMorphChannels). 0x46f946 sets a target's weight, so a target listed twice takes the last one that applies.
export function hairMorphWeights(morphs, channels) {
  const out = new Map();
  for (const { morph, channel } of morphs) if (channel !== 0 && channels[channel] > 0.0001) out.set(morph, channels[channel]);
  return out;
}

// ---- Face morphs (game1127 0x473244, the head half up to 0x4734cb; called by 0x426d6a, the pregame loop 0x402516,
// the doll 0x45062f and the emote expiry in 0x430c..). The head NIF's NiGeomMorpherController ('Head1' node, relative
// NiMorphData) takes 12 channels: target k gets channel k's weight (0x46f8e9 -> vtable +0x70 = 0x6e0d20, which adds
// weight x target k to the saved base vertices; positions only). Its 'FM<k>=<n>' UserPropBuffer lines are not read
// by the client. A hair's positive 'HM<k>=<n>' lines take channel n the same way (0x473661).
// Each look value is a pair of channels, low / high (0x473179): value x in 0..100 (a slider 0-8 x 12.5, 0x47322a)
// gives low 1 - x / 50 below 50, high (x - 50) / 50 above it (0x47312e), nothing at 50 (slider 4).
//   morphs[0] +0xdd0: 4 / 3   morphs[1] +0xdd4: 2 / 1   morphs[2] +0xdd8: 6 / 5   morphs[3] +0xddc: 8 / 7
//   mood +0xde0: 11 / 12 (only while no expression, +0x11c = 4)   expression +0x11c: 10 / 9
// The minotaur figures (monnifs 0x35f, 0x363, 0x364) take morphs[0] on channel 4 alone, as 1 - x / 100.
// EmoteAnimation 0xF9 emotes that set a creature's expression [obj+0x11c] (0x413949, fig3 and type-2 figures, with or
// without an emotes.csv row) for 4000 ms (+0x40, counted down by 0x430c.. which then puts back 4).
// eEmote 0x2f Smile -> 0 (channel 10), 0x30 Angry -> 8 (channel 9): the expression pair is look pair 0 with 0x473179's
// flag 1 (raw 0x4732c1..0x4732d1: eax = 0, push 1 -> esi 10 / edi 9 at 0x4731cd).
export const EXPRESSION_EMOTES = new Map([[0x2f, 0], [0x30, 8]]);
export const EXPRESSION_SECONDS = 4;
// The Facial Morphs option / '/showmorphs' ([0x104b3e4]: 0 all, 1 self, 2 none; 0x44c508, options combo 1022).
export const faceMorphPrefs = { mode: 0 };
const FACE_PAIRS = [[4, 3], [2, 1], [6, 5], [8, 7], [11, 12]];
const EXPRESSION_PAIR = [10, 9];
const MINOTAURS = new Set([0x35f, 0x363, 0x364]);
function setFacePair(w, [lo, hi], x, minotaur) {
  w[lo] = 0; w[hi] = 0;
  if (minotaur && lo === 4) w[4] = 1 - x * 0.01;
  else if (x < 50) w[lo] = 1 - x * 0.02;
  else if (x > 50) w[hi] = (x - 50) * 0.02;
}
// An override list value (items.csv cols 19-22 'Cata Morph Override 1-4', monnifs.csv cols 16-20 'Cata Morph Cloak
// Overide 1-5'): 0 none, 1-50 -> x 0-49, 51 and up -> x as is.
const overrideX = (v) => (v < 0x33 ? v - 1 : v);

// The 13 face channel weights ([0] unused) of a fig3 figure. `look` (npcLook / playerLook): morphs (4 sliders 0-15,
// 4 = neutral), mood (default 4), expression (+0x11c, default 4; emote 0x2f Smile -> 0, 0x30 Angry -> 8 for 4 s, 0x413949).
// `opts.neutral`: the face is drawn without the look's sliders (Facial Morphs 'None', or 'Self' on someone else:
// 0x426d6a -> the twin 0x4736af, which sets every pair to 50); helmets and hoods still apply.
// Then, as overrides of the pairs they name:
// - the helmet (unless hidden, as hairMorphChannels resolves it): items.csv cols 19-22 of its model, pairs 0-3;
// - a raised hood (0x4245fd = 2): the monnifs.csv cols 16-20 (fig3.hoodMorphs) of the creature's monsters.csv 'Cata Nif'
//   (raw 0x4733cf..0x4733e3: 0x434562(eax = [0xb77ce0 + [obj+0x17f0] x 0x1d0]) = monster +0x148), pairs 0-4.
/** @param {any} fig3 @param {any[]} [items] @param {any} [opts] @param {any} [look] */
export function faceMorphChannels(fig3, items = [], opts = {}, look = null) {
  const w = new Array(13).fill(0);
  if (!fig3) return w;
  const minotaur = MINOTAURS.has(fig3.nif | 0);
  const expression = opts.neutral ? 4 : (look?.expression ?? 4);
  const values = opts.neutral ? [4, 4, 4, 4, 4] : [...(look?.morphs ?? [4, 4, 4, 4]).slice(0, 4), look?.mood ?? 4];
  for (let i = 0; i < 5; i++) if (i !== 4 || expression === 4) setFacePair(w, FACE_PAIRS[i], (values[i] ?? 4) * 12.5, minotaur);
  setFacePair(w, EXPRESSION_PAIR, expression * 12.5, minotaur);
  const helm = !fig3.noHelm && !opts.helmHidden && items.find((it) => it?.object && slotIndexOf(it.slot) === 0)?.object;
  if (helm) {
    const choice = fig3.helmChoice | 0;
    const h = helm.hairHelm?.hairs ? helm.hairHelm : helm.helm;
    if (h?.models?.[choice] > 0) {
      const faces = (h.hairs?.[choice] ?? []).slice(2, 6);
      faces.forEach((v, i) => { if (v) setFacePair(w, FACE_PAIRS[i], overrideX(v), minotaur); });
    }
  }
  if (hoodRaised(items, opts)) (fig3.hoodMorphs ?? []).slice(0, 5).forEach((v, i) => { if (v) setFacePair(w, FACE_PAIRS[i], overrideX(v), minotaur); });
  return w;
}

// Every morph channel of a fig3 figure: the face's 1..12 (faceMorphChannels) and the hair's -1..-5
// (hairMorphChannels), as { [channel]: weight } with only the weights the client applies (> 0.0001).
/** @param {any} fig3 @param {any[]} [items] @param {any} [opts] @param {any} [look] @returns {Record<number, number>} */
export function morphChannels(fig3, items = [], opts = {}, look = null) {
  const out = { ...hairMorphChannels(fig3, items, opts) };
  faceMorphChannels(fig3, items, opts, look).forEach((v, k) => { if (k > 0 && v > 0.0001) out[k] = v; });
  return out;
}

// The weight of each morph target of a head NIF for `channels` (morphChannels): target k takes channel k, for the
// targets the NIF has (0x6e0d20 refuses k >= count). Returns Map target -> weight.
export function headMorphWeights(count, channels) {
  const out = new Map();
  for (let k = 1; k < Math.min(count, 13); k++) if (channels[k] > 0.0001) out.set(k, channels[k]);
  return out;
}

// The cut values of a dressed figure. `items`: [{ slot, extension, object }] where object is the `cata` record of
// the server's object appearance (fig3.ts Fig3Object). `opts`: hoodUp, cloakHidden, helmHidden, hairStyle.
export function dressCuts(fig3, items = [], opts = {}) {
  const cuts = defaultCuts(fig3, opts);
  const bySlot = new Map();
  for (const it of items) if (it?.object) bySlot.set(slotIndexOf(it.slot), it);
  const cloak = cloakKind(bySlot.get(5)?.object, opts);
  // the body armour's value (+0xc0, slot 4 of the values at +0xb0), which 0x424633 hands every item when it is 7 or 8
  const body = bySlot.get(4);
  const bodyValue = body ? slotValue(4, body.extension | 0, body.object) : 0;
  // 0x424633 walks the slots in order; what it skips:
  for (const index of [...bySlot.keys()].sort((a, b) => a - b)) {
    const it = bySlot.get(index);
    let value = slotValue(index, it.extension | 0, it.object);
    if (index === 7 && bySlot.get(4)?.object?.armsSkin) continue; // body armour with classic arms (col 6) covers them (0x4246c6)
    if (index === 0) { // the helmet (0x424764)
      if (opts.helmHidden) continue; // +0xdb4
      if (fig3.noHelm && !it.object.noArmorHelm) continue; // monsters col 87 vs objects col 97 (0x424770)
      if (cloak === 2) continue; // under a raised hood (0x4247a1)
      if (it.object.headSwap && !fig3.keepsHead) { // 0x4247aa: the head becomes full helm cut Head# + 1
        cuts[8] = NONE;
        value = (it.object.head | 0) + 0x10;
      }
    }
    applyValue(cuts, index, value, cloak);
    bodyCover(cuts, bodyValue);
  }
  return cuts;
}

// 0x4248ee-0x424931: after each item, a body value of 7 (a robe) leaves the arms, lbody and legs off and sets boots
// and gloves to cut 3; 8 leaves the arms and lbody off and sets gloves to 3. Without it the bare arms poke through
// a robe's sleeves.
function bodyCover(cuts, bodyValue) {
  if (bodyValue === 7) {
    cuts[4] = 3; cuts[6] = 3; cuts[3] = NONE;
    cuts[5] = NONE; cuts[2] = NONE;
  } else if (bodyValue === 8) {
    cuts[6] = 3;
    cuts[5] = NONE; cuts[2] = NONE;
  }
}

// 0x424881-0x4248e8: where each slot's value goes (a value of 0 counts as 1).
function applyValue(cuts, index, value, cloak) {
  const v = value || 1;
  switch (index) {
    case 0: cuts[0] = v; break;
    case 1: cuts[6] = v; break;
    case 2: cuts[4] = v; break;
    case 4: cuts[1] = v; cuts[2] = v; break;
    case 5: cuts[7] = cloak; break;
    case 6: cuts[3] = v; break;
    case 7: cuts[5] = v; break;
    default: break;
  }
}

// The part loader 0x475e25 (loop 0x475efe-0x476406): each part's value picks fig3map cut value - 1 (values 1-24);
// a head value of 16-27 instead picks full helm (part 9) cut value - 15. Parts without a mesh for the cut are left
// out. Returns [{ part, slot, cut, file, doubleSided }] where `part` is the fig3map part used.
export function partMeshes(fig3, cuts) {
  const out = [];
  for (let part = 0; part < PART_NAMES.length; part++) {
    let p = part, cut = cuts[part] | 0;
    if (part === 0 && cut >= 0x10 && cut <= 0x1b) { p = 9; cut -= 0xf; }
    if (cut < 1 || cut >= 0x19) continue;
    const mesh = fig3.parts?.[p]?.[cut - 1];
    if (!mesh) continue;
    out.push({ part: p, slot: PART_NAMES[p], cut, file: mesh.file, doubleSided: !!mesh.doubleSided });
  }
  return out;
}

// The skin of each part: a worn item's Catacombs skin where it has one (0x425dbe; the swapped-in helmet takes the
// item's classic helm skin), else the monster row's CatSkin column.
const ITEM_SKIN = { 0: 'helm', 1: 'gloves', 2: 'boots', 4: 'body', 5: 'cloak', 6: 'legs', 7: 'arms' };
// The slots a worn item paints with its own skin (and colour) instead of the creature's.
export function itemSkinSlots(items = []) {
  const out = new Set();
  for (const it of items) {
    const name = ITEM_SKIN[slotIndexOf(it?.slot)];
    if (name && it.object?.skins?.[name]) out.add(name);
  }
  return out;
}
// The mskins texture a worn item's skin is really drawn with (server fig3.ts Fig3Object.bases: a pskins row with
// "Material BaseTex" goes through the tint material, 0x49b21b -> 0x49a365 type 2), by slot name.
export function itemSkinBases(items = []) {
  const out = {};
  for (const it of items) {
    const name = ITEM_SKIN[slotIndexOf(it?.slot)];
    const base = name && it.object?.skins?.[name] && it.object?.bases?.[name];
    if (base) out[name] = base;
  }
  return out;
}
export function partSkins(fig3, items = []) {
  const skins = { ...(fig3?.skins ?? {}) };
  for (const it of items) {
    const name = ITEM_SKIN[slotIndexOf(it?.slot)];
    const skin = name && it.object?.skins?.[name];
    if (skin) skins[name] = skin;
  }
  return skins;
}

// A creature's own look: game1127's NPCCreate handler (0x414159) derives it at 0x414582 from the object id when the
// packet's flags2 has 0x40 (0x41407c), else from the creature's name (0x413f48). Each value is a character of the
// name (index k % length) modulo a range. Fields, by the creature offsets they fill:
//   morphs   +0xdd0..+0xddc   head morph weights 1-7
//   skin     +0x44            fig3skincolormap.csv column (0x4752c6), the skin tint
//   hairColour +0x1782        fig3haircolormap.csv colour 0-15 (0x47530c)
//   hairStyle  +0x1846        hair style 0-3; 0 becomes 1 (0x42448e), which is also the hair cut
//   face     +0x19d8          fig3facemap.csv column 0-5 (0x4752a3), the head skin
//   eyes     +0xa8            fig3eyecolormap.csv column (0x4752e9)
//   decal    +0x18c4          fig3decalmap.csv column (0x475387)
// Mounts (+0x118, monsters col 97) keep only the morphs.
export function npcLook({ name = '', oid = 0, byOid = false } = {}) {
  if (byOid) {
    const id = oid >>> 0, m48 = id % 48;
    return {
      morphs: [(id % 7) + 1, ((id & 0xf) % 7) + 1, ((id & 0x1f) % 7) + 1, (m48 % 7) + 1],
      skin: id & 7, hairColour: id & 0xf, hairStyle: id & 3, face: m48 % 6, eyes: id & 7, decal: (id % 80) & 0xf,
    };
  }
  const s = Array.from(String(name), (ch) => ch.charCodeAt(0) & 0xff);
  const n = s.length;
  if (!n) return { morphs: [4, 4, 4, 4], skin: 0, hairColour: 0, hairStyle: 0, face: 0, eyes: 0, decal: 0 };
  const at = (k, m) => s[k % n] % m;
  return {
    morphs: [at(7, 7) + 1, at(13, 7) + 1, at(2, 7) + 1, at(9, 7) + 1],
    skin: at(8, 8), hairColour: at(12, 16), hairStyle: at(5, 4), face: at(6, 6), eyes: at(10, 8), decal: at(14, 16),
  };
}

// The hair skin and tint and the head skin a look gives (the creature appearance code 0x417841: hair = haircolormap
// (figure, style, colour) skin S tinted by fig3tints T; head = facemap skin). Missing entries leave the monster's own.
export function lookSkins(fig3, look) {
  if (!look) return {};
  const style = look.hairStyle || 1;
  const hair = fig3?.hair?.[style]?.[look.hairColour];
  const head = fig3?.faces?.[look.face];
  return { hair: hair?.skin, hairTint: hair?.tint, head: head ?? undefined, hairStyle: style };
}

// A player's look comes from its PlayerCreate packet instead (handler 0x423816, 0x423b91-0x423c5f): the seven face
// bytes after the flags (game-net parsePlayerCreate `face`), high nibble / low nibble:
//   0: morphs +0xdd0 / +0xdd4   1: morphs +0xdd8 / +0xddc   2: mood +0xde0 (0 -> 4, 1-4 -> n - 1) / -
//   3: eyes +0xa8 / skin +0x44  4: hair colour +0x1782 (the whole byte)   5: face +0x19d8 / decal +0x18c4
//   6: hair style +0x1846 / +0x1762
// Flag 0x40 (vampiir) sets +0x1756, which swaps in the monster row's vampiir skin and eye tints (0x417967, 0x417a2b).
export function playerLook(face = [], flags = 0) {
  const b = (i) => (face[i] ?? 0) & 0xff;
  return {
    morphs: [b(0) >> 4, b(0) & 15, b(1) >> 4, b(1) & 15],
    mood: b(2) >> 4 === 0 ? 4 : b(2) >> 4 < 5 ? (b(2) >> 4) - 1 : b(2) >> 4,
    skin: b(3) & 15, eyes: b(3) >> 4, hairColour: b(4), hairStyle: b(6) >> 4, face: b(5) >> 4, decal: b(5) & 15,
    ...(flags & 0x40 ? { vampiir: true } : {}),
  };
}

// How the look shades the figure (game1127 0x417841, fig3 branch 0x417956-0x417b74; each part's record is filled by
// 0x425e96 and drawn by 0x4260f0 -> 0x425edc -> 0x481c31 -> 0x48114f):
// - skin colour (0x417967): a vampiir takes monsters col 92 (else 0x00004d); else col 90 when set, else
//   fig3skincolormap (figure, look.skin) -> fig3tints. It goes on the head (part 0, record colour +0x14) and on the
//   bare arms, gloves and legs of a monster row with cols 78-80 set (0x4179b3 -> 0x4177c3); worn items repaint those
//   parts with their own record (0x421f51 -> 0x425e96), so only parts showing the monster's own skin take it.
// - eyes (0x999440 = 1, so 0x417a23): the eye skin (vampiir col 93, else col 89, else fig3eyecolormap) is the head's
//   dark map (record +0xc -> layer 1 -> 0x481d39; skins.csv MULTI 2).
// - decal: fig3decalmap (figure, look.decal), the head's decal map (record +4, MULTI 1).
// - hair: fig3haircolormap S (skin), T (fig3tints colour), M (decal skin).
// A skin with "Material BaseMap" gets a tint material (0x49b21b) drawn by the part's class (0x4ab80d by the kind
// 0x425edc passes: head 2 -> MaterialHead, hair 1 -> MaterialHair, the rest MaterialBody), on its mskins texture:
//   head ps_HeadMaterialShader1x (0x92f998) / ps_HeadMaterialDecalShader1x (0x92f120), every map on texcoord 0:
//     rgb = sat(2 decal x eye x lerp(t, t x tint, sat(0.5 - t.a))) x light   (no decal: without the 2 decal)
//   hair ps_HairMaterialShader1x (0x9301d0) / ...Decal (0x92fdc0) and body ps_MaterialShader1x (0x930970):
//     rgb = lerp(lerp(t x tint, t, sat(dot(t, selector))), decal, decal.a) x light
// so the head's tint keeps sat(0.5 + t.a) of the texel (`tintBias` 0.5 on an alpha selector). Without BaseMap the
// part's material colour is the tint (0x481294): the whole texel takes it (selector 0).
// - 'Pale' (0x473ac8 -> 0x481f61 -> tint material +0xe8, read by the shader pick 0x4a9cba): skin mode = a vampiir's
//   monsters col 91 (0 -> 1), anyone else's col 88; mode 1 switches the head and the tinted bare arms / gloves / legs
//   (the same parts as the skin colour; the boots' flag +0x180 is never loaded) to ps_HeadMaterial[Decal]PaleShader1x
//   (0x92f798 / 0x92eee0) and ps_MaterialPaleShader1x (0x9307a8), when the part has a tint material (BaseMap skin):
//     rgb = (t.g x tint + sat(1.5 t.g)) [x eye] [x 2 decal, sat] x light   (figure-shading.js paleShade)
//   Hair has no Pale variant.
// `skins`: the part skins drawn (by slot), `itemSlots`: the slots a worn item paints. Colours are 0..255 RGB.
export function lookShading(fig3, look, skins = {}, itemSlots = new Set()) {
  const out = { tints: {}, tintMasks: {}, tintBias: {}, pale: {}, eye: null, decal: null, hairDecal: null };
  if (!fig3 || !look) return out;
  const material = (name) => (name ? fig3.materials?.[name.toLowerCase()] : undefined);
  // the tint material's selector, or none (whole texel) for a skin without one
  const maskOf = (name) => (material(name)?.base ? material(name).mask : [0, 0, 0, 0]);
  const colour = look.vampiir ? fig3.vampiir?.skin ?? [0, 0, 0x4d] : fig3.skinTintOverride ?? fig3.skinTints?.[look.skin] ?? null;
  const own = (slot) => skins[slot] && !itemSlots.has(slot);
  if (colour && own('head')) {
    out.tints.head = colour;
    if (material(skins.head)?.base) { out.tintMasks.head = [0, 0, 0, 1]; out.tintBias.head = 0.5; } else out.tintMasks.head = [0, 0, 0, 0];
  }
  if (colour) {
    for (const slot of fig3.tintParts ?? []) {
      if (!own(slot)) continue;
      out.tints[slot] = colour;
      out.tintMasks[slot] = maskOf(skins[slot]);
    }
  }
  const skinMode = look.vampiir ? fig3.vampiirSkinMode || 1 : fig3.skinMode ?? 0;
  if (skinMode === 1) for (const slot of ['head', ...(fig3.tintParts ?? [])]) if (out.tints[slot] && material(skins[slot])?.base) out.pale[slot] = true;
  if (own('head')) {
    out.eye = (look.vampiir && fig3.vampiir?.eye) || fig3.eyeOverride || fig3.eyes?.[look.eyes] || null;
    out.decal = fig3.decals?.[look.decal] || null;
  }
  const hair = fig3.hair?.[look.hairStyle || 1]?.[look.hairColour];
  if (hair && skins.hair === hair.skin) {
    out.tints.hair = hair.tint;
    out.tintMasks.hair = maskOf(hair.skin);
    out.hairDecal = hair.decal ?? null;
  }
  return out;
}

// Combined body parts (user.dat CombineBodyParts, default on, with pixel shader 1.4: 0x45be0b sets 0x104c218). The fig3
// assembly 0x475e25 (0x476456-0x476783) merges three part pairs into ONE shape each, when both parts are present:
// legs + boots, arms + gloves, hair + body (0x45b189 -> 0x45b413 -> 0x45b4f0 with its last argument 1). The merged
// shape gets a NEW vertex colour array (0x45b4f0 ~0x45b6a0): every vertex of the first part (1, 0, 0, 0), every vertex
// of the second (0, 1, 0, 1); the parts' authored colours are dropped. So its green says which part a vertex came
// from, exactly. Its material: 0x4260f0 hands the first part's record a second skin, the partner's record (legs ->
// boots +0xcb0, arms -> gloves +0xd48 unless vampiir +0x1756, hair -> body +0xccc; colour 1 = that record +0x14), and
// 0x425edc picks the class kind (0x4ab80d; 'colours' = the merged array):
//   legs / arms with the partner skin: 5 -> MaterialBodyBody (ps_MaterialBodyBodySimple 0x930d98: two tinted layers,
//     both on texcoord 0, lerp by v1.y = green, alpha 1; no Pale, no decal variant)
//   hair with the body skin: 6 -> MaterialHairBody (alpha test > 0x80, hair decal on layer 0), or 7 -> MaterialBodyBody
//     for monnifs 0x35f / 0x363 / 0x364 / 0x36d (0x426d47 = fig3.keepsHead)
//   hair alone: 1 -> MaterialHair, or 8 -> MaterialBody (ps_MaterialShader1x: no alpha test, no decal) for those monnifs
// Each layer is the same combine as the part's own MaterialBody / MaterialHair tint (figure-shading.js hairBodyShade:
// layer 0 = the first skin x colour 0 by selector 0, layer 1 = the second x colour 1 by selector 1), and green is 0 or
// 1 per sub-part, so drawing the two parts apart with their own tints is the same picture, EXCEPT: the merged parts lose
// the Pale programs (no BodyBody / HairBody Pale variant) and draw opaque. Needs both skins with a tint material
// (0x49b21b loads slot 4 only for a 'Material BaseMap' skin; without slot 0's the class is never set, 0x481202).
// `based[slot]`: the part's skin has a tint material. Returns per slot: { cls, merged } (cls 'none' | 'body' | 'hair' |
// 'bodyBody' | 'hairBody'; merged: drawn as layer 1 of its partner's shape).
// The merge-disable flags: 0x475e25's third argument (from 0x4755e3, whose callers 0x470718 / 0x470921 pass their
// 5th / 6th): bit 1 keeps legs + boots apart (0x476456), bit 0 arms + gloves (0x476564), bit 2 hair + body (0x47666c).
// Every caller passes the vampiir flag (+0x1756) as 0 / 1 or 0: 0x45062f (setne [obj+0x1756]), 0x416cbd (0x5ae886 =
// [obj+0x1756]), 0x422a61 (bVar13 = [obj+0x1756] != 0), 0x4030df (0). So only bit 0 is ever set: a vampiir's arms and
// gloves stay two shapes, and 0x4260f0 gives the arms no gloves skin (param 5 with +0x1756 set). Each is then drawn
// alone: 0x425edc kind 0 (vampiir: the else branch, neither 'iVar6' 8 nor 7) -> 0x4ab80d default MaterialBody.
export const COMBINED_PAIRS = [['legs', 'boots', 2], ['arms', 'gloves', 1], ['hair', 'body', 4]];
export const combineFlags = ({ vampiir = false } = {}) => (vampiir ? 1 : 0);
export function partClasses(fig3, skins = {}, based = {}, { vampiir = false } = {}) {
  const out = {};
  const flags = combineFlags({ vampiir });
  for (const [a, b, bit] of COMBINED_PAIRS) {
    if (!skins[a]) continue;
    const pair = !!skins[b] && !(flags & bit);
    const combined = pair && !!based[a] && !!based[b];
    // no tint material on the first skin: 0x49b21b fails, no class is set (0x481202, the NIF's own material)
    const cls = !based[a] ? 'none' : a === 'hair' ? (fig3?.keepsHead ? (combined ? 'bodyBody' : 'body') : combined ? 'hairBody' : 'hair') : combined ? 'bodyBody' : 'body';
    out[a] = { cls, merged: false };
    if (combined) out[b] = { cls, merged: true };
  }
  return out;
}
