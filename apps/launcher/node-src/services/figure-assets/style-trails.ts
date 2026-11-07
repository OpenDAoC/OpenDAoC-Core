// Weapon swing trails as game1127 reads them (the client side is game/combatfx-rules.js and game/swingtrail.js).
//   styles.csv    -> 0x493bec: 0x1405db0 + id * 0x68 (0 < id < 1000). Cols: 1 name (+0x00, 64 chars), 2 Icon (+0x40),
//                    3 Animation (+0x44, an anims.csv heading index replacing the swing, 0x405417), 4 Imagenum (+0x48,
//                    the trail texture: a stylemap.csv id), 5 Duration ms (+0x4c, how long the trail lives), 6 Buildup
//                    ms (+0x50, how long it grows), 7-9 Red / Green / Blue (+0x54..+0x5c), 10 Hit Effect (+0x60),
//                    11 'anytime style' (+0x64, a bool: the style takes the weapon type's generic style, 0x4053ca).
//                    A trail field of 0 keeps the client's default (0x405c5d: image 3, 1000 ms, 200 ms, 255 255 255).
//   stylemap.csv  -> 0x491d16: id (1..49), name, file (folder stylemap/, 0x731141 kind 0xd) -> 0x47db33 loads the
//                    texture into the texturing property 0x1faf6b8[id] (filter 2, clamp 0: 0x4637f3 / 0x463795).
import { splitCsv } from './spell-sounds.ts'

export type StyleTrail = { imagenum: number; duration: number; buildup: number; rgb: [number, number, number]; anim: number; anytime: boolean }
export type StyleTrails = { styles: Record<number, StyleTrail>; maps: Record<number, string> }

const rows = (text: string) => text.split(/\r?\n/).map(splitCsv)

export function parseStyleTrails(styles: string, stylemap: string): StyleTrails {
  const out: StyleTrails = { styles: {}, maps: {} }
  for (const c of rows(styles)) {
    const id = Number(c[0])
    if (!(id > 0 && id < 1000) || !/^\d+$/.test((c[0] ?? '').trim())) continue
    const n = (i: number) => Number(c[i]) || 0
    out.styles[id] = { anim: n(3), imagenum: n(4), duration: n(5), buildup: n(6), rgb: [n(7), n(8), n(9)], anytime: n(11) !== 0 }
  }
  for (const c of rows(stylemap)) {
    const id = Number(c[0])
    const file = (c[2] ?? '').trim()
    if (id > 0 && id < 50 && file) out.maps[id] = file
  }
  return out
}
