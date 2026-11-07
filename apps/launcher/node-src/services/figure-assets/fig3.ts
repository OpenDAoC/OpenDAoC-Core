// Catacombs ("fig3") figures: the modular humanoids game1127 builds from a skeleton and one mesh per body part.
//
//   monsters.csv col 67 "Cata Nif" -> monnifs.csv row (game1127 0x45821f stores it at monster +0x148).
//     The client draws that row instead of the classic NIF (col 2) whenever fig3 is on (0x434599).
//   monnifs.csv col 2 NIF name ("bri_m"), col 12 Figure Version (3 = fig3, monnifs +0x60, read by 0x43465a),
//     col 13 Cata Index = fig3map figure (+0x64), col 15 Skeleton Archive (+0x70).
//     The skeleton is figures/fig3/sfig%03d.mpk : %s_skeleton.nif (format strings 0x942f34 / 0x942f5c, 0x4757d5).
//   fig3map.csv (loader 0x458d7b, parser 0x474ace): figure x part x cut 1..25 -> fig3parts id, a table of
//     25 ints per (figure * 16 + part) at 0xeecc48, read by 0x47524b.
//   fig3parts.csv: id -> part file (col 2), archive figures/fig3/fig%03d.mpk (col 5, '%s/fig3/fig%03d.mpk' at 0x4747ed),
//     double sided (col 6).
//   monsters.csv cols 68-76 CatSkin (body, lbody, head, arms, gloves, legs, boots, cloak, hair): skins.csv ids
//     (monster +0x14c..+0x16c; the per-part getter is 0x425c02).
// Parts, in fig3map's numbering: 0 head, 1 body, 2 lbody, 3 legs, 4 boots, 5 arms, 6 gloves, 7 cloak, 8 hair,
// 9 full helm. Which cut of each part a creature shows is worked out in src/features/game/fig3.js.

export const FIG3_PARTS = ['head', 'body', 'lbody', 'legs', 'boots', 'arms', 'gloves', 'cloak', 'hair', 'helm'] as const
export type Fig3Slot = (typeof FIG3_PARTS)[number]

// A part file: "<archive>/<entry>" under figures/fig3, e.g. "fig003/body07_bc_m.nif".
export type Fig3Part = { file: string; doubleSided: boolean }

