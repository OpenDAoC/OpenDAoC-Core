// Mob figures: how the client turns a mob's model id into a NIF and skin textures.
//   gamedata.mpk/monsters.csv  model id -> monnifs.csv id, per-slot skin ids, scale
//   gamedata.mpk/monnifs.csv   NIF id -> NIF name, loose file figures/<name>.nif
//   gamedata.mpk/skins.csv     skin id -> texture name + archive figures/skins/skinNNN.mpk
//   gamedata.mpk/mskins.csv    fallback skin ids -> figures/Mskins/mskinNNN.mpk
//   monnifs.csv anim set -> anims.csv row, whose Idle column -> animnifs.csv -> anims/<name>.kfa
//   figures/animnode.dat       bone names; a .kfa names the bones it animates by line number
// Texture names in these tables are authoring names (.tga/.bmp); the archives hold .dds
// files with the same stem.
import { readFile } from 'node:fs/promises'
import { basename, join } from 'node:path'
import { classicHelm, fig3Figure, fig3Object, helmHairs, indexFig3Map, tintSelector, type Fig3Figure } from './fig3.ts'
import { httpError, type ZoneStore } from './store-lite.ts'
import { objectPasses, passMap, type PassMap } from './texture-passes.ts'
import { loadSpellVisualTables, spellVisual, type SpellVisualTables } from './spell-effects.ts'
import { parseStyleTrails, type StyleTrails } from './style-trails.ts'

// Skin columns of monsters.csv, in file order after the NIF column.
const SLOTS = ['body', 'head', 'arms', 'gloves', 'lbody', 'legs', 'boots', 'cloak', 'helm'] as const
type Slot = (typeof SLOTS)[number] | 'face'

export type MobFigure = {
  model: number
  name: string
  nif: string
  scale: number
  headGeom: number
  tall: number // monsters.csv "Tall": name plate height at size 50
  // monsters.csv col 14 'Shdw' (table 0xb77b98 +0x74 -> [obj+0x1814]); 2 (Necromancer Shade, Ghost, Spirit, eels): game1127
  // 0x413cad ignores PlayerModelTypeChange (no stealth / wireframe) and only does 0x471ff2(0, 3)
  shadowMode?: number
  // How it holds weapons (game1127 0x422630 reads these from the monsters.csv row, table 0xb77b98 stride 0x1d0; see
  // game/rig.js weaponPlace / heldModels): col 23 'Obj Scale' and col 46 'Shield Scale' (%, 0 = unscaled),
  // col 62 / 63 'ForceHeld' LeftObj / RightObj (objects.csv ids), col 65 'Shape Change Flag', col 66 'No Held'.
  weaponScale?: number
  shieldScale?: number
  forceLeft?: number
  forceRight?: number
  shapeFlag?: number
  noHeld?: boolean
  // How a classic figure wears a helmet (game1127 0x421f51 classic branch 0x422305, dress routine 0x4247f6; see
  // fig3.ts classicHelm, game/rig.js helmModelFor / classicHeadCut): col 25 'Helm Scale' % (+0xa0, 0 = 1), col 26
  // 'Alt Helm' (+0xa4: 1-5 picks the object's alternate NIF), col 28 (+0xac: 0 = wears no equipment at all, 2 = no
  // classic part cuts), col 61 'No Armor' (+0x130: 1 = no helmet model; set = no part cuts from armour but cloaks).
  helmWear?: { scale: number; alt: number; armour: number; noArmor: number }
  // Effects the client keeps on the creature (col 40 'Mon Effect', +0xdc: a MonEffectSets.csv row; see monEffects)
  effects?: MonEffect[]
  // col 21 'Hug Terr.' (+0x90 -> [obj+0x17fc]): placed ground-aligned (0x417017 -> 0x4356c3 -> 0x470d8e mode != 0: a
  // basis from the ground normal, 0x57bb2c / 0x46fa20), not for a Catacombs figure; a Track Angle 1 effect copies it
  terrainHug?: number
  // col 30 'No FX Scale' (+0xb4): set = a spell effect's Auto Scale leaves it at 1 on this creature (0x4336cf)
  noFxScale?: number
  // col 15 'Sound Set' (+0x78): the creature sound set (<exp>_creatures.csv)
  soundSet?: number
  skins: Partial<Record<Slot, string>>
  // Whether a classic figure shows its numbered part cuts (Body1, Head1, ...) at all: game1127 0x4244c7 sets every
  // part slot of the creature to 0x22 (an empty cut suffix) and only gives the humanoid cuts (1, cloak 'XX') when
  // the row's boots skin (col 9, [row+0x5c] via 0x425c02 kind 0 slot 4) is set. With 0x22 the template is culled
  // by name (0x4768fc -> 0x4813cb): 'Body' etc. stays, 'Body1' or any other name starting with a slot name goes.
  partCuts?: boolean
  // The other monsters.csv columns game1127 sets the classic part values from (game/fig3.js classicPartValues;
  // 0x4244c7, dress routine 0x4247f6): col 16 'Kilt' (+0x7c), col 17 'Sarac.' (+0x80), col 24 'Norse' (+0x9c), col 87
  // 'Cat No Helm' (+0x19c). Monster row offsets from the loader 0x457ccb.
  partFlags?: { kilt: number; saracen: number; norse: number; noHelm: number }
  // monsters.csv col 14 (header 'Shdw'; row +0x74 -> creature +0x1814 as a short, NPC create 0x41a1c9) = -1: no name
  // plate (0x4252f9), e.g. model 1923 'Catacombs Teleport NPC', the ambient rats / fish / swirls (35 rows)
  noPlate?: boolean
  // second textures of the classic parts (monsters.csv 'Multi' columns); `map` 'dark' multiplies on UV set 1
  multi?: Partial<Record<Slot, { skin: string; map: 'dark' }>>
  // the part's other Multi / Multi2 maps (gloss, bump, glow, detail, decal) and its 'Env Map' (texture-passes.ts)
  passes?: Partial<Record<Slot, { skin: string; map: PassMap }[]>>
  env?: Partial<Record<Slot, string>>
  idle: MobAnim | null
  // anims.csv / canims.csv row of the figure (see animSet) and its strides in world units
  // per cycle (monnifs.csv), which set the pace of the locomotion clips.
  female: boolean
  animSet: number
  strides: { run: number; walk: number; back: number; strafe: number }
  // monnifs.csv col 11 'Ride Anims' (record +0x5c) of the NIF drawn: the anims.csv heading a rider of this steed plays
  // (0x42c8e3: 0 -> 71 'Ride Horse'; 113 'Ride Dragonfly' ...). 0 when unset.
  rideAnim: number
  // the monnifs.csv row drawn ([obj+0x50]; the Catacombs one with fig3): 575 'Mine Cart' keeps its rider's full height
  // (0x4357b2)
  nifId: number
  // The Catacombs figure the client draws instead of `nif` (see fig3.ts). With one, `animSet`, `strides`,
  // `idle`, `scale` and `rideAnim` are the Catacombs row's, and `classic` keeps the classic NIF's for a viewer that
  // cannot build the fig3 figure and falls back to `nif`.
  fig3?: Fig3Figure
  classic?: { animSet: number; strides: MobFigure['strides']; idle: MobAnim | null; scale: number; rideAnim: number; nifId: number }
}
// horsemap.csv (game1127 0x475183 -> 0x475410): a ControlledHorse horse id -> the monsters.csv figure drawn under the
// rider and its body texture row (fig3haircolormap)
export type HorseKind = { model: number; body: number; name: string }

