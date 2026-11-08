// Spell visual effects as game1127 loads them (0x4936a3, NDLLoadSpells, all from gamedata.mpk):
//   spells.csv    -> 0x115a430 + id * 0x8c (0 < id < 20000). The server's spell "client effect" id (SpellCastAnimation
//                    0x72, SpellEffectAnimation 0x1B) indexes it. Cols: 1 name (+0x00), 2 icon (+0x40), 3-5 Anim1-3
//                    (+0x44..+0x4c), 6 Effect1A (+0x50), 7 Effect1B, 8 Effect2, 9 Effect3, 10 Projectile (+0x60),
//                    11 Target (+0x64), 12 Buildup (+0x68), 13 Pulse (+0x6c), 14 Sound Set (+0x70), 15 Radius (+0x74),
//                    16 Resist (+0x78), 17 Projectile Lag ms (+0x7c), 18 Play Anims (+0x80), 19 Focus CasterFX (+0x84),
//                    20 "Remove Effect on Cast": letters A/a B/b 2 3 set flags +0x88..+0x8b (remove Effect1A / 1B / 2 / 3
//                    from the caster when the spell lands).
//   speffects.csv -> 0x49231e: 0x141f3f0 + id * 0xa8 (0 < id < 1000). Cols: 1 name, 2 NIF # (+0x40), 3 attach node
//                    (+0x44, 64 chars), 4 Duration ms (+0x84), 5 Rate % (+0x88), 6 Track Angle (+0x8c), 7 Auto Scale
//                    (+0x90), 8 Spin Axis (+0x94, a byte), 9 Angle (+0x98), 10-14 Focus Effect / Freq / Speed / Timeout
//                    / TargetFX (u16s +0x9c..+0xa4).
//   spnifs.csv    -> 0x492707 with base 0 (MonEffectNifs.csv base 10000), 0 < id < 1500: col 2 the file, col 4
//                    'Housing Only' 1 -> phousing/effects/<f>.nif, 2 -> frontiers/nifs/<f>.nif, else effects/<f>.nif.
// Anything the client reads with atoi is a number here (blank = 0).

export type SpellEffectRow = {
  id: number
  name: string
  nifId: number
  nif: string | null // effects/<file>.nif, null when the NIF # names no loaded file
  node: string // attach node ('' none)
  duration: number // ms
  rate: number // percent (the NIF plays at rate / 100)
  track: number // 0 none, 1 the figure's turn, 2 the bone's (with spin)
  autoScale: boolean
  spinAxis: number // 1 X, 2 Y, 3 Z
  angle: number // degrees
  focus: { effect: number; freq: number; speed: number; timeout: number; targetFx: number }
}

export type SpellVisual = {
  id: number
  name: string
  icon: number
  anims: [number, number, number]
  effect1a: number; effect1b: number; effect2: number; effect3: number
  projectile: number; target: number; buildup: number; pulse: number
  soundSet: number; radius: number; resist: number
  projectileLag: number // ms
  playAnims: number
  focusCasterFx: number
  remove: { a: boolean; b: boolean; e2: boolean; e3: boolean }
}

// One CSV line split as the client's reader (0x7312dd / 0x73139c / 0x731355) takes it: commas, with double quotes
// keeping a field's commas.
export function splitCsvLine(line: string): string[] {
  const out: string[] = []
  let cur = '', quoted = false
  for (let i = 0; i < line.length; i++) {
    const ch = line[i]
    if (ch === '"') quoted = !quoted
    else if (ch === ',' && !quoted) { out.push(cur); cur = '' }
    else cur += ch
  }
  out.push(cur)
  return out
}

// atoi: leading spaces, a sign, digits; anything else stops it (';' comment rows give 0).
export const atoi = (s: string | undefined) => {
  const m = /^\s*([+-]?\d+)/.exec(s ?? '')
  return m ? parseInt(m[1], 10) : 0
}

const rows = (text: string) => text.split(/\r?\n/).map(splitCsvLine)
// spells.csv and speffects.csv: past the two heading lines; rows whose id is out of range (';' comments) are skipped
const bodyRows = (text: string) => rows(text).slice(2)

