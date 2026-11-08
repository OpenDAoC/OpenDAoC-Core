// Spell sound sets as game1127 loads and plays them (sounds/ folder, beside the sound table of ui-art.ts soundTable).
//   Loader 0x454190 (sound init) -> 0x454a95(path, table, max id, kinds, named): <exp>_spells.csv (ToA_spells.csv /
//   CC_spells.csv by the expansion, the [0x99db5c + exp * 0x38] name) into 0xaaaf28, max id 100, 8 kinds: a row is
//   0xac bytes (id x 0xac): the name (32 chars, +0) and 8 sound handles (+0x20 + kind x 4 -> 0xaaaf48). ';' lines are
//   skipped; the first row whose id is not 1..100 ends the file. Each handle is the name's lookup 0x554902 through the
//   sound structures: sounds (+0x78, cc_sounds.csv 'sound ID' column), groups (+0xa0, cc_groups.csv), queues (+0xc8,
//   cc_queues.csv), loops (+0xf0, cc_loops.csv), mp3s (+0x50); a name found nowhere is 0 (nothing plays).
//   Kinds (spells.csv 'Sound Set' -> 0x4547d9(kind, x, y, z, delay ms) at [0xaaaf48 + (set x 0x2b + kind) x 4]):
//     0 gather, 1 shape, 2 cast, 3 travel, 4 hit, 5 miss, 6 resisted, 7 fizzle (the CSV's own heading). game1127
//     plays 0 / 1 / 2 from the cast (0x42629d) and 4 / 5 from the landing (0x412f8d); 3, 6 and 7 are loaded, never
//     played.
//   A sound (0x556d2e): rate and volume each a value or a 'low-high' range picked at random (0x557bac), '*' = the
//   s_default row ('#,0,s_default,,rate,vol,pan,offset,r1,r2'), offset ms (0x559558, a range too) before it starts.
//   A group (0x55709b): one member at random (0x559558(0, count)); 's_null' or an unknown member is silence.
//   '*NN' repeats the previous member's name with its trailing number replaced.
//   A queue (0x557164): its members one after the other, `interval` ms apart ('-1' end to end; 's_silence(n)' a
//   spacer of n ms). Not traced instruction by instruction: approx.

export type SoundRow = { file: string; rate: string; vol: string; offset: string; r1: number; r2: number }
export type SoundStruct =
  | { type: 'sound'; rows: SoundRow[] }
  | { type: 'group'; members: string[] }
  | { type: 'queue'; members: string[]; interval: string }
export type SpellSoundSet = { id: number; name: string; kinds: string[] }

export const SPELL_SOUND_KINDS = ['gather', 'shape', 'cast', 'travel', 'hit', 'miss', 'resisted', 'fizzle'] as const

// The client's CSV split (0x731da4): commas, double quotes keep a field's commas.
export function splitCsv(line: string): string[] {
  const out: string[] = []
  let cur = '', quoted = false
  for (const ch of line) {
    if (ch === '"') quoted = !quoted
    else if (ch === ',' && !quoted) { out.push(cur); cur = '' }
    else cur += ch
  }
  out.push(cur)
  return out
}

const lines = (text: string) => text.split(/\r?\n/)

// A sound set file as 0x454a95(path, table, max id, kinds, named) reads it: id, name, then `kinds` structure names.
// ';' lines are skipped; the first row whose id is not 1..max ends the file. The sound init 0x454190 loads:
//   <exp>_creatures.csv -> 0xaaf308, max 250, 25 kinds (a field starting with a digit is kept as a number, atol: the
//     'unarmed set' column, a weapons set id); <exp>_weapons.csv -> 0xab9bb0, max 50, 23 kinds; <exp>_spells.csv ->
//     0xaaaf28, max 100, 8 kinds (also events 20 x 7, interface 20 x 3, doors 30 x 2, music 50 x 1).
export function parseSoundSets(text: string, max: number, kinds: number): Map<number, SpellSoundSet> {
  const out = new Map<number, SpellSoundSet>()
  for (const line of lines(text)) {
    if (line.startsWith(';')) continue
    if (!line.trim()) break // fgets ends; an empty line has id 0 and ends the loader too
    const c = splitCsv(line)
    const id = parseInt(c[0], 10)
    if (!(id >= 1 && id <= max)) break
    out.set(id, { id, name: (c[1] ?? '').slice(0, 31), kinds: Array.from({ length: kinds }, (_, k) => (c[2 + k] ?? '').trim()) })
  }
  return out
}

