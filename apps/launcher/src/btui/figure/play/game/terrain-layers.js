// How game1127 draws a terrain patch from its splat layers (ter###.mpk textures.csv + patchXXYY-NN.dds), as data
// the Game module's near-ground blend (terrain-detail.js, engine renderer dLayers) and the offline dump
// (scripts/real-client/terrain-stack.ts) share. Everything here is read off game1127.dll:
//
// - textures.csv (parser 0x5830e8): patch x, patch y, name, rotate, u translate, v translate, u scale, v scale,
//   visible, num tiles (default 256), tileable (default 1). Layer fields: +0x34 u/+0x38 v translate, +0x3c rotate,
//   +0x40/+0x44 u/v scale, +0x48 tileable, +0x4c num tiles.
// - Layer textures: frontiers/, phousing/, tutorial/zones/TerrainTex/<name>.dds, then zones/TerrainTex/ - in that
//   order for every zone (0x584266, strings 0x9592c8/0x9592a8/0x959288/0x9592ec).
// - Layer i's mask is patchXXYY-<i/3>.dds (0x584446: i * 1/3 truncated, format 0x9591cc).
// - Vertex UVs (0x57f1d0..0x57f3c5): one zone-wide UV (patch/8 + local/512, so 0..1 across the eight patches);
//   each layer's set is that times num tiles when num tiles > 1, else the zone UV itself. So a layer repeats
//   num tiles times across the zone, num tiles / 8 times across a patch.
// - Per-layer texture transform (0x58548e..0x585597): none when rotate, translate are 0 and scale 1; otherwise
//   D3DXMatrixTransformation(scale (u scale, v scale, 1), rotation about z by `rotate`) with the translation added
//   to _31/_32, TEXTURETRANSFORMFLAGS = COUNT2. Tileable -> WRAP addressing, else CLAMP (0x5855a4).
// - Passes (0x5853dd..0x585739): six layers a pass, samplers s1 s2 s3 s5 s6 s7 with the masks in s0 (mask of the
//   pass's second layer) and s4 (of its fourth). Pass 0 is opaque: its first layer covers everything, the others
//   lerp in by channel y, z of s0 then x, y, z of s4 (ps 6fc1ddb66acdb164 / 8801705609ec7b0f / cf19a451d8d1aaaf),
//   which is channel i % 3 of mask i / 3. A later one-layer pass (ps 0bb590737ef2025a: colour s1, alpha s0.x) is
//   alpha blended SRCALPHA/INVSRCALPHA, i.e. lerps in by channel x of its own mask - again channel i % 3 of mask
//   i / 3. Nothing is skipped: a non-tiling layer (num tiles 1, e.g. CamHills-Small) is drawn too, clamped, once
//   across the zone, where its mask says.
// The result is multiplied by the vertex diffuse (lighting) in the program.
export const PATCH = 8192; // world units per patch
export const PATCHES = 8; // patches across a zone (the vertex UV's 1/8 and 1/512, 0x9674f4 / 0x9678c8)
export const LAYERS_PER_PASS = 6;
const SAMPLERS = [1, 2, 3, 5, 6, 7];

// Mip LOD bias the device has on a terrain sampler. The terrain stages set only address / MAG / MIN / MIP filter
// (0x585cdb, 0x585304), never D3DSAMP_MIPMAPLODBIAS, and the render state manager only ever SETS sampler states
// (cached per stage, 0x6a06c0; nothing restores them after a pass: the restore 0x6a0740 has no callers). The figure
// shaders' base constructors put MIPMAPLODBIAS -0.5 (0xbf000000) on stages 0-6 (0x4aa242 (0, 7) from 0x4a948a:
// vs_MaterialEnvShader1x / ps_Material*Shader1x / Hair / Head; 0x49c75b, 7 stages, from 0x49c584: vs_SkinBody /
// SkinFace / Cloak), and -0.5 is the only value any code writes to that state. So once a figure has drawn, terrain
// samplers s0-s6 sample half a mip sharper and s7 (the sixth layer of a pass) at 0. MEASURED 2026-10-12 (Mularn
// real-e vs web-e, 800-1300 units): dirt1 / DarkGrass3 / grassdry ground (s2 s3 s5) real/ours band amplitude
// x 1.2-2.0, y 1.03 -> 1.65 toward Nyquist = what an offline trilinear sim gives for bias -0.5 (anisotropic
// filtering would give x 4-13); the stones ground (s7) 0.9-1.1, i.e. unbiased.
export const FIGURE_LOD_BIAS = -0.5;
export function layerLodBias(i) {
  return SAMPLERS[i % LAYERS_PER_PASS] <= 6 ? FIGURE_LOD_BIAS : 0;
}

// A textures.csv row (as terrain-paint.ts patchLayers returns it) with the client's defaults.
export function layerRow(l) {
  return {
    name: l.name,
    count: l.count ?? 256,
    rotate: l.rotate ?? 0,
    uTranslate: l.uTranslate ?? 0,
    vTranslate: l.vTranslate ?? 0,
    uScale: l.uScale ?? 1,
    vScale: l.vScale ?? 1,
    tileable: l.tileable ?? true,
    visible: l.visible ?? true,
  };
}

// The 2x3 texture matrix (row-vector D3D convention: [u v 1] x M) a layer's stage gets, or the identity.
export function layerTransform(l) {
  const r = layerRow(l);
  if (!r.rotate && !r.uTranslate && !r.vTranslate && r.uScale === 1 && r.vScale === 1) return [1, 0, 0, 1, 0, 0];
  // D3DXMatrixTransformation with scaling S and rotation R (quaternion about +z): M = S * R, then + translation.
  const c = Math.cos(r.rotate), s = Math.sin(r.rotate);
  return [r.uScale * c, r.uScale * s, -r.vScale * s, r.vScale * c, r.uTranslate, r.vTranslate].map((v) => v + 0); // no -0
}