// One effect of a figure's monsters.csv col 40 'Mon Effect' set, as game1127 keeps it (tables loaded at 0x49392a:
// MonEffectSets.csv -> 0x1480e70, 6 effect ids a row; MonEffects.csv -> 0x1459d70, 0xa0 a row; MonEffectNifs.csv ->
// the effect NIF table at id + 10000). NPC create applies the set (0x41736f -> 0x433beb -> 0x433a93 per effect); each
// frame 0x432faa loads it (0x46c36b, effects/<file>.nif) when the camera is nearer than `range` and drops it past
// range + 200. 0x46cb35 puts it at the `attach` node's position relative to the creature (not parented to the bone);
// track 1 turns it with the creature, 2 with the bone (plus `rotate` axis/amount). `rate` is MonEffects col 5 / 100.
export type MonEffect = { id: number; nif: string; attach: string; range: number; rate: number; track: number; autoScale: boolean; rotateAxis: number; rotateAmount: number }

// `rate` is the playback speed relative to the key times, which are authored at base fps.
// `rate` animnifs.csv fps / base fps (col 4 / col 5, either 0 -> 15: 0x499177), `loop` col 6 type not 'c...' (every bone
// loops, else clamps: 0x459c31), `noStrip` col 11 (every bone takes the clip's translations, not only the roots: 0x49b715).
export type MobAnim = { file: string; rate: number; loop: boolean; noStrip: boolean }
const animOf = (row: string[], file: string): MobAnim => ({
  file, rate: (Number(row[4]) || 15) / (Number(row[5]) || 15), loop: !/^c/i.test(row[6]?.trim() ?? ''), noStrip: (Number(row[11]) || 0) !== 0,
})

const IDLE_COLUMN = 10 // anims.csv: ID, name, Walk, Back, Run, Turn L, Turn R, Jump, Land, Fly, Idle

// baseTex/tintChan/passAlpha: the tint material columns (pskins.csv 6-8, see fig3.ts tintSelector)
type Skin = { name: string; archive: string; baseTex?: number; tintChan?: string; passAlpha?: number; multi?: number; archiveNum?: number }

// One animation of animnifs.csv. `swim` is the id of its in-water alternate, or 0. `blend` is the crossfade into it in
// ms (column 9 'Blend Time', 0 -> 250: loader 0x459ebb, record +0x54) and `noBlendOut` column 10 ('No Blend Out',
// record +0x58: the clip after this one starts without a crossfade, 0x499177).
// `horse` / `sock` are its column 15 'Horse Alt' / 16 'Horse Sock Alt' (record +0x66 / +0x68): 0x499177 plays the
// first for a rider sitting on their own horse (anim controller +0x2c) and the second for that horse when its
// barding is above 18 (+0x2d and +0x2e, 0x42d398).
export type AnimClip = MobAnim & { frames: number; fps: number; base: number; hitTime: number; blend: number; noBlendOut: boolean; swim: number; horse: number; sock: number }
// Every clip a figure's animation set names, by the column heading of anims.csv (movement,
// casting, sitting, emotes) and canims.csv (fighting), and the clips themselves by animnifs id.
// `index`: the row's clip ids by heading index (0 Walk ... 16 Cast Start ...), as game1127 keeps them (0xa3cc40 + set x 200,
// loader 0x42de63) and spells.csv Anim1-3 name them (game/castanim.js indexClip); headings repeat ('Warlock Start'), so
// `clips` alone cannot reach every column.
// `cindex`: the canims.csv row's clip ids by heading index (0 Att Med, 3 Flinch, 15-17 Bow, 31-41 parries / evades /
// blocks...), as 0x42de63 keeps them (0x9db1c0 + set x 200; game/castanim.js combatClip, the table 0x42c507(1) reads for
// the combat animations of CombatAnimation 0xBC); its column 133 'No Flinch' is not a clip but the flag 0x405a62
// reads (0x9da6d0[set]): `noFlinch`, and 0 in `cindex`.
const CANIM_NO_FLINCH = 0x85 // 0x42de63: canims.csv value 0x85 of a row goes to 0x9da6d0[set], not the clip table
export type AnimSet = { id: number; name: string; clips: Record<string, number>; combat: Record<string, number>; anims: Record<number, AnimClip>; index: number[]; cindex: number[]; noFlinch: boolean }

// Playable races: how their looks are named in monsters.csv ("Inconnu Male 3") and their realm.
const RACES: Record<string, number> = {
  briton: 1, avalonian: 1, highlander: 1, saracen: 1, 'half ogre': 1, inconnu: 1,
  norse: 2, troll: 2, dwarf: 2, kobold: 2, valkyn: 2, frostalf: 2,
  celt: 3, elf: 3, firbolg: 3, lurikeen: 3, sylvan: 3, shar: 3,
}
export type CharacterRace = { race: string; realm: number; gender: 'Male' | 'Female'; looks: { model: number; name: string }[] }

const csvRows = (text: string) => text.split(/\r?\n/).slice(2).map((l) => l.split(',')).filter((c) => c[0]?.trim())
const stemOf = (name: string) => basename(name.trim().replace(/\\/g, '/')).toLowerCase().replace(/\.[^.]*$/, '')
const pad3 = (n: number) => String(n).padStart(3, '0')

// A Mon Effect set's effects (MonEffectSets.csv cols 2-7, MonEffects.csv cols: 2 NIF #, 3 Attach Node (+0x44),
// 4 Max VisibleRange (+0x98, 0 = 1024), 5 Rate (+0x84), 6 Track Angle (+0x88), 7 AutoScale (+0x8c), 8 Rotate Axis
// (+0x90), 9 Rotate Amount (+0x94); MonEffectNifs.csv col 2 the file in effects/). Loader 0x4925e0.
type EffectTables = { monEffectSets?: Map<number, string[]>; monEffects?: Map<number, string[]>; monEffectNifs?: Map<number, string[]> }
export function monEffectsOf(set: number, t: EffectTables): { effects?: MonEffect[] } {
  const row = set > 0 ? t.monEffectSets?.get(set) : undefined
  if (!row) return {}
  const effects: MonEffect[] = []
  for (let i = 2; i < 8; i++) {
    const id = Number(row[i]) || 0
    const e = id > 0 ? t.monEffects?.get(id) : undefined
    const file = e && t.monEffectNifs?.get(Number(e[2]) || 0)?.[2]?.trim()
    if (!e || !file) continue
    effects.push({
      id, nif: `${file}.nif`, attach: e[3]?.trim() ?? '', range: Number(e[4]) || 1024, rate: (Number(e[5]) || 0) / 100,
      track: Number(e[6]) || 0, autoScale: (Number(e[7]) || 0) !== 0, rotateAxis: Number(e[8]) || 0, rotateAmount: Number(e[9]) || 0,
    })
  }
  return effects.length ? { effects } : {}
}