export type Fig3Figure = {
  figure: number
  nif: number
  name: string
  skeleton: string
  // [part][cut - 1]: the mesh of each cut, null where fig3map has none (or the file is not shipped).
  parts: (Fig3Part | null)[][]
  // CatSkin textures of the monster row, by part (the cloak skin is never applied: 0x425c02 returns 0 for part 7).
  skins: Partial<Record<Fig3Slot, string>>
  // monsters.csv col 87 "Cat No Helm" (+0x19c): a helmet is left off unless the object sets col 97 (0x424770).
  noHelm: boolean
  // monnifs 0x35f, 0x363, 0x364, 0x36d keep their head under a head-swap helmet (0x426d47).
  keepsHead: boolean
  // A helmet that does not swap the head is a model hung on 'Bip01 Helmet' (0x4222b8): monsters col 77 "Cata Helm
  // Choice" (+0x170) picks which of the object's Catacombs helm models (objects cols 79-90) it is, col 95 (+0x1bc) its
  // scale in % (0 = 1). See Fig3Object.helm.
  helmChoice: number
  helmScale: number
  // monnifs.csv cols 16-20 'Cata Morph Cloak Overide 1-5' (+0x74.., read by 0x473244 through 0x434562 for the
  // figure's own monnifs row): the face morph pairs a raised hood overrides (game/fig3.js faceMorphChannels).
  hoodMorphs?: number[]
  // A creature's own look (game/fig3.js npcLook) picks from these. `hair[style][colour]`: fig3haircolormap.csv
  // (loader 0x474f0b, getter 0x47530c) -> the hair skin (skins.csv) and its tint (fig3tints.csv, 0x475359) as RGB.
  // `faces[i]`: fig3facemap.csv (0x474dfd, getter 0x4752a3), the head skin of face i.
  // `decal`: the colour's 'M' column (with 0x999440 = 1, always: the loader 0x474f0b reads S, T, M per colour), a
  // skins.csv decal skin (MULTI 1) laid over the hair by ps_HairMaterialDecalShader1x: lerp(hair, decal, decal.a).
  hair: Record<number, ({ skin: string; tint: number[]; decal?: string } | null)[]>
  faces: (string | null)[]
  // The rest of the look (game1127 0x417841, see game/fig3.js lookShading):
  // `skinTints[i]`: fig3skincolormap.csv (loader 0x474e.., getter 0x4752c6, table 0xee8dc8) -> fig3tints RGB, the
  // skin colour of look.skin i (0-7); null where the figure has no row (the DLL would then read tint 0).
  skinTints: (number[] | null)[]
  // `eyes[i]`: fig3eyecolormap.csv (getter 0x4752e9, table 0xee6e88), the eye skin (skins.csv, MULTI 2 = a dark map)
  // of look.eyes i (0-7). `decals[i]`: fig3decalmap.csv (getter 0x475387, table 0xc96228), the face decal skin
  // (MULTI 1) of look.decal i (0-15); column 1 is 0 (none) wherever a figure has decals.
  eyes: (string | null)[]
  decals: (string | null)[]
  // monsters.csv cols 78-80 "Cata Tint Arms / hands / Legs" (+0x174..+0x17c): those bare parts take the skin colour
  // (0x4179b3 -> 0x4177c3 parts 5, 6, 3; the boots' flag +0x180 is not loaded from the table).
  tintParts: Fig3Slot[]
  // col 90 "Cata Skin Tint Override" (+0x1a8, a fig3tints id) replaces the skin colour; col 89 "Cata Eye Tint
  // Override" (+0x1a4, a skins.csv id) the eye skin; cols 92/93 "Vampiir Skin Tint / Eye Tint" (+0x1b0/+0x1b4) are
  // used for a vampiir (PlayerCreate flag 0x40 -> +0x1756; without col 92 the colour is 0x00004d).
  skinTintOverride?: number[]
  eyeOverride?: string
  vampiir?: { skin?: number[]; eye?: string }
  // col 88 "Cata Skinmode Override" (+0x1a0) and col 91 "Vampiir" skin mode (+0x1ac, 0 = 1): mode 1 draws the head and
  // the tinted bare parts with the 'Pale' shaders (game1127 0x473ac8: a vampiir takes col 91 else 1, anyone else col
  // 88 -> 0x481f61 -> tint material +0xe8; see game/fig3.js lookShading). Only the six Tutorial Vampiir rows set 91.
  skinMode: number
  vampiirSkinMode: number
  // Per skins.csv skin name (lower case) used by the figure: its tint material. A skin with "Material BaseMap"
  // (skins.csv col 8) is drawn with that mskins.csv texture (0x49b21b -> 0x49a365 type 2 = the mskins table,
  // 0x2242028), "mskinNNN/<name>", which carries the tint mask in its alpha (Bri_m_Head01: skins/ DXT1 without
  // alpha, Mskins/mskin001 DXT5 with it); `mask` is its tintSelector (col 9 Tint Chan).
  materials: Record<string, { base?: string; mask: [number, number, number, number] }>
}

export type Fig3Tables = {
  nifs: Map<number, string[]>
  fig3map: Map<string, string[]>
  fig3parts: Map<number, string[]>
  // optional so a caller without them still gets the meshes
  fig3hair?: string[][] // fig3haircolormap.csv rows
  fig3faces?: Map<number, string[]> // fig3facemap.csv by figure
  fig3tints?: Map<number, string[]> // fig3tints.csv by id
  fig3skin?: Map<number, string[]> // fig3skincolormap.csv by figure
  fig3eyes?: Map<number, string[]> // fig3eyecolormap.csv by figure
  fig3decals?: Map<number, string[]> // fig3decalmap.csv by figure
}