export function parseSpells(text: string): Map<number, SpellVisual> {
  const out = new Map<number, SpellVisual>()
  for (const c of bodyRows(text)) {
    const id = atoi(c[0])
    if (!(id > 0 && id < 20000)) continue
    const n = (i: number) => atoi(c[i])
    const flags = (c[20] ?? '').slice(0, 9) // read into a 10-byte buffer
    out.set(id, {
      id, name: (c[1] ?? '').slice(0, 63), icon: n(2), anims: [n(3), n(4), n(5)],
      effect1a: n(6), effect1b: n(7), effect2: n(8), effect3: n(9),
      projectile: n(10), target: n(11), buildup: n(12), pulse: n(13),
      soundSet: n(14), radius: n(15), resist: n(16), projectileLag: n(17), playAnims: n(18), focusCasterFx: n(19),
      remove: { a: /[Aa]/.test(flags), b: /[Bb]/.test(flags), e2: flags.includes('2'), e3: flags.includes('3') },
    })
  }
  return out
}

// spnifs.csv: NIF # -> the file, with its folder.
export function parseSpellNifs(text: string): Map<number, { file: string; dir: 'effects' | 'phousing/effects' | 'frontiers/nifs' }> {
  const out = new Map<number, { file: string; dir: 'effects' | 'phousing/effects' | 'frontiers/nifs' }>()
  for (const c of rows(text).slice(2)) { // the reader is opened past the two heading lines (0x73154d(.., 2))
    const id = atoi(c[0])
    // the loader stops at the first row without an id in range (0x492707's while condition)
    if (!(id > 0 && id < 1500)) break
    const file = (c[2] ?? '').trim()
    if (!file) continue
    const housing = atoi(c[4])
    out.set(id, { file, dir: housing === 1 ? 'phousing/effects' : housing === 2 ? 'frontiers/nifs' : 'effects' })
  }
  return out
}

export function parseSpellEffects(text: string, nifs: Map<number, { file: string; dir: string }>): Map<number, SpellEffectRow> {
  const out = new Map<number, SpellEffectRow>()
  for (const c of bodyRows(text)) {
    const id = atoi(c[0])
    if (!(id > 0 && id < 1000)) continue
    const n = (i: number) => atoi(c[i])
    const nifId = n(2)
    const nif = nifs.get(nifId)
    out.set(id, {
      id, name: (c[1] ?? '').slice(0, 63), nifId,
      nif: nif && nif.dir === 'effects' ? `${nif.file}.nif` : null,
      node: (c[3] ?? '').slice(0, 63).trim(),
      duration: n(4), rate: n(5), track: n(6), autoScale: n(7) !== 0,
      spinAxis: (n(8) << 24) >> 24, angle: n(9),
      focus: { effect: n(10) & 0xffff, freq: n(11) & 0xffff, speed: n(12) & 0xffff, timeout: n(13) & 0xffff, targetFx: n(14) & 0xffff },
    })
  }
  return out
}

export type SpellVisualTables = { spells: Map<number, SpellVisual>; effects: Map<number, SpellEffectRow> }

export function loadSpellVisualTables(read: (name: string) => string): SpellVisualTables {
  const nifs = parseSpellNifs(read('spnifs.csv'))
  return { spells: parseSpells(read('spells.csv')), effects: parseSpellEffects(read('speffects.csv'), nifs) }
}

// One spells.csv row with every speffects.csv row it names, for the game (game/spelleffects.js).
export function spellVisual(id: number, t: SpellVisualTables): { spell: SpellVisual; effects: Record<number, SpellEffectRow> } | null {
  const spell = t.spells.get(id)
  if (!spell) return null
  const effects: Record<number, SpellEffectRow> = {}
  for (const e of [spell.effect1a, spell.effect1b, spell.effect2, spell.effect3, spell.projectile, spell.target, spell.buildup, spell.pulse, spell.radius, spell.resist, spell.focusCasterFx]) {
    const row = e > 0 ? t.effects.get(e) : undefined
    if (row) effects[e] = row
  }
  // a row's Focus Effect: the pulse 0x43342c fires at the target (game/spelleffects.js focus)
  for (const row of Object.values(effects)) {
    const f = row.focus.effect ? t.effects.get(row.focus.effect) : undefined
    if (f) effects[f.id] = f
  }
  return { spell, effects }
}