// <exp>_spells.csv: id, name, then the 8 kinds' structure names
export function parseSpellSoundSets(text: string): Map<number, SpellSoundSet> {
  return parseSoundSets(text, 100, 8)
}

// Weapon sound set kinds (<exp>_weapons.csv headings; 0x4546ab(kind) plays [0xab9bd0 + (set x 0x2b + kind) x 4]):
// the melee port uses 5 use, 6 style use, 9 hits body light, 10 hits body medium, 11 style hits body, 16 parried,
// 17 blocked (0x405c5d / 0x405a62 / 0x40580b).
export const WEAPON_SOUND_KINDS = 23
export const WEAPON_SOUND_MAX = 50
// Creature sound set kinds (<exp>_creatures.csv; 0x45476c(kind) plays [0xaaf328 + (set x 0x2b + kind) x 4]): 0 attack
// vocal, 1 / 2 / 3 light / medium / heavy pain vocal, 4 death, 5 evade, ..., 14 'unarmed set' (a weapons set id),
// 15-24 misc01-10 (22 misc08: the horse whistle emote, 0x413949).
export const CREATURE_SOUND_KINDS = 25
export const CREATURE_SOUND_MAX = 250

// cc_sounds.csv rows: ',id,name,file,rate,vol,pan,offset,r1,r2,...' ('*' = the s_default row's value)
export function parseSoundRows(text: string): Map<string, SoundRow[]> {
  const out = new Map<string, SoundRow[]>()
  let def = { rate: '1', vol: '1', offset: '0', r1: '0', r2: '1000' }
  for (const line of lines(text)) {
    const c = splitCsv(line)
    if (c[0] === '#' && c[2] === 's_default') def = { rate: c[4] || '1', vol: c[5] || '1', offset: c[7] || '0', r1: c[8] || '0', r2: c[9] || '1000' }
    if (c[0] !== '' || !c[2] || !c[3]) continue
    const v = (x: string | undefined, d: string) => (!x || x.trim() === '*' ? d : x.trim())
    const row: SoundRow = { file: c[3].trim().replace(/\.wav$/i, ''), rate: v(c[4], def.rate), vol: v(c[5], def.vol), offset: v(c[7], def.offset), r1: +v(c[8], def.r1) || 0, r2: +v(c[9], def.r2) || 0 }
    const key = c[2].trim().toLowerCase()
    const list = out.get(key) ?? []
    list.push(row)
    out.set(key, list)
  }
  return out
}

// A member list: 'a_01, *02, *03' -> a_01, a_02, a_03
export function expandMembers(list: string): string[] {
  const out: string[] = []
  for (const raw of list.split(',')) {
    const m = raw.trim()
    if (!m) continue
    const star = /^\*(\d+)$/.exec(m)
    if (star && out.length) out.push(out[out.length - 1].replace(/\d+$/, '') + star[1])
    else out.push(m)
  }
  return out.slice(0, 16)
}

// cc_groups.csv ',name,"members",repeat,...' and cc_queues.csv ',name,"members",interval,repeat,...'
export function parseStructs(groups: string, queues: string): Map<string, SoundStruct> {
  const out = new Map<string, SoundStruct>()
  for (const line of lines(groups)) {
    const c = splitCsv(line)
    if (c[0] !== '' || !c[1]?.trim() || !c[2]) continue
    out.set(c[1].trim().toLowerCase(), { type: 'group', members: expandMembers(c[2]) })
  }
  for (const line of lines(queues)) {
    const c = splitCsv(line)
    if (c[0] !== '' || !c[1]?.trim() || !c[2]) continue
    out.set(c[1].trim().toLowerCase(), { type: 'queue', members: expandMembers(c[2]), interval: (c[3] ?? '').trim() || '0' })
  }
  return out
}

// Every structure a set's names reach (groups and queues name further structures), by lower-case name.
export function resolveSpellSounds(sets: Map<number, SpellSoundSet>, sounds: Map<string, SoundRow[]>, structs: Map<string, SoundStruct>): Record<string, SoundStruct> {
  const out: Record<string, SoundStruct> = {}
  const visit = (name: string, depth: number) => {
    const key = name.toLowerCase()
    if (!key || key in out || depth > 8) return
    const rows = sounds.get(key)
    if (rows) { out[key] = { type: 'sound', rows }; return }
    const s = structs.get(key)
    if (!s) return
    out[key] = s
    if (s.type !== 'sound') for (const m of s.members) visit(m.replace(/^s_silence\(\d+\)$/i, ''), depth + 1)
  }
  for (const set of sets.values()) for (const k of set.kinds) visit(k, 0)
  return out
}