// A skins.csv row's tint material (see Fig3Figure.materials): `base` the mskins texture, archive-qualified.
export type SkinMaterial = { name: string; base?: string; mask: [number, number, number, number] }

// How a figure skin takes its item's colour (game1127). The skin loader 0x49a3f2 reads, for pskins.csv cols 6-8
// (skins.csv cols 8-10) "Material BaseTex", "Tint Chan", "Pass Alpha": BaseTex (an mskins/skins id of the same
// texture) is kept at +0x50 and its being set at +0x4e; Tint Chan's first letter r/g/b/a/n -> 0/1/2/3/4, anything
// else (every pskins row leaves it blank) -> 0 (red); Pass Alpha nonzero -> byte +0x58.
// A skin with BaseTex gets a tint material (0x49b21b; class vtable 0x945c28, channel +0xf0, colours +0xe0/+0xe4,
// pass alpha +0xf8) drawn by MaterialBody's ps_MaterialShader1x (0x930970). Its constants (0x4a9d6d, c0..c2):
//   c0 tintColor1 = item RGB / 255; c1 tintMaskSelector = 0.125 (0x9674f4 / 0x3e000000) on the r, g or b channel,
//   1.0 on a, nothing for n; c2.w tweakValues = pass alpha (0/1).
//   mask = sat(dot(texel.rgb, c1.rgb) + texel.a * c1.a); rgb = lerp(texel * tint, texel, mask) * vertex light;
//   alpha = sat(texel.a - c2.w + 1).
// A skin without BaseTex (e.g. Cat_cloak.dds, pskins 4972) gets no tint material: 0x481294 sets the part's
// NiMaterialProperty ambient = diffuse = item colour, emissive = 0.12 x it, and the skinned-figure programs
// (vs_SkinBody / vs_SkinCloak, $tintColor c11) multiply the light by it: the whole texture is coloured, which is
// the selector [0, 0, 0, 0].
export type TintSkin = { baseTex?: number; tintChan?: string; passAlpha?: number }
export function tintSelector(s: TintSkin | undefined): [number, number, number, number] {
  if (!s?.baseTex) return [0, 0, 0, 0]
  switch ((s.tintChan ?? '').trim().charAt(0)) {
    case 'g': return [0, 0.125, 0, 0]
    case 'b': return [0, 0, 0.125, 0]
    case 'a': return [0, 0, 0, 1]
    case 'n': return [0, 0, 0, 0]
    default: return [0.125, 0, 0, 0] // 'r' and blank
  }
}

const pad3 = (n: number) => String(n).padStart(3, '0')
export const fig3MapKey = (figure: number, part: number) => `${figure}:${part}`

// fig3map rows by figure and part (columns: figure, part, desc, cut 1..25).
export function indexFig3Map(rows: string[][]) {
  return new Map(rows.filter((c) => c.length > 3).map((c) => [fig3MapKey(Number(c[0]), Number(c[1])), c]))
}

const KEEPS_HEAD = new Set([0x35f, 0x363, 0x364, 0x36d])