// Texture coordinates of layer `l` at zone UV (zu, zv) (0..1 across the zone's eight patches).
export function layerUv(l, zu, zv) {
  const r = layerRow(l);
  const n = r.count > 1 ? r.count : 1;
  const u = zu * n, v = zv * n;
  const m = layerTransform(r);
  return [u * m[0] + v * m[2] + m[4], u * m[1] + v * m[3] + m[5]];
}

// The same as an affine map of the patch-local UV (0..1 across patch px, py; v down the rows like the masks):
// layer uv = [pu pv] x [a0 a1; a2 a3] + o, i.e. u = pu*a0 + pv*a2 + o0, v = pu*a1 + pv*a3 + o1. For a tiling layer
// the offset is reduced to 0..1 (the texture repeats with period 1), which keeps it exact in float32.
export function layerUvAffine(l, px, py) {
  const r = layerRow(l);
  const n = (r.count > 1 ? r.count : 1) / PATCHES; // zone uv * num tiles = (patch + local) * n
  const m = layerTransform(r);
  const a = [m[0] * n, m[1] * n, m[2] * n, m[3] * n];
  const bu = px * n, bv = py * n;
  let o = [bu * m[0] + bv * m[2] + m[4], bu * m[1] + bv * m[3] + m[5]];
  if (r.tileable) o = o.map((v) => v - Math.floor(v));
  return { a, o, clamp: !r.tileable };
}

// The stack the native program draws for one patch: per layer its sampler/pass, mask file and channel (-1 = the
// first layer of pass 0, which covers everything), addressing and repeats across a patch.
export function nativeLayerStack(rows) {
  const layers = rows.map((row, i) => {
    const r = layerRow(row);
    const pass = Math.floor(i / LAYERS_PER_PASS), k = i % LAYERS_PER_PASS;
    const n = r.count > 1 ? r.count : 1;
    const m = layerTransform(r);
    return {
      ...r,
      index: i,
      pass,
      sampler: SAMPLERS[k],
      lodBias: layerLodBias(i),
      mask: i === 0 ? -1 : Math.floor(i / 3),
      channel: i === 0 ? -1 : i % 3,
      wrap: !!r.tileable,
      transform: m,
      // repeats across one patch along u and v (length of the transformed axis)
      repeatsPerPatch: [Math.hypot(m[0], m[1]) * n / PATCHES, Math.hypot(m[2], m[3]) * n / PATCHES].map((v) => +v.toFixed(4)),
    };
  });
  return { layers, passes: Math.ceil(rows.length / LAYERS_PER_PASS) };
}

// ---- which ground a cell draws, and with which texture (game1127 2026-10-12 RE) ----
//
// Every terrain cell (one 8192 patch) is first built with its baked LOD picture (0x57be63 -> LoadLODTextures
// 0x57c263 with 'lod' = 1). With Atlantis terrain ([0x104a754] == 0: option 'Atlantis Terrain' (0xf966ec, choices
// 0x997de8) and terrain support [0x104c258], 0x442b78) that picture is lodXX-YY.dds from lod###.mpk (else tex###.mpk
// tex / bmp, the classic one; user.dat forcelodtextures [0x1495814] forces lod in classic mode too). Both are loaded
// with FormatPrefs { PIX_DEFAULT, mip NO, ALPHA_DEFAULT } (0x57c263: 6, 0, 3 -> 0x677330), and the lod / tex DDS files
// carry one level (a BMP gets none generated either: NiDevImageConverter 0x687630 only builds mips when asked), so the far
// ground is plain bilinear, no mip chain at all. Then once a second (0x57deb4, with the streaming 0x57d933) every
// cell within Chebyshev distance 1 of the player's cell gets its splat layers (LoadLODTextures with 'lod' = 0 ->
// 0x584266) and keeps them (flag [0xf8d40c + slot * 0x18]) until the cell is unloaded (d >= 4; 0x57be63 clears the
// flag when the slot is reused). There is no distance fade: the splat covers the whole cell, edge to edge.
export const SPLAT_DISTANCE = 1;
export const SPLAT_DROP_DISTANCE = 4;

// What a cell's splat should do at Chebyshev distance d from the player's cell: 'on', 'off' or 'keep'.
export function splatAction(d, on) {
  if (d <= SPLAT_DISTANCE) return on ? 'keep' : 'on';
  if (d >= SPLAT_DROP_DISTANCE) return on ? 'off' : 'keep';
  return 'keep';
}

// The baked far-ground pictures a zone draws: `data.lodTiles` (lod###.mpk) with Atlantis terrain, else (classic, or a
// zone without a lod archive) `data.tiles` (tex###.mpk). Returns { kind: 'lod' | 'tile', tiles } where kind is the API
// route ('zone/<id>/<kind>/<x>/<y>.<ext>'); per cell a DDS is preferred to a BMP, as the client tries .dds first.
export function farTiles(data, atlantis = true) {
  const lod = atlantis && data.lodTiles?.length ? data.lodTiles : null;
  const list = lod ?? data.tiles ?? [];
  const tiles = new Map();
  for (const t of list) {
    const key = `${t.x},${t.y}`;
    if (!tiles.has(key) || t.ext === 'dds') tiles.set(key, t);
  }
  return { kind: lod ? 'lodtile' : 'tile', tiles };
}
