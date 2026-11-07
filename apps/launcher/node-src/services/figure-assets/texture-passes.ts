// The extra texture passes game1127 puts on an item or a classic figure part: the "Multi" skins and the
// environment map.
//
// objects.csv (row loader 0x492af0, record 0xc4 bytes at 0x106a7f0): col 22 'Apply Texture' (+0x24), col 25 'Emblem'
// (+0x32), col 49 'Multi 1' (+0x64), col 50 'Multi 2' (+0x66), col 51 'Env Map' (+0x68), all pskins.csv ids. The
// equip code (0x4229d6) reads them only when Apply Texture is set and the item takes no emblem, then calls
// 0x481c68(apply, multi1, multi2, env), which in this order:
//   env   -> 0x48100a: an NiTextureEffect (0x680f50) on the 'item' node: texture, filter 5 (trilerp), clamp 3 (wrap),
//            type 2 = ENVIRONMENT_MAP, coordinates 2 = SPHERE_MAP; and the integer extra data "Fig_NoShade" = 1.
//   apply -> 0x48114f: the base texture; the material becomes ambient = diffuse = white, emissive = 0.12 white
//            (0x9678b0). Without a BaseTex tint material it attaches the figure shader material (0x48ac47) only
//            when Fig_NoShade is 0, so an env-mapped item is drawn by the fixed-function multitexture pipeline.
//   multi -> 0x481af9 -> 0x49b060 -> 0x49a774: the 'item' node's NiTexturingProperty gets the skin as the map its
//            pskins.csv 'Multi' value names (switch at 0x49a8c0, value via 0x49a75b).
// monsters.csv does the same per classic part (0x4177c3, getter 0x425c02 kind 1 'Multi', 2 'Multi2', 3 'Env Map'),
// with skins.csv 'MULTI'.
//
// The Multi switch: 2 dark map (slot 1, 0x46373d), 3 glow map (slot 4, 0x4636c2), 4 gloss map (slot 3, 0x49b6e9),
// 6 bump map (slot 5: NiTexturingProperty::BumpMap 0x49b647, luma scale 1, luma offset 0, bump matrix
// [0.5 0; 0 0.5]), 7 detail map (slot 2, 0x463769), anything else a decal map (0x678f30). Every map is built with
// UV set 1, WRAP_S_WRAP_T, TRILERP (Map ctor 0x678940 args tex, 1, 3, 5).
export type PassMap = 'dark' | 'glow' | 'gloss' | 'bump' | 'detail' | 'decal'

export function passMap(multi: number): PassMap {
  switch (multi) {
    case 2: return 'dark'
    case 3: return 'glow'
    case 4: return 'gloss'
    case 6: return 'bump'
    case 7: return 'detail'
    default: return 'decal'
  }
}

export type TexturePasses = { maps: { skin: string; map: PassMap }[]; env?: string }

// An objects.csv row's passes, or undefined when the client puts none on it. `skin` looks a pskins.csv id up.
export function objectPasses(row: string[], skin: (id: number) => { name: string; multi?: number } | undefined): TexturePasses | undefined {
  const n = (col: number) => Number(row[col]) || 0
  if (!n(22) || n(25)) return undefined
  const maps: TexturePasses['maps'] = []
  for (const col of [49, 50]) {
    const s = n(col) > 0 ? skin(n(col)) : undefined
    if (s?.name) maps.push({ skin: s.name, map: passMap(s.multi ?? 0) })
  }
  const env = n(51) > 0 ? skin(n(51))?.name || undefined : undefined
  if (!maps.length && !env) return undefined
  return { maps, ...(env ? { env } : {}) }
}