// The fig3 figure of a monsters.csv row, or null when it has none. `exists(file)` says whether a part or
// skeleton file is shipped ("<archive>/<entry>"); `skinName` resolves a skins.csv id.
export function fig3Figure(
  monster: string[],
  t: Fig3Tables,
  exists: (file: string) => boolean,
  skinName: (id: number) => string | undefined,
  skinMaterial: (id: number) => SkinMaterial | undefined = () => undefined,
): Fig3Figure | null {
  const nifId = Number(monster[67]) || 0
  const nif = nifId > 0 ? t.nifs.get(nifId) : undefined
  const figure = Number(nif?.[13]) || 0
  const name = nif?.[2]?.trim().toLowerCase()
  if (!nif || !figure || !name) return null
  const skeleton = `sfig${pad3(Number(nif[15]) || 0)}/${name}_skeleton.nif`
  if (!exists(skeleton)) return null
  const parts: (Fig3Part | null)[][] = []
  for (let part = 0; part < FIG3_PARTS.length; part++) {
    const row = t.fig3map.get(fig3MapKey(figure, part))
    const cuts: (Fig3Part | null)[] = []
    for (let cut = 0; cut < 25; cut++) {
      const p = t.fig3parts.get(Number(row?.[3 + cut]) || 0)
      const fileName = p?.[2]?.trim()
      const file = fileName ? `fig${pad3(Number(p![5]) || 0)}/${fileName.toLowerCase()}.nif` : ''
      cuts.push(file && exists(file) ? { file, doubleSided: p![6]?.trim() === '1' } : null)
    }
    while (cuts.length && !cuts[cuts.length - 1]) cuts.pop()
    parts.push(cuts)
  }
  // The body is the one part every humanoid shows; without it there is nothing to build.
  if (!parts[1].some(Boolean)) return null
  const skin = (col: number) => skinName(Number(monster[col]) || 0)
  const tint = (id: number) => {
    const c = t.fig3tints?.get(id)
    const rgb = [Number(c?.[2]), Number(c?.[3]), Number(c?.[4])]
    return rgb.every((v) => Number.isFinite(v)) ? rgb : [255, 255, 255]
  }
  const materials: Fig3Figure['materials'] = {}
  const used = (id: number) => {
    const m = id > 0 ? skinMaterial(id) : undefined
    if (m?.name) materials[m.name.toLowerCase()] = m.base ? { base: m.base, mask: m.mask } : { mask: m.mask }
    return skinName(id)
  }
  const hair: Fig3Figure['hair'] = {}
  for (const row of t.fig3hair ?? []) {
    if (Number(row[0]) !== figure) continue
    hair[Number(row[1])] = Array.from({ length: 16 }, (_, c) => {
      const name = used(Number(row[3 + c * 3]) || 0)
      const decal = skinName(Number(row[5 + c * 3]) || 0)
      return name ? { skin: name, tint: tint(Number(row[4 + c * 3]) || 0), ...(decal ? { decal } : {}) } : null
    })
  }
  const faceRow = t.fig3faces?.get(figure)
  const faces = Array.from({ length: 8 }, (_, i) => used(Number(faceRow?.[2 + i]) || 0) ?? null)
  // fig3tints RGB of an id, undefined for none (0 or a missing row)
  const tintOf = (id: number) => (id > 0 && t.fig3tints?.has(id) ? tint(id) : undefined)
  const skinRow = t.fig3skin?.get(figure)
  const eyeRow = t.fig3eyes?.get(figure)
  const decalRow = t.fig3decals?.get(figure)
  const n = (col: number) => Number(monster[col]) || 0
  for (const col of [68, 69, 70, 71, 72, 73, 74, 76]) used(n(col))
  return {
    figure,
    nif: nifId,
    name,
    skeleton,
    parts,
    skins: { body: skin(68), lbody: skin(69), head: skin(70), arms: skin(71), gloves: skin(72), legs: skin(73), boots: skin(74), hair: skin(76) },
    noHelm: Number(monster[87]) === 1,
    keepsHead: KEEPS_HEAD.has(nifId),
    helmChoice: Number(monster[77]) || 0,
    helmScale: Number(monster[95]) || 0,
    ...([16, 17, 18, 19, 20].some((c) => Number(nif[c]) > 0) ? { hoodMorphs: [16, 17, 18, 19, 20].map((c) => Number(nif[c]) || 0) } : {}),
    hair,
    faces,
    skinTints: Array.from({ length: 8 }, (_, i) => tintOf(Number(skinRow?.[2 + i]) || 0) ?? null),
    eyes: Array.from({ length: 8 }, (_, i) => skinName(Number(eyeRow?.[2 + i]) || 0) ?? null),
    decals: Array.from({ length: 16 }, (_, i) => skinName(Number(decalRow?.[2 + i]) || 0) ?? null),
    tintParts: ([[78, 'arms'], [79, 'gloves'], [80, 'legs']] as const).filter(([col]) => n(col) === 1).map(([, slot]) => slot),
    ...(tintOf(n(90)) ? { skinTintOverride: tintOf(n(90)) } : {}),
    ...(skinName(n(89)) ? { eyeOverride: skinName(n(89)) } : {}),
    skinMode: n(88),
    vampiirSkinMode: n(91),
    ...(n(92) || n(93) ? { vampiir: { ...(tintOf(n(92)) ? { skin: tintOf(n(92)) } : {}), ...(skinName(n(93)) ? { eye: skinName(n(93)) } : {}) } } : {}),
    materials,
  }
}