export function createFigureStore(store: ZoneStore) {
  // Paths are spelled under the client folder; `files` resolves each to the client or the base install.
  const { root, files } = store
  const figuresDir = join(root, 'figures')

  let tables: Promise<{
    monsters: Map<number, string[]>; nifs: Map<number, string[]>; skins: Map<number, Skin>; mskins: Map<number, Skin>; pskins: Map<number, Skin>
    animSets: Map<number, string[]>; anims: Map<number, string[]>; canims: Map<number, string[]>
    animHeader: string[]; canimHeader: string[]; objects: Map<number, string[]>; items: Map<number, string[]>; emotes: string[][]
    patterns: string[][]; insignia: Map<number, string[]>; tints: string[][]
    fig3map: Map<string, string[]>; fig3parts: Map<number, string[]>
    fig3hair: string[][]; fig3faces: Map<number, string[]>; fig3tints: Map<number, string[]>
    fig3skin: Map<number, string[]>; fig3eyes: Map<number, string[]>; fig3decals: Map<number, string[]>
    monEffectSets: Map<number, string[]>; monEffects: Map<number, string[]>; monEffectNifs: Map<number, string[]>
    horses?: string[][]
    hairSets?: Map<number, string[]>
  }> | undefined
  function loadTables() {
    tables ??= (async () => {
      const archive = await store.mpkAt(files.path('gamedata.mpk'))
      const text = (name: string) => {
        const e = archive.entries.get(name)
        if (!e) throw httpError(500, `gamedata.mpk has no ${name}`)
        return e.data.toString('latin1')
      }
      const byId = (rows: string[][]) => new Map(rows.map((c) => [Number(c[0]), c]))
      const header = (name: string) => text(name).split(/\r?\n/)[1]?.split(',').map((h) => h.trim()) ?? []
      // MULTI (col 3): a skins.csv row with it set is a second texture for a figure part (see `multi` below)
      // skins.csv cols 8-10 "Material BaseMap / Tint Chan / Pass Alpha" (loader 0x49a3f2): BaseMap is an mskins.csv id
      const skinTable = (rows: string[][], dir: string, prefix: string) =>
        new Map(rows.map((c) => [Number(c[0]), {
          name: c[2]?.trim() ?? '', archive: files.path(`figures/${dir}/${prefix}${pad3(Number(c[4]))}.mpk`), multi: Number(c[3]) || 0,
          baseTex: Number(c[8]) || 0, tintChan: c[9]?.trim() ?? '', passAlpha: Number(c[10]) || 0, archiveNum: Number(c[4]) || 0,
        }]))
      return {
        monsters: byId(csvRows(text('monsters.csv'))),
        nifs: byId(csvRows(text('monnifs.csv'))),
        skins: skinTable(csvRows(text('skins.csv')), 'skins', 'skin'),
        mskins: skinTable(csvRows(text('mskins.csv')), 'Mskins', 'mskin'),
        // armour skins: objects.csv's body/arms/... columns are ids in here (textures are found by name, see texture())
        pskins: new Map(csvRows(text('pskins.csv')).map((c) => [Number(c[0]), {
          name: c[2]?.trim() ?? '', archive: files.path(`figures/skins/skin${pad3(Number(c[4]))}.mpk`),
          baseTex: Number(c[6]) || 0, tintChan: c[7]?.trim() ?? '', passAlpha: Number(c[8]) || 0, multi: Number(c[3]) || 0,
          archiveNum: Number(c[4]) || 0,
        }])),
        animSets: byId(csvRows(text('anims.csv'))),
        anims: byId(csvRows(text('animnifs.csv'))),
        canims: byId(csvRows(text('canims.csv'))),
        animHeader: header('anims.csv'),
        canimHeader: header('canims.csv'),
        objects: byId(csvRows(text('objects.csv'))),
        items: byId(csvRows(text('items.csv'))),
        emotes: csvRows(text('emotes.csv')),
        patterns: csvRows(text('patterns.csv')),
        insignia: byId(csvRows(text('insignia.csv'))),
        tints: csvRows(text('tints.csv')),
        fig3map: indexFig3Map(csvRows(text('fig3map.csv'))),
        fig3parts: byId(csvRows(text('fig3parts.csv'))),
        fig3hair: csvRows(text('fig3haircolormap.csv')),
        fig3faces: byId(csvRows(text('fig3facemap.csv'))),
        fig3tints: byId(csvRows(text('fig3tints.csv'))),
        fig3skin: byId(csvRows(text('fig3skincolormap.csv'))),
        fig3eyes: byId(csvRows(text('fig3eyecolormap.csv'))),
        fig3decals: byId(csvRows(text('fig3decalmap.csv'))),
        monEffectSets: byId(csvRows(text('moneffectsets.csv'))),
        monEffects: byId(csvRows(text('moneffects.csv'))),
        monEffectNifs: byId(csvRows(text('moneffectnifs.csv'))),
        horses: archive.entries.has('horsemap.csv') ? csvRows(text('horsemap.csv')) : [],
        // hair.csv: hair set -> 8 skins.csv ids, one per hair colour (game1127 0x492188; one header line only)
        hairSets: archive.entries.has('hair.csv')
          ? new Map(text('hair.csv').split(/\r?\n/).slice(1).map((l) => l.split(',')).filter((c) => Number(c[0]) > 0).map((c) => [Number(c[0]), c]))
          : new Map(),
      }
    })().catch((e) => { tables = undefined; throw e })
    return tables
  }

  // Case-insensitive listings of the figure folders, merged over the client and the base install.
  const listings = new Map<string, Map<string, string>>()
  function listing(dir: string) {
    let l = listings.get(dir)
    if (!l) {
      l = files.list(dir)
      listings.set(dir, l)
    }
    return l
  }

  // Every part and skeleton file of figures/fig3 as "<archive>/<entry>" (lower case), built once.
  let fig3Files: Promise<Set<string>> | undefined
  function fig3Index() {
    fig3Files ??= (async () => {
      const out = new Set<string>()
      for (const [name, path] of listing(join(figuresDir, 'fig3'))) {
        const m = /^(s?fig\d+)\.mpk$/.exec(name)
        if (!m) continue
        for (const key of (await store.mpkAt(path)).entries.keys()) out.add(`${m[1]}/${key}`)
      }
      return out
    })().catch((e) => { fig3Files = undefined; throw e })
    return fig3Files
  }

  async function figures(models: number[]): Promise<Record<number, MobFigure | null>> {
    let t = await loadTables()
    if (!t.fig3map || !t.fig3hair || !t.fig3skin || !t.monEffects) { tables = undefined; t = await loadTables() } // a store cached before fig3 was read
    const { monsters, nifs, skins, mskins, animSets, anims } = t
    const fig3Known = await fig3Index().catch(() => new Set<string>())
    const animsDir = listing(join(root, 'anims'))
    const idleOf = (nif: string[]): MobAnim | null => {
      const set = animSets.get(Number(nif[3]))
      const row = set && anims.get(Number(set[IDLE_COLUMN]))
      const file = row?.[2]?.trim() && animsDir.get(row[2].trim().toLowerCase())
      if (!row || !file) return null
      return animOf(row, basename(file))
    }
    const skinName = (id: number) => (id > 0 ? (skins.get(id) ?? mskins.get(id))?.name || undefined : undefined)
    // a skins.csv row's tint material: its BaseMap's mskins texture ("mskinNNN/<name>", see texture()) and mask
    const skinMaterial = (id: number) => {
      const s = skins.get(id)
      if (!s?.name) return undefined
      const base = s.baseTex ? mskins.get(s.baseTex) : undefined
      return { name: s.name, ...(base?.name ? { base: `mskin${pad3(base.archiveNum ?? 0)}/${base.name}` } : {}), mask: tintSelector(s) }
    }
    const out: Record<number, MobFigure | null> = {}
    for (const model of new Set(models)) {
      const row = monsters.get(model)
      const nif = row && nifs.get(Number(row[2]))
      const file = nif?.[2]?.trim() && listing(figuresDir).get(`${nif[2].trim().toLowerCase()}.nif`)
      // fig3 is on in this client (0x14945d8 = 1, read live), so a row with a Catacombs NIF is drawn with it (0x434599).
      const fig3 = row ? fig3Figure(row, t, (f) => fig3Known.has(f), skinName, skinMaterial) : null
      if (!row || (!(nif && file) && !fig3)) { out[model] = null; continue }
      const slots: MobFigure['skins'] = {}
      SLOTS.forEach((slot, i) => { slots[slot] = skinName(Number(row[3 + i])) })
      slots.face = skinName(Number(row[18]))
      // Each classic part's "Multi" skin (game1127 0x4177c3: getter 0x425c02 kind 1 = monsters cols 37 head, 27 body,
      // 52 lbody, 41 legs, 51 boots, 36 arms, 50 gloves) is a skins.csv row with MULTI set, put in the part's
      // NiTexturingProperty (0x4260f0 layer 1 -> 0x481d39 -> 0x49b060 -> 0x49a774) as the map MULTI names: 2 = dark map
      // (0x46373d, map 1), 3 glow, 4 ?, 6 bump, 7 detail, else decal; each on UV set 1 (Map ctor 0x678940 args tex, 1,
      // WRAP_S_WRAP_T, 5). Only the dark map (base x dark) is drawn here, e.g. model 244 'Hastener' (Cabal Pet): green
      // marble body x 242 'Cabal Pet Darkmap' giantdark.tga = the real client's dark grey stone.
      // Multi2 (cols 53-59) goes through the same switch; the 'Env Map' columns (42-45, 47-49) are an environment
      // map on the part (0x481ef7 -> 0x48100a, see texture-passes.ts).
      const multi: NonNullable<MobFigure['multi']> = {}
      const passes: NonNullable<MobFigure['passes']> = {}
      const env: NonNullable<MobFigure['env']> = {}
      for (const [slot, col, col2, envCol] of [['head', 37, 54, 43], ['body', 27, 53, 42], ['lbody', 52, 57, 47], ['legs', 41, 59, 45], ['boots', 51, 58, 49], ['arms', 36, 55, 44], ['gloves', 50, 56, 48]] as const) {
        for (const c of [col, col2]) {
          const s = skins.get(Number(row[c]) || 0)
          if (!s?.name || !s.multi) continue
          const map = passMap(s.multi)
          if (map === 'dark') multi[slot] ??= { skin: s.name, map: 'dark' }
          else (passes[slot] ??= []).push({ skin: s.name, map })
        }
        const e = skins.get(Number(row[envCol]) || 0)
        if (e?.name) env[slot] = e.name
      }
      const strides = (r: string[] | undefined) => ({ run: Number(r?.[4]) || 0, walk: Number(r?.[5]) || 0, back: Number(r?.[6]) || 0, strafe: Number(r?.[7]) || 0 })
      const classic = {
        animSet: Number(nif?.[3]) || 0,
        strides: strides(nif),
        idle: nif ? idleOf(nif) : null,
        scale: Number(row[12]) > 0 ? Number(row[12]) / 100 : 1,
        rideAnim: Number(nif?.[11]) || 0,
        nifId: Number(row[2]) || 0,
        // A classic head with a monsters.csv 'Face' (col 18) and 'Hair' set (col 19) wears hair.csv[set][hair colour]
        // instead of the 'Head' column (game1127 0x417841: [row+0x84] and [row+0x88] set -> 0x1486f90 + (colour + set x 8)
        // x 2, the colour being the creature's +0x2c, the look's raw hair colour byte (0-15: 8-15 read on into the next
        // set's row, as the client's flat table does); else [row+0x60]).
        ...(Number(row[18]) > 0 && t.hairSets?.get(Number(row[19]))
          ? { hairSkins: [Number(row[19]), Number(row[19]) + 1].flatMap((set) => (t.hairSets?.get(set) ?? []).slice(2, 10)).map((id) => skinName(Number(id)) ?? null) }
          : {}),
      }
      const figure: MobFigure = {
        model,
        name: row[1] ?? '',
        nif: file ? basename(file) : '',
        headGeom: Number(row[20]) || 0,
        shadowMode: Number(row[14]) || 0,
        tall: Number(row[13]) || 0, // monsters.csv 'Tall': the name plate's height (with size / 50), game1127 plate anchor
        weaponScale: Number(row[23]) || 0,
        shieldScale: Number(row[46]) || 0,
        forceLeft: Number(row[62]) || 0,
        forceRight: Number(row[63]) || 0,
        shapeFlag: Number(row[65]) || 0,
        noHeld: (Number(row[66]) || 0) !== 0,
        helmWear: { scale: Number(row[25]) || 0, alt: Number(row[26]) || 0, armour: Number(row[28]) || 0, noArmor: Number(row[61]) || 0 },
        ...monEffectsOf(Number(row[40]) || 0, t),
        terrainHug: Number(row[21]) || 0,
        noFxScale: Number(row[30]) || 0,
        // col 15 'Sound Set' (+0x78): its <exp>_creatures.csv set (attack / pain vocals, unarmed set; 0x405c5d / 0x405a62)
        soundSet: Number(row[15]) || 0,
        skins: slots,
        partCuts: (Number(row[9]) || 0) !== 0,
        partFlags: { kilt: Number(row[16]) || 0, saracen: Number(row[17]) || 0, norse: Number(row[24]) || 0, noHelm: Number(row[87]) || 0 },
        ...(Number(row[14]) === -1 ? { noPlate: true } : {}),
        ...(Object.keys(multi).length ? { multi } : {}),
        ...(Object.keys(passes).length ? { passes } : {}),
        ...(Object.keys(env).length ? { env } : {}),
        female: Number(row[22]) === 1,
        ...classic,
      }
      if (fig3) {
        const cata = nifs.get(fig3.nif)!
        figure.fig3 = fig3
        figure.classic = classic
        figure.animSet = Number(cata[3]) || 0
        figure.strides = strides(cata)
        figure.idle = idleOf(cata)
        figure.rideAnim = Number(cata[11]) || 0
        figure.nifId = fig3.nif
        // the Catacombs scale (col 81, monster +0x184) when it is set, else the classic one (0x4345f5)
        if (Number(row[81]) > 0) figure.scale = Number(row[81]) / 100
      }
      out[model] = figure
    }
    return out
  }

  // A fig3 part or skeleton: "<archive>/<entry>" of figures/fig3 (see fig3.ts).
  async function fig3Bytes(file: string): Promise<Buffer> {
    const m = /^(s?fig\d{3})\/([\w .-]+\.nif)$/i.exec(file)
    const path = m && listing(join(figuresDir, 'fig3')).get(`${m[1].toLowerCase()}.mpk`)
    const entry = path && (await store.mpkAt(path)).entries.get(m![2].toLowerCase())
    if (!entry) throw httpError(404, `fig3 file ${file} not found`)
    return entry.data
  }

  // The clips of an animation set, for figures to play. Clips whose .kfa the client lacks are left out.
  async function animSet(id: number): Promise<AnimSet> {
    const { animSets, canims, animHeader, canimHeader, anims } = await loadTables()
    const set = animSets.get(id)
    if (!set) throw httpError(404, `animation set ${id} not found`)
    const animsDir = listing(join(root, 'anims'))
    const out: AnimSet = { id, name: set[1]?.trim() ?? '', clips: {}, combat: {}, anims: {}, index: [], cindex: [], noFlinch: false }
    const clipOf = (clipId: number): AnimClip | null => {
      if (out.anims[clipId]) return out.anims[clipId]
      const row = anims.get(clipId)
      const file = row?.[2]?.trim() && animsDir.get(row[2].trim().toLowerCase())
      if (!row || !file) return null
      const clip: AnimClip = {
        ...animOf(row, basename(file)),
        frames: Number(row[3]) || 0, fps: Number(row[4]), base: Number(row[5]), hitTime: Number(row[7]) || 0, blend: Number(row[9]) || 250,
        noBlendOut: (Number(row[10]) || 0) !== 0, swim: 0, horse: 0, sock: 0,
      }
      out.anims[clipId] = clip
      const swim = Number(row[14]) || 0
      if (swim && swim !== clipId && clipOf(swim)) clip.swim = swim
      const horse = Number(row[15]) || 0, sock = Number(row[16]) || 0
      if (horse && horse !== clipId && clipOf(horse)) clip.horse = horse
      if (sock && sock !== clipId && clipOf(sock)) clip.sock = sock
      return clip
    }
    const add = (target: Record<string, number>, heading: string, value: string | undefined) => {
      const clipId = Number(value)
      if (heading && clipId > 0 && clipOf(clipId)) target[heading] = clipId
    }
    animHeader.forEach((h, i) => { if (i >= 2) add(out.clips, h, set[i]) })
    for (let i = 2; i < set.length && i < 202; i++) { const clipId = Number(set[i]) || 0; out.index.push(clipId); if (clipId > 0) clipOf(clipId) }
    const fight = canims.get(id)
    if (fight) canimHeader.forEach((h, i) => { if (i >= 2) add(out.combat, h, fight[i]) })
    for (let i = 2; fight && i < 202; i++) {
      const v = Number(fight[i]) || 0
      if (i - 2 === CANIM_NO_FLINCH) { out.noFlinch = v !== 0; out.cindex.push(0); continue }
      out.cindex.push(v)
      if (v > 0) clipOf(v)
    }
    return out
  }

  // Looks a player can be created with: monsters.csv rows named "<Race> <Gender> [n]" whose figure exists.
  async function characters(): Promise<CharacterRace[]> {
    const { monsters, nifs } = await loadTables()
    const groups = new Map<string, CharacterRace>()
    for (const [model, row] of monsters) {
      const m = /^\s*([A-Za-z ]+?)\s+(Male|Female)(?:\s+(\d+))?\s*$/i.exec(row[1] ?? '')
      const race = m?.[1].toLowerCase()
      if (!m || !race || !(race in RACES)) continue
      const nif = nifs.get(Number(row[2]))
      if (!nif?.[2]?.trim() || !listing(figuresDir).get(`${nif[2].trim().toLowerCase()}.nif`)) continue
      const gender = m[2][0].toUpperCase() === 'M' ? 'Male' : 'Female'
      const key = `${race}|${gender}`
      const g = groups.get(key) ?? { race: race.replace(/\b\w/g, (c) => c.toUpperCase()), realm: RACES[race], gender, looks: [] }
      g.looks.push({ model, name: (row[1] ?? '').trim() })
      groups.set(key, g)
    }
    return [...groups.values()].sort((a, b) => a.realm - b.realm || a.race.localeCompare(b.race) || a.gender.localeCompare(b.gender))
  }

  // The emotes of emotes.csv: chat command name and the anims.csv column heading of the clip that plays.
  async function emotes(): Promise<{ id: number; name: string; clip: string; anim: number; spell: number }[]> {
    const { emotes: rows, animHeader } = await loadTables()
    // "column" counts from the first clip column, which is the third field of anims.csv. emotes.csv (loader 0x42e390:
    // id, name, column -> 0x9db030, Spell -> 0x9daea0): a column of 0 plays no clip (0x413949 skips 0x42c5ff for it,
    // e.g. 42 'Level Up'); Spell is a spells.csv id whose Buildup / Target effects and Sound Set 'cast' the emote starts.
    // `anim` is the column itself (the clip's anims.csv heading number, which animsound.csv keys on: 0x42c2fb).
    return rows
      .map((c) => ({ id: Number(c[0]), name: (c[1] ?? '').trim(), clip: Number(c[2]) > 0 ? animHeader[Number(c[2]) + 2] ?? '' : '', anim: Number(c[2]) > 0 ? Number(c[2]) : 0, spell: Number(c[3]) || 0 }))
      .filter((e) => e.id > 0 && e.id < 100 && e.name && (e.clip || e.spell))
  }

  // How an armour object (objects.csv id, an item's Model) dresses a figure: per slot of the figure's
  // NIF, the skin texture to paint it with and the cut (variant) to show. Female figures use the
  // female columns where the object has them.
  async function appearance(objectId: number, female: boolean) {
    const { objects, pskins, mskins, items } = await loadTables()
    // the helmet models as items NIF file names (items.csv col 2 + .nif), '' where there is none
    // tintMask: how the item's colour paints the helmet (the 'Bip01 Helmet' subtree takes it through 0x481c31 like a
    // cloak does, game1127 0x422371): the selector of its skin, col 91 else col 12 (fig3.ts tintSelector)
    const withHelmNifs = (cata: ReturnType<typeof fig3Object>) => {
      if (cata.helm) {
        const skinId = n(91) > 0 ? n(91) : n(12)
        cata.helm = { ...cata.helm, tintMask: tintSelector(skinId > 0 ? pskins.get(skinId) : undefined), nifs: cata.helm.models.map((id) => { const name = items.get(id)?.[2]?.trim(); return id > 0 && name ? `${name}.nif` : '' }),
          // each model's items.csv col 23 'Cata Helm Hair' type and col 24 'Cata % Helm Hair' (game/fig3.js hairMorphChannels)
          hairs: helmHairs(cata.helm.models, items) }
      }
      cata.hairHelm = { ...cata.hairHelm, hairs: helmHairs(cata.hairHelm.models, items) }
      return cata
    }
    const row = objects.get(objectId)
    if (!row) throw httpError(404, `object ${objectId} not found`)
    const n = (i: number) => Number(row[i]) || 0
    // armour skin ids are pskins.csv rows (skins.csv and mskins.csv reuse the same numbers for other things)
    const skin = (id: number) => (id > 0 ? pskins.get(id)?.name || undefined : undefined)
    // the texture a skin with "Material BaseTex" (pskins col 6, an mskins.csv id) is drawn with (fig3.ts Fig3Object.bases)
    const skinBase = (id: number) => {
      const m = id > 0 && pskins.get(id)?.baseTex ? mskins.get(pskins.get(id)!.baseTex!) : undefined
      return m?.name ? `mskin${pad3(m.archiveNum ?? 0)}/${m.name}` : undefined
    }
    // the helmet on a classic figure (fig3.ts classicHelm): its models as items NIF names and the col 12 skin's tint
    // selector, whether or not the object also has Catacombs columns
    const helmOf = () => {
      const h = classicHelm(row, skin)
      if (!h) return {}
      const nifs = h.models.map((id) => { const name = items.get(id)?.[2]?.trim(); return id > 0 && name ? `${name}.nif` : '' })
      return { classicHelm: { ...h, nifs, tintMask: tintSelector(pskins.get(n(12))) } }
    }
    // what the object does to a classic figure's part values (game/fig3.js classicPartValues, game1127 0x4247f6
    // classic branch; objects row offsets from the loader 0x492ad4): cols 13 'Head #' (+0x18), 14 'Body #' (+0x19),
    // 15 'Lbody #' (+0x1a), 16 'Cloak #' (+0x1b), 32-35 Arms/Gloves/Legs/Boots # (+0x38..+0x3e), 37-42 the 'Fem' ones
    // (+0x58 body, +0x5a lbody, +0x5e arms, +0x60 gloves, +0x5c legs, +0x62 boots), 96 head swap (+0xc0), 97 (+0xc2),
    // 6 the arms skin (+0x8)
    const classic = {
      head: n(13), body: n(14), lbody: n(15), cloakStyle: n(16), arms: n(32), gloves: n(33), legs: n(34), boots: n(35),
      fem: { body: n(37), lbody: n(38), arms: n(39), gloves: n(40), legs: n(41), boots: n(42) },
      headSwap: n(96) !== 0, noArmorHelm: n(97) !== 0, armsSkin: n(6) !== 0,
    }
    // tintMask: how the item's dye colours this skin (fig3.ts tintSelector)
    const part = (skinId: number, cut: number) => ({ skin: skin(skinId), cut, tintMask: tintSelector(skinId > 0 ? pskins.get(skinId) : undefined) })
    // The skins a classic figure wears (game1127 loads armour skins from Items\PSkins, string 0x90ada8: pskins.csv
    // col 4 is the pskin%03d.mpk archive): objects.csv cols 4-12, whatever Catacombs columns the object also has. Their
    // names are archive-qualified ('pskin001/b_chn1_glov1.tga', figures.ts texture) — the classic armour textures are
    // only there, and some stems (b_cth1_*) also exist in figures/skins. MEASURED 2026-10-13: dressing classic NIFs
    // with the Catacombs skins (cols 66-72) left gloves' cuffs, boots and cloaks flat grey, their UVs off the atlas.
    const classicSkin = (id: number) => {
      const s = id > 0 ? pskins.get(id) : undefined
      return s?.name ? (s.archiveNum ? `pskin${pad3(s.archiveNum)}/${s.name}` : s.name) : undefined
    }
    const classicPart = (skinId: number) => ({ skin: classicSkin(skinId), cut: 0, tintMask: tintSelector(skinId > 0 ? pskins.get(skinId) : undefined) })
    const classicParts: Record<string, { skin?: string; cut: number; tintMask: number[] }> = {
      body: classicPart(female && n(5) ? n(5) : n(4)), lbody: classicPart(n(8)), arms: classicPart(n(6)), gloves: classicPart(n(7)),
      legs: classicPart(n(9)), boots: classicPart(n(10)), cloak: classicPart(n(11)),
    }
    for (const k of Object.keys(classicParts)) if (!classicParts[k].skin) delete classicParts[k]
    // This client draws people with the Catacombs figures: an object with Catacombs skins (objects.csv columns 65-78:
    // status, body, female body, arms, gloves, legs, boots, cloak, then the cuts) is dressed with those. Its classic
    // textures are not shipped. (Catacombs helmets are separate models, columns 79-90: cata.helm, see fig3.ts.)
    // `parts` dresses the classic NIF a viewer falls back to; its Catacombs "cuts" (73-78) are a guess the DLL does
    // not share (it never reads them, see fig3.ts). `cata` is what the client itself uses on its fig3 figures.
    const cata = [66, 67, 68, 69, 70, 71, 72].some((i) => n(i) > 0)
    if (cata) {
      const body = female && n(67) ? n(67) : n(66)
      const parts: Record<string, { skin?: string; cut: number; tintMask: number[] }> = {
        body: part(body, n(73)), lbody: part(body, n(73)),
        arms: part(n(68), n(76)), gloves: part(n(69), n(74)), legs: part(n(70), n(77)), boots: part(n(71), n(75)), cloak: part(n(72), n(78)),
      }
      for (const k of Object.keys(parts)) if (!parts[k].skin && !parts[k].cut) delete parts[k]
      return { id: objectId, parts, classicParts, cata: withHelmNifs(fig3Object(row, female, skin, skinBase)), classic, ...helmOf() }
    }
    const parts: Record<string, { skin?: string; cut: number; tintMask: number[] }> = {
      body: part(female && n(5) ? n(5) : n(4), female && n(37) ? n(37) : n(14)),
      lbody: part(n(8), female && n(38) ? n(38) : n(15)),
      arms: part(n(6), female && n(39) ? n(39) : n(32)),
      gloves: part(n(7), female && n(40) ? n(40) : n(33)),
      legs: part(n(9), female && n(41) ? n(41) : n(34)),
      boots: part(n(10), female && n(42) ? n(42) : n(35)),
      cloak: part(n(11), n(16)),
      helm: part(n(12), n(13)),
    }
    for (const k of Object.keys(parts)) if (!parts[k].skin && !parts[k].cut) delete parts[k]
    return { id: objectId, parts, classicParts, cata: withHelmNifs(fig3Object(row, female, skin, skinBase)), classic, ...helmOf() }
  }

  // Weapon and shield models: objects.csv id -> items.csv NIF name -> items/<name>.nif.
  async function objectModel(objectId: number) {
    const { objects, items, pskins } = await loadTables()
    const row = objects.get(objectId)
    const item = row && items.get(Number(row[2]))
    const name = item?.[2]?.trim()
    if (!row || !name) throw httpError(404, `object ${objectId} has no model`)
    // objects.csv col 22 'Apply Texture' (a pskins.csv id) repaints the model, e.g. 1916 'Alb BishopsMace Water' =
    // B_cr_BishopsMace01 in TOA_B_Weapons_Water (the real client's pale water mace). Cols 49-51 add gloss, bump and
    // env map passes (texture-passes.ts objectPasses; drawn by game/texture-passes.js).
    const apply = Number(row[22]) || 0
    const texture = apply > 0 ? pskins.get(apply)?.name || undefined : undefined
    const passes = objectPasses(row, (id) => pskins.get(id))
    // col 17 'On Belt': worn on the belt (or back) while not fighting (game1127 0x422630, see game/rig.js weaponPlace)
    // col 94 'Post Scale' (%, 0 = unscaled): applied to a weapon not on a shield bone (0x42298d)
    // col 36 'HouseItem Nif': what a garden item or decoration shows (game1127 0x40bed9 / 0x40be2e read [rec+0x40]; an
    // object without one is not placed); col 43 'House Collide' ([rec+0x42]), col 44 'Garden House Height' ([rec+0x44]:
    // a garden item stands on the ground under the house, not under its point, 0x47c55c), col 25 'Use Emblem'.
    const houseNifName = Number(row[36]) > 0 ? items.get(Number(row[36]))?.[2]?.trim() : undefined
    const house = houseNifName ? { houseNif: `${houseNifName}.nif`, houseCollide: Number(row[43]) || 0, gardenHouseHeight: Number(row[44]) || 0, useEmblem: Number(row[25]) || 0, applyTexture: apply } : {}
    // cols 62 / 63 '# Small / # Large Siege' and 64 'Player Boat Flag' (record +0x80 / +0x82 / +0x84): a vehicle's
    // seats up to small + large + 1 stand, the rest sit (0x42c881); a player boat turns its riders with their saddle
    // node (0x42f4be -> 0x47130b). See game/mount.js.
    const siege = { small: Number(row[62]) || 0, large: Number(row[63]) || 0, playerBoat: Number(row[64]) || 0 }
    const vehicle = siege.small || siege.large || siege.playerBoat ? { siege } : {}
    // a world object's own effects and emblem (game1127 0x417429, the object model build): cols 56-58 'Alb / Mid / Hib
    // Realm Effect' (record +0x78 / +0x7a / +0x76, all three set -> flag +0x7c) and col 55 'Object Effect' (+0x74) are
    // MonEffectSets.csv sets started in effect group 0 (0x433beb); col 25 'Use Emblem' (+0x32) puts the ObjectCreate
    // emblem on its 'emblem' / 'item' node with col 22 as the detail skin (0x481ba8) instead of repainting it (0x481c15).
    const fxCols = [55, 56, 57, 58].map((i) => Number(row[i]) || 0)
    const objectFx = fxCols.some(Boolean) ? { objectEffects: { object: fxCols[0], alb: fxCols[1], mid: fxCols[2], hib: fxCols[3] } } : {}
    const useEmblem = Number(row[25]) || 0
    return { ...house, ...vehicle, ...objectFx, ...(useEmblem ? { useEmblem, emblemDetail: apply } : {}), name: row[1]?.trim() ?? '', nif: `${name}.nif`, hand: Number(row[20]) || 0, stance: Number(row[19]) || 0, soundSet: Number(row[21]) || 0, shield: Number(row[18]) || 0, belt: Number(row[17]) || 0, postScale: Number(row[94]) || 0, texture, ...(passes ? { passes } : {}) }
  }

  // items.csv's folder flag (game1127 0x45d277: 1 phousing/nifs, 2 frontiers/items, else items/): the house items, the
  // lot markers (objects 1306-1308 -> MLot / HLot / ALot) and the decoration point marker gtarget live in phousing/nifs.
  const ITEM_DIRS = ['items', 'phousing/nifs', 'frontiers/items']
  async function itemFile(file: string): Promise<Buffer> {
    for (const dir of ITEM_DIRS) {
      const path = listing(join(root, dir)).get(basename(file).toLowerCase())
      if (path) return readFile(path)
    }
    throw httpError(404, `item file ${file} not found`)
  }

  // Effect NIFs and their textures: loose files in effects/ (MonEffectNifs.csv names the NIF).
  // spnifs.csv rows with the Housing flag load from phousing/effects (game1127 0x492707: chimsmoke, the chimney smoke).
  async function effectFile(file: string): Promise<Buffer> {
    const path = listing(join(root, 'effects')).get(basename(file).toLowerCase()) ?? listing(join(root, 'phousing/effects')).get(basename(file).toLowerCase())
    if (!path) throw httpError(404, `effect file ${file} not found`)
    return readFile(path)
  }
  // One MonEffectSets.csv row's effects, for an effect the client starts by set id rather than through a monster's
  // 'Mon Effect' column (the NPC quest indicators, game1127 0x426c89 -> 0x433beb: sets 87 / 186-189).
  async function effectSet(id: number): Promise<MonEffect[]> {
    let t = await loadTables()
    if (!t.monEffects) { tables = undefined; t = await loadTables() }
    return monEffectsOf(id, t).effects ?? []
  }
  // A spell's visual effects (spells.csv row + the speffects.csv rows it names; spell-effects.ts, game1127 0x4936a3).
  let spellTables: Promise<SpellVisualTables> | undefined
  function spellVisualOf(id: number) {
    spellTables ??= (async () => {
      const archive = await store.mpkAt(files.path('gamedata.mpk'))
      return loadSpellVisualTables((name) => {
        const e = archive.entries.get(name.toLowerCase()) ?? [...archive.entries.values()].find((x) => x.name.toLowerCase() === name.toLowerCase())
        if (!e) throw httpError(500, `gamedata.mpk has no ${name}`)
        return e.data.toString('latin1')
      })
    })().catch((e) => { spellTables = undefined; throw e })
    return spellTables.then((t) => spellVisual(id, t))
  }
  // Weapon swing trails: styles.csv trail columns and stylemap.csv texture names (style-trails.ts).
  let trailTables: Promise<StyleTrails> | undefined
  function styleTrails() {
    trailTables ??= (async () => {
      const archive = await store.mpkAt(files.path('gamedata.mpk'))
      const text = (name: string) => archive.entries.get(name)?.data.toString('latin1') ?? ''
      return parseStyleTrails(text('styles.csv'), text('stylemap.csv'))
    })().catch((e) => { trailTables = undefined; throw e })
    return trailTables
  }
  // A stylemap.csv texture (loose files in stylemap/, e.g. metaledge.bmp)
  async function styleTexture(name: string): Promise<{ data: Buffer; format: string } | null> {
    const path = listing(join(root, 'stylemap')).get(basename(name).toLowerCase())
    if (!path) return null
    return { data: await readFile(path), format: (path.split('.').pop() ?? 'bmp').toLowerCase() }
  }
  async function effectTexture(name: string): Promise<{ data: Buffer; format: string } | null> {
    const dir = listing(join(root, 'effects'))
    for (const ext of ['dds', 'tga', 'bmp', 'png']) {
      const path = dir.get(`${stemOf(name)}.${ext}`)
      if (path) return { data: await readFile(path), format: ext }
    }
    return null
  }

  // Item textures are loose .dds/.tga files beside the models.
  // Armour skins painted on item models (pskins.csv names, e.g. a guard helmet's g1_helm2.tga) are in
  // items/pskins/pskin%03d.mpk, the archive number being pskins.csv col 4.
  async function itemTexture(name: string): Promise<{ data: Buffer; format: string } | null> {
    for (const d of ITEM_DIRS) {
      const dir = listing(join(root, d))
      for (const ext of ['dds', 'tga', 'bmp', 'png']) {
        const path = dir.get(`${stemOf(name)}.${ext}`)
        if (path) return { data: await readFile(path), format: ext }
      }
    }
    const { pskins } = await loadTables()
    const stem = stemOf(name)
    const archives = listing(join(root, 'items', 'pskins'))
    const want = [...pskins.values()].find((p) => stemOf(p.name) === stem)?.archive.match(/(\d{3})\.mpk$/)?.[1]
    const order = [...archives.entries()].filter(([n]) => /^pskin\d+\.mpk$/.test(n)).sort(([a], [b]) => Number(b === `pskin${want}.mpk`) - Number(a === `pskin${want}.mpk`))
    for (const [, path] of order) {
      const mpk = await store.mpkAt(path)
      for (const ext of ['dds', 'tga', 'bmp']) {
        const entry = mpk.entries.get(`${stem}.${ext}`)
        if (entry) return { data: entry.data, format: ext }
      }
    }
    return null
  }

  // Guild and keep emblems (game1127 0x491e7d / 0x491fd0): patterns.csv set 1 holds the 16 dark colours,
  // set 2 the 8 light ones an emblem pairs up; insignia.csv names each symbol's insignia/<file>.
  async function emblemColours() {
    const { patterns } = await loadTables()
    const dark: number[][] = [], light: number[][] = []
    for (const c of patterns) {
      const set = Number(c[0]), id = Number(c[1]), rgb = [Number(c[3]), Number(c[4]), Number(c[5])]
      if (set === 1 && id >= 0 && id < 16) dark[id] = rgb
      if (set === 2 && id >= 0 && id < 8) light[id] = rgb
    }
    return { dark, light }
  }

  // Armour dyes: an item's texture value below 256 is a tints.csv id; this client draws Catacombs figures, so the
  // Catacombs columns (8-10) are the colours (side by side with the real client: 67 "Red 4" = Brother Lawrence's robe).
  // horsemap.csv: horse id -> { model, body } (col 2 the monsters.csv figure, col 3 its fig3haircolormap body texture)
  async function horses(): Promise<Record<number, HorseKind>> {
    const out: Record<number, HorseKind> = {}
    for (const r of (await loadTables()).horses ?? []) {
      const id = Number(r[0]), model = Number(r[2])
      if (id > 0 && model > 0) out[id] = { model, body: Number(r[3]) || 0, name: r[1]?.trim() ?? '' }
    }
    return out
  }

  async function tints() {
    const { tints = [] } = await loadTables() // a store cached before tints were read has none
    const out: Record<number, number[]> = {}
    for (const c of tints) {
      const id = Number(c[0])
      if (!Number.isInteger(id) || c[0] === '') continue
      const rgb = [Number(c[8]), Number(c[9]), Number(c[10])]
      out[id] = rgb.every((v) => Number.isFinite(v)) ? rgb : [Number(c[2]), Number(c[3]), Number(c[4])]
    }
    return out
  }

  async function insigniaTexture(id: number): Promise<{ data: Buffer; format: string } | null> {
    const { insignia } = await loadTables()
    const file = insignia.get(id)?.[2]?.trim()
    const path = file && listing(join(root, 'insignia')).get(file.toLowerCase())
    if (!path) return null
    return { data: await readFile(path), format: path.split('.').pop()!.toLowerCase() }
  }

  async function animBytes(file: string): Promise<Buffer> {
    const path = listing(join(root, 'anims')).get(basename(file).toLowerCase())
    if (!path || !/\.kfa$/i.test(path)) throw httpError(404, `animation ${file} not found`)
    return readFile(path)
  }

  let animNodes: Promise<string[]> | undefined
  function boneNames() {
    animNodes ??= readFile(files.path('figures/animnode.dat'), 'latin1')
      .then((t) => t.split(/\r?\n/).map((l) => l.trim()))
      .catch(() => [])
    return animNodes
  }

  async function nifBytes(file: string): Promise<Buffer> {
    const path = listing(figuresDir).get(basename(file).toLowerCase())
    if (!path || !/\.nif$/i.test(path)) throw httpError(404, `figure ${file} not found`)
    return readFile(path)
  }

  // Every skin archive's entries by stem, built once; the skin tables name an archive, but
  // NIF-embedded texture names do not, so lookups go by stem across all of them.
  let stems: Promise<Map<string, { archive: string; entry: string }>> | undefined
  function skinStems() {
    stems ??= (async () => {
      const map = new Map<string, { archive: string; entry: string }>()
      for (const dir of ['skins', 'Mskins']) {
        for (const path of listing(join(figuresDir, dir)).values()) {
          if (!/\.mpk$/i.test(path)) continue
          const archive = await store.mpkAt(path)
          for (const key of archive.entries.keys()) {
            const stem = stemOf(key)
            const prev = map.get(stem)
            // Prefer DDS where an archive also carries the authoring format.
            if (!prev || (/\.dds$/.test(key) && !/\.dds$/.test(prev.entry))) map.set(stem, { archive: path, entry: key })
          }
        }
      }
      return map
    })().catch((e) => { stems = undefined; throw e })
    return stems
  }

  async function texture(name: string): Promise<{ data: Buffer; format: string } | null> {
    // "skinNNN/<name>" or "mskinNNN/<name>": that archive's entry (the same name can be in both folders with different
    // contents, e.g. Bri_m_Head01.dds: skins/skin142 without alpha, Mskins/mskin001 with the tint mask in it)
    // "pskinNNN/<name>": a classic armour skin in items/pskins (appearance classicParts)
    const pq = /^pskin(\d{3})\/(.+)$/i.exec(name.trim())
    if (pq) {
      const path = listing(join(root, 'items', 'pskins')).get(`pskin${pq[1]}.mpk`)
      const entries = path ? (await store.mpkAt(path)).entries : undefined
      const key = entries && [...entries.keys()].find((k) => stemOf(k) === stemOf(pq[2]))
      if (key) return { data: entries!.get(key)!.data, format: key.split('.').pop()! }
      return itemTexture(pq[2])
    }
    const q = /^(m?)skin(\d{3})\/(.+)$/i.exec(name.trim())
    if (q) {
      const path = listing(join(figuresDir, q[1] ? 'Mskins' : 'skins')).get(`${q[1].toLowerCase()}skin${q[2]}.mpk`)
      const entries = path ? (await store.mpkAt(path)).entries : undefined
      const key = entries && [...entries.keys()].find((k) => stemOf(k) === stemOf(q[3]))
      if (key) return { data: entries!.get(key)!.data, format: key.split('.').pop()! }
    }
    const hit = (await skinStems()).get(stemOf(q ? q[3] : name))
    if (!hit) return null
    const entry = (await store.mpkAt(hit.archive)).entries.get(hit.entry)
    if (!entry) return null
    return { data: entry.data, format: hit.entry.split('.').pop()! }
  }

  return { figures, fig3Bytes, nifBytes, animBytes, boneNames, texture, animSet, characters, emotes, appearance, objectModel, itemFile, itemTexture, effectFile, effectSet, effectTexture, spellVisualOf, styleTrails, styleTexture, emblemColours, insigniaTexture, tints, horses }
}

export type FigureStore = ReturnType<typeof createFigureStore>
