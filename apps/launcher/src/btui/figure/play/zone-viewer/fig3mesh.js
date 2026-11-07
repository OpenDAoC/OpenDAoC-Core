// Puts a Catacombs ("fig3") figure together: its skeleton NIF (figures/fig3/sfigNNN.mpk) and one NIF per part
// (figures/fig3/figNNN.mpk). A part holds a single skinned shape whose NiSkinInstance bone refs all point at its
// own root; the bones it binds to are named, in the same order, by its "bonelist" NiStringsExtraData. Joined
// into one block list with those names resolved to the skeleton's nodes, the figure skins, poses and animates
// like a classic figure NIF (figureanim.js createAnimator, nifmesh.js buildParts).
//
// Skinning works out to the classic formula: each bone's skin transform (NiSkinData) already takes the shape's
// own offset into account (bone world x skin transform = the shape's bind-pose transform), so parts are posed in
// the skeleton's model space and the overall NiSkinData transform is not needed.
import { INVALID_REF } from './nif.js';

const REF_FIELDS = ['children', 'properties', 'effects', 'extra', 'controller', 'data', 'skin', 'next', 'target', 'skeletonRoot', 'lodData', 'pixelData'];
const TEXTURE_SLOTS = ['base', 'dark', 'detail', 'gloss', 'glow', 'bump', 'decal0'];

const lower = (s) => (s || '').trim().toLowerCase();

// A copy of NIF `nif` (a fig3 part, or a merged figure) with morph targets laid into its shapes: each shape with a
// NiGeomMorpherController over a relative NiMorphData gets vertices = base + sum(weight x target) for the targets
// `weightsFor(props, count, shape)` (a Map target -> weight) picks, where props is the text of its "UserPropBuffer"
// NiStringExtraData (game/fig3.js parseHairMorphs; undefined without one), count the number of targets and shape the
// block index. As game1127's morph engine draws it (0x6e0d20: positions only, normals kept). The parsed (cached) NIF
// is left alone.
export function bakeMorphs(nif, weightsFor) {
  let blocks = null;
  for (const shape of nif.blocks) {
    if (!shape?.shape || shape.data == null) continue;
    const ctrl = nif.blocks[shape.controller];
    const md = ctrl?.type === 'NiGeomMorpherController' ? nif.blocks[ctrl.data] : null;
    const data = nif.blocks[shape.data];
    if (!md?.morphs?.length || !md.relative || !data?.vertices) continue;
    const props = (shape.extra || []).map((r) => nif.blocks[r]).find((b) => b?.type === 'NiStringExtraData' && /^userpropbuffer$/i.test(b.name || ''));
    const weights = weightsFor(props?.value, md.morphs.length, shape.index);
    if (!weights?.size) continue;
    blocks ??= nif.blocks.slice();
    blocks[shape.data] = { ...data, vertices: morphVertices(data.vertices, md.morphs, weights) };
  }
  return blocks ? { ...nif, blocks } : nif;
}

// base + sum(weight x morphs[k]) over `weights` (Map k -> weight), into `out` (a new array by default).
export function morphVertices(base, morphs, weights, out = null) {
  const v = out ?? new Float32Array(base.length);
  v.set(base);
  for (const [k, w] of weights) {
    const t = morphs[k];
    if (!t || !w) continue;
    for (let i = 0, n = Math.min(v.length, t.length); i < n; i++) v[i] += w * t[i];
  }
  return v;
}

// The morph data of shape block `shape` of `nif`: { base, morphs } (relative NiMorphData only), or null.
export function shapeMorphs(nif, shape) {
  const b = nif.blocks[shape];
  const ctrl = b ? nif.blocks[b.controller] : null;
  const md = ctrl?.type === 'NiGeomMorpherController' ? nif.blocks[ctrl.data] : null;
  const data = b ? nif.blocks[b.data] : null;
  if (!md?.morphs?.length || !md.relative || !data?.vertices) return null;
  const props = (b.extra || []).map((r) => nif.blocks[r]).find((x) => x?.type === 'NiStringExtraData' && /^userpropbuffer$/i.test(x.name || ''));
  return { base: data.vertices, morphs: md.morphs, props: props?.value };
}

// `parts`: parsed part NIFs. Returns { header, version, blocks, roots, partOf } where partOf maps every block
// index of a part to its position in `parts`. Throws when a part binds to a bone the skeleton lacks.
export function mergeFig3(skeleton, parts) {
  const blocks = skeleton.blocks.slice();
  const roots = skeleton.roots.slice();
  const partOf = new Map();
  const nodes = new Map();
  for (const b of skeleton.blocks) {
    const name = lower(b.name);
    if (name && b.children && !nodes.has(name)) nodes.set(name, b.index);
  }
  parts.forEach((nif, which) => {
    const offset = blocks.length;
    const shift = (ref) => (ref == null || ref === INVALID_REF ? ref : ref + offset);
    const shifted = nif.blocks.map((b) => {
      const o = { ...b, index: b.index + offset };
      for (const k of REF_FIELDS) {
        if (Array.isArray(o[k])) o[k] = o[k].map(shift);
        else if (typeof o[k] === 'number') o[k] = shift(o[k]);
      }
      for (const k of TEXTURE_SLOTS) if (o[k]?.source != null) o[k] = { ...o[k], source: shift(o[k].source) };
      return o;
    });
    for (const shape of nif.blocks) {
      if (!shape.shape || shape.skin == null || shape.skin === INVALID_REF) continue;
      const skin = shifted[shape.skin];
      const original = nif.blocks[shape.skin];
      if (!skin || !original) continue;
      // Most parts name their bones in a "bonelist"; some (hair, helmets) carry a copy of the skeleton and point
      // at its nodes, whose names are the skeleton's.
      const list = (shape.extra || []).map((r) => nif.blocks[r]).find((b) => b?.type === 'NiStringsExtraData');
      const names = list ? list.values : original.bones.map((r) => nif.blocks[r]?.name);
      if (names.some((n) => !n)) throw new Error('fig3 part bone without a name');
      const bones = names.map((name) => {
        const i = nodes.get(lower(name));
        if (i == null) throw new Error(`fig3 part bone "${name}" is not in the skeleton`);
        return i;
      });
      if (bones.length !== skin.bones.length) throw new Error(`fig3 part names ${bones.length} bones for ${skin.bones.length}`);
      skin.bones = bones;
      skin.skeletonRoot = skeleton.roots[0] ?? 0;
    }
    for (const b of shifted) { blocks.push(b); partOf.set(b.index, which); }
    for (const r of nif.roots) roots.push(shift(r));
  });
  return { header: skeleton.header, version: skeleton.version, blocks, roots, partOf };
}