// How an object (objects.csv row) dresses a fig3 figure. The cut of armour comes from the worn item, not from the
// Catacombs "Body#" columns 73-77 (loaded at 0x492b3e into +0x94..+0x9c, never read): the equipment handler
// (0x41b68d) stores 0x41b660(model, slot, extension), which looks at the classic "Lbody #" (col 15) only.
// The textures are the Catacombs skins (cols 66-72, pskins.csv ids; getter 0x425dbe, which gives the female
// body (col 67) to female figures and the classic helm skin (col 12) to a swapped-in head).
export type Fig3Object = {
  skins: { body?: string; arms?: string; gloves?: string; legs?: string; boots?: string; cloak?: string; helm?: string }
  // The texture each of those skins is actually drawn with when its pskins row has a "Material BaseTex" (col 6): the
  // tint material (0x49b21b) loads that mskins.csv id through 0x49a365(type 2), i.e. "mskinNNN/<name>" (figures.ts
  // texture()). Same-named files elsewhere can be other art: chnBoots01_01.dds in skins/skin142 is an older 256x256
  // layout whose UVs do not fit the fig3 boots (grey padding on the Skald of Midgard's boots), mskin010's is the
  // 512x256 one the client draws.
  bases?: { body?: string; arms?: string; gloves?: string; legs?: string; boots?: string; cloak?: string }
  lbodyStyle: number // col 15 "Lbody #": 3 = robe (0x41b66c)
  cloakStyle: number // col 16 "Cloak #" (0x424608)
  head: number // col 13 "Head #": a head-swap helmet shows full helm cut Head# + 1 (0x4247e1)
  headSwap: boolean // col 96 "Full Helm Head Swap" (+0xc0, 0x4247aa)
  noArmorHelm: boolean // col 97 "Ignore Cata NoArmor Helm" (+0xc2, 0x424779)
  armsSkin: boolean // col 6, the classic arms skin (+0x8): body armour with one keeps arm pieces off (0x4246d6)
  // The helmet model a fig3 figure hangs on its 'Bip01 Helmet' bone (game1127 0x4222b8 -> 0x472ac6, mount node
  // HELD): items.csv ids, [0] the object's own NIF # (col 2, +0x0), [1..12] its Catacombs helm models (cols 79-90,
  // +0xa0..), picked by the figure's "Cata Helm Choice" (Fig3Figure.helmChoice; 0 takes [0]). `skin` repaints it
  // (0x481c31 on the 'Bip01 Helmet' subtree): col 91 "Cata Helm Texture" (+0xb8) when set, else the classic helm
  // skin col 12 (+0x14). Only drawn when col 12 is set (0x422232) and the helmet does not swap the head.
  helm?: { models: number[]; skin?: string; nifs?: string[]; tintMask?: number[]; hairs?: number[][] } // nifs, tintMask, hairs: figures.ts appearance
  // The same models for the hair under a helmet (game1127 0x473244, 0x47353a..0x47358a): the helmet slot's object row
  // NIF # (col 2) or its Catacombs model by 'Cata Helm Choice', with no col 12 check (unlike the model, 0x422232), so a
  // helmet without a classic helm skin still squashes the hair. hairs: figures.ts appearance (helmHairs).
  hairHelm: { models: number[]; hairs?: number[][] }
}

// How a helmet object (objects.csv row) dresses a classic (non-Catacombs) figure. Both at once, like the fig3 one
// (game1127 object equip routine 0x421f51, classic branch 0x422305, and the dress routine 0x4247f6, classic branch
// 0x424936):
// - a model hung on the figure's 'Bip01 Helmet' bone through its HELD node (0x472ac6, as for fig3): items.csv ids
//   `models` = [col 2 NIF #, col 24 'Alternate NIF', cols 28-31 'Alternate Nif 2-5'] (object +0x0, +0x28..+0x30 =
//   +0x26 + 2k), [k] picked by monsters col 26 'Alt Helm' (+0xa4) when 1..5 and set, else [0]; painted with the
//   classic helm skin col 12 (+0x14; col 91 is fig3 only) and dyed with the item's colour (0x422371 -> 0x481c31);
// - the head part swapped for the cut col 13 'Head #' (+0x18) of the figure's head shape (HeadA1-5 / HeadB1-5 by
//   monsters col 20 'Head Geom.': value + 15 / + 27 -> part-name table 0x99a460: 16-20 HeadA1-5, 28-32 HeadB1-5).
// Only when col 12 is set (0x422232). `headSwap` (col 96) objects hang nothing on a classic figure (0x42226b).
export type ClassicHelm = { models: number[]; skin?: string; head: number; headSwap: boolean; nifs?: string[]; tintMask?: number[] } // nifs, tintMask: figures.ts
export function classicHelm(row: string[], pskinName: (id: number) => string | undefined): ClassicHelm | undefined {
  const n = (i: number) => Number(row[i]) || 0
  if (n(12) <= 0) return undefined
  return { models: [n(2), n(24), n(28), n(29), n(30), n(31)], skin: pskinName(n(12)), head: n(13), headSwap: n(96) !== 0 }
}

// Per helm model (items.csv id), its items.csv col 23 'Cata Helm Hair' type and col 24 'Cata % Helm Hair': how it
// squashes the hair under it (game1127 0x45da19 / 0x45da3c; game/fig3.js hairMorphChannels); then cols 19-22 'Cata
// Morph Override 1-4' (+0x7c.., 0x45d9f8): the face morph pairs it overrides (game/fig3.js faceMorphChannels).
// [type, %, face0, face1, face2, face3].
export function helmHairs(models: number[], items: Map<number, string[]>): number[][] {
  return models.map((id) => {
    const r = id > 0 ? items.get(id) : undefined
    const n = (c: number) => Number(r?.[c]) || 0
    return [n(23), n(24), n(19), n(20), n(21), n(22)]
  })
}

export function fig3Object(
  row: string[],
  female: boolean,
  pskinName: (id: number) => string | undefined,
  pskinBase: (id: number) => string | undefined = () => undefined,
): Fig3Object {
  const n = (i: number) => Number(row[i]) || 0
  const cols = { body: female ? n(67) : n(66), arms: n(68), gloves: n(69), legs: n(70), boots: n(71), cloak: n(72) }
  const bases: NonNullable<Fig3Object['bases']> = {}
  for (const [slot, id] of Object.entries(cols) as [keyof typeof cols, number][]) {
    const b = pskinName(id) ? pskinBase(id) : undefined
    if (b) bases[slot] = b
  }
  return {
    skins: {
      body: pskinName(cols.body),
      arms: pskinName(cols.arms), gloves: pskinName(cols.gloves), legs: pskinName(cols.legs), boots: pskinName(cols.boots), cloak: pskinName(cols.cloak),
      helm: pskinName(n(12)),
    },
    ...(Object.keys(bases).length ? { bases } : {}),
    lbodyStyle: n(15),
    cloakStyle: n(16),
    head: n(13),
    headSwap: n(96) !== 0,
    noArmorHelm: n(97) !== 0,
    armsSkin: n(6) !== 0,
    helm: n(12) > 0 ? { models: [n(2), ...Array.from({ length: 12 }, (_, i) => n(79 + i))], skin: pskinName(n(91) > 0 ? n(91) : n(12)) } : undefined,
    hairHelm: { models: [n(2), ...Array.from({ length: 12 }, (_, i) => n(79 + i))] },
  }
}
