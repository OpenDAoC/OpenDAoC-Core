// The property and texture-coordinate controllers game1127's Gamebryo plays on a shape, as plain functions of the
// controller time (game/particles.js scaledTime), shared by the spell effects (nifeffect.js, effectbatch.js), the
// monster effects (moneffects.js) and the zone fixtures (zone-viewer/assets.js -> fixtureAnim):
//   - NiMaterialColorController (vtable 0x9097e0, Update 0x6e6d70): the NiPosData keys replace ONE colour of its
//     NiMaterialProperty: target (the u16 at +0x44 & 7; 10.1 files store it, older ones in flags bits 4-6) 0 ambient
//     (+0x24), 1 diffuse (+0x30), 2 specular (+0x3c), 3 self-illumination / emissive (+0x48).
//   - NiAlphaController: the NiFloatData keys are the material alpha.
//   - NiUVController (vtable 0x909548, Update 0x6e1e80): rewrites the shape's UV SET `textureSet` in the geometry
//     data, so every map reading that set moves (the base map too): u = tu (u0 - 0.5) + 0.5 - ou,
//     v = tv (v0 - 0.5) + 0.5 + ov (NiUVData groups: U offset ou, V offset ov, U tiling tu, V tiling tv; applied
//     incrementally against the previous values, which comes to this).
//   - NiTextureTransformController (vtable 0x909880, Update 0x6e74f0 / 0x6e7690): sets ONE member of the map's
//     NiTextureTransform (slot 0 base, 1 dark, 2 detail, 3 gloss, 4 glow; operation 0 translate U, 1 V, 2 rotate,
//     3 scale U, 4 V), creating a default one (0x6a22d0: translate 0, rotate 0, scale 1, centre 0.5, method 0) for a
//     map without. The transform's matrix is 0x6a21c0's (methods 0 and 1 below); the stage's coordinates are that
//     matrix times the (UV-controlled) set's coordinates.
//   - NiLightColorController (vtable 0x909fa0, Update 0x6f2cf0): the NiPosData keys, each clamped to [0, 1], replace the
//     light's diffuse and specular (target bit 0 clear) or its ambient (bit 0 set; diffuse and specular black then).
// Key groups are sampled as the controllers' interpolators do it (0x6dfdc0 floats, 0x6df7a0 colours: linear, Bezier
// with the stored tangents, TCB; zone-viewer/kfinterp.js), not linearly.
import { scaledTime } from './particles.js';
import { sampleKeys } from '../zone-viewer/kfinterp.js';

export const MAP_SLOTS = ['base', 'dark', 'detail', 'gloss', 'glow'];
// the maps the renderer's effect path draws, in its stage order (renderer.js fxXf: base, dark, detail, glow)
export const FX_STAGES = ['base', 'dark', 'detail', 'glow'];

const _v = [0, 0, 0];
const one = (keys, t) => sampleKeys(keys, t, 1, _v)[0];

// A NiMaterialColorController's colour field (0 ambient, 1 diffuse, 2 specular, 3 emissive).
export const colorTarget = (c) => (c.targetColor ?? ((c.flags ?? 0) >> 4)) & 7;

// The colour / alpha controllers on a NiMaterialProperty: { alpha, colors: [ambient, diffuse, specular, emissive] },
// each { c, keys } or null. `ctrls` the property's controller chain, `get` the block lookup.
export function materialControllers(ctrls, get) {
  const colors = [null, null, null, null];
  let alpha = null;
  for (const c of ctrls) {
    if (c.type === 'NiMaterialColorController') {
      const keys = get(c.data)?.keys;
      if (keys?.times?.length) colors[colorTarget(c)] = { c, keys };
    } else if (c.type === 'NiAlphaController' && !alpha) {
      const keys = get(c.data)?.keys;
      if (keys?.times?.length) alpha = { c, keys };
    }
  }
  return { alpha, colors };
}

// A material colour controller's colour at time t (sRGB-stored floats, not clamped above; below 0 is 0).
export function sampleColor(m, t, out = [0, 0, 0]) {
  sampleKeys(m.keys, scaledTime(m.c, t), 3, out);
  for (let i = 0; i < 3; i++) out[i] = Math.max(0, out[i]);
  return out;
}

// NiUVController 0x6e1e80 as an affine map of the set's stored coordinates: [a, b, c, d, e, f] with
// u' = a u + b v + c, v' = d u + e v + f.
export function uvcAffine(data, t, out = new Float32Array(6)) {
  const k = data?.keys ?? [];
  const ou = k[0]?.times?.length ? one(k[0], t) : 0, ov = k[1]?.times?.length ? one(k[1], t) : 0;
  const tu = k[2]?.times?.length ? one(k[2], t) : 1, tv = k[3]?.times?.length ? one(k[3], t) : 1;
  out[0] = tu; out[1] = 0; out[2] = 0.5 * (1 - tu) - ou;
  out[3] = 0; out[4] = tv; out[5] = 0.5 * (1 - tv) + ov;
  return out;
}

// NiTextureTransform's matrix (0x6a21c0) as [m00, m01, m02, m10, m11, m12]; tt = { translate, scale, rotate,
// method, center } (nif.js texDesc). Methods other than 0 / 1 leave the matrix as it was (identity here).
export function textureTransformMatrix(tt, out = new Float32Array(6)) {
  const tu = tt.translate[0], tv = tt.translate[1], su = tt.scale[0], sv = tt.scale[1], cu = tt.center[0], cv = tt.center[1];
  const c = Math.cos(tt.rotate), s = Math.sin(tt.rotate);
  if (tt.method === 0) {
    out[0] = c * su; out[1] = -(s * sv); out[3] = s * su; out[4] = c * sv;
    out[2] = (tu - cu) * c - (tv - cv) * s + cu;
    out[5] = (tv - cv) * c + (tu - cu) * s + cv;
  } else if (tt.method === 1) {
    out[0] = c * su; out[1] = s * su; out[3] = -(s * sv); out[4] = c * sv;
    out[2] = ((tv - cv) * s + (-cu - tu) * c) * su + cu;
    out[5] = (c * (tv - cv) - (-cu - tu) * s) * sv + cv;
  } else { out[0] = 1; out[1] = 0; out[2] = 0; out[3] = 0; out[4] = 1; out[5] = 0; }
  return out;
}

const DEFAULT_TT = { translate: [0, 0], scale: [1, 1], rotate: 0, method: 0, center: [0.5, 0.5] };
const OP_FIELD = [['translate', 0], ['translate', 1], ['rotate'], ['scale', 0], ['scale', 1]];

// The animated texture stages of a shape: for each FX_STAGES map, its UV set's NiUVController, its static
// NiTextureTransform and the NiTextureTransformControllers on it. `tex` the NiTexturingProperty, `texCtrls` its
// controller chain, `uv` the shape's NiUVControllers [{ c, data }]. null when nothing moves or transforms a stage.
export function textureStages(tex, texCtrls, uv, get) {
  let any = false;
  const stages = FX_STAGES.map((name) => {
    const slot = tex?.[name];
    const set = slot?.uvSet ?? 0;
    const u = (uv ?? []).find((x) => x.c.textureSet === set && x.data) ?? null;
    const ttc = [];
    for (const c of texCtrls ?? []) {
      if (c.type !== 'NiTextureTransformController' || c.shaderMap || MAP_SLOTS[c.slot] !== name || c.operation > 4) continue;
      const keys = get(c.data)?.keys;
      if (keys?.times?.length) ttc.push({ c, keys });
    }
    const tt = slot?.transform ?? null;
    if (u || tt || ttc.length) any = true;
    return { set, uv: u, tt, ttc };
  });
  return any ? stages : null;
}

const _tt = { translate: [0, 0], scale: [1, 1], rotate: 0, method: 0, center: [0.5, 0.5] };
const _m = new Float32Array(6), _u = new Float32Array(6);
// One stage's affine [a, b, c, d, e, f] at time t: the texture transform (with its controllers' members) of the
// UV-controlled set. Identity for a stage with neither.
export function stageAffine(st, t, out = new Float32Array(6)) {
  if (st.uv) uvcAffine(st.uv.data, scaledTime(st.uv.c, t), _u);
  else { _u[0] = 1; _u[1] = 0; _u[2] = 0; _u[3] = 0; _u[4] = 1; _u[5] = 0; }
  if (!st.tt && !st.ttc.length) { out.set(_u); return out; }
  const b = st.tt ?? DEFAULT_TT;
  _tt.translate[0] = b.translate[0]; _tt.translate[1] = b.translate[1]; _tt.scale[0] = b.scale[0]; _tt.scale[1] = b.scale[1];
  _tt.rotate = b.rotate; _tt.method = b.method; _tt.center[0] = b.center[0]; _tt.center[1] = b.center[1];
  for (const { c, keys } of st.ttc) {
    const [field, i] = OP_FIELD[c.operation];
    const v = one(keys, scaledTime(c, t));
    if (i == null) _tt[field] = v; else _tt[field][i] = v;
  }
  textureTransformMatrix(_tt, _m);
  out[0] = _m[0] * _u[0] + _m[1] * _u[3]; out[1] = _m[0] * _u[1] + _m[1] * _u[4]; out[2] = _m[0] * _u[2] + _m[1] * _u[5] + _m[2];
  out[3] = _m[3] * _u[0] + _m[4] * _u[3]; out[4] = _m[3] * _u[1] + _m[4] * _u[4]; out[5] = _m[3] * _u[2] + _m[4] * _u[5] + _m[5];
  return out;
}

// An affine [a, b, c, d, e, f] into a column-major mat3 at `o` (the renderer's fxXf / uvTransform layout).
export function affineToMat3(a, out, o = 0) {
  out[o] = a[0]; out[o + 1] = a[3]; out[o + 2] = 0;
  out[o + 3] = a[1]; out[o + 4] = a[4]; out[o + 5] = 0;
  out[o + 6] = a[2]; out[o + 7] = a[5]; out[o + 8] = 1;
  return out;
}

// ---- zone fixtures, items and other buildParts models (zone-viewer/nifmesh.js)
// Gamebryo updates a fixture's controllers with the application time, so every placement of a model shows the same
// state at the same moment: the shape's (own, nifmesh keys it by shape) material is animated once a frame for all of
// its instances (tickNifAnimations, game/play.js). The texture stages go through the renderer's engineFx transforms
// (uvOnly: the effect NIFs' stage alpha rules are not switched on); the colours into the material.

const controllerChain = (o, get) => {
  const out = [];
  for (let c = get(o?.controller), n = 0; c && n < 32; c = get(c.next), n++) out.push(c);
  return out;
};

const live = new Set();
let animIds = 0;

// What a shape animates or transforms, or null. `o` the NiTriShape / NiTriStrips, `props` its inherited properties.
export function shapeAnimation(o, props, get) {
  const uv = controllerChain(o, get).filter((c) => c.type === 'NiUVController').map((c) => ({ c, data: get(c.data) }));
  const tex = props.NiTexturingProperty;
  const stages = textureStages(tex, tex ? controllerChain(tex, get) : [], uv, get);
  const matProp = props.NiMaterialProperty;
  const mc = matProp ? materialControllers(controllerChain(matProp, get), get) : null;
  const colors = mc && (mc.alpha || mc.colors.some(Boolean)) ? mc : null;
  if (!stages && !colors) return null;
  return new ShapeAnimation(stages, colors, tex);
}

const _a6 = new Float32Array(6), _c3 = [0, 0, 0];
export class ShapeAnimation {
  constructor(stages, colors, tex) {
    this.stages = stages;
    this.colors = colors;
    this.tex = tex;
    this.material = null; // the first material attached (the model's own)
    // only static texture transforms: set once
    this.moving = !!colors || !!stages?.some((s) => s.uv || s.ttc.length);
  }

  // Gives `material` its own draw identity and stage transforms, and (when something moves) ticks it. A copy of an
  // attached material (a figure part's per-figure material, zone-viewer/mobs.js) is attached again with `copy`: its own
  // stage transforms and draw identity, ticked with the rest.
  attach(material, copy = false) {
    const ud = material.userData;
    if (ud.nifAnim && !copy) return;
    if (!this.material) this.material = material;
    ud.nifAnim = ++animIds;
    if (this.stages) {
      const t = this.tex;
      const xf = new Float32Array(36);
      for (let i = 0; i < 4; i++) xf.set([1, 0, 0, 0, 1, 0, 0, 0, 1], i * 9);
      ud.engineFx = { sets: new Int32Array([t?.dark?.uvSet ?? 0, t?.detail?.uvSet ?? 0, t?.glow?.uvSet ?? 0]), xf, uvOnly: true };
    }
    if (this.colors?.colors[0] && ud.classicMat) ud.classicMat = { ...ud.classicMat };
    this.apply(material, 0);
    if (!this.moving) return;
    const rec = { ref: new WeakRef(material), anim: this };
    live.add(rec);
    material.addEventListener?.('dispose', () => live.delete(rec));
  }

  update(t) { if (this.material) this.apply(this.material, t); }

  apply(m, t) {
    const fx = m.userData.engineFx;
    if (this.stages && fx) for (let i = 0; i < 4; i++) affineToMat3(stageAffine(this.stages[i], t, _a6), fx.xf, i * 9);
    const mc = this.colors;
    if (!mc) return;
    if (mc.alpha) m.opacity = Math.max(0, Math.min(1, one(mc.alpha.keys, scaledTime(mc.alpha.c, t))));
    const [amb, dif, , em] = mc.colors;
    if (em && m.emissive) m.emissive.setRGB(...sampleColor(em, t, _c3), 'srgb');
    if (dif && m.color) m.color.setRGB(...sampleColor(dif, t, _c3), 'srgb');
    if (amb && m.userData.classicMat) m.userData.classicMat.ambient = sampleColor(amb, t, [0, 0, 0]);
  }
}

// ---- NiLightColorController (0x6f2cf0) on a zone fixture's own lights (nifmesh.js nifLights)

// Its target: the u16 the file stores (10.1.0.2 on), else what 0x6f2ee0 takes from the flags as 0x67c7e0 converted them
// (below 10.1.0.1 the bits from 4 up move up one): (converted & 0x7e0) >> 5. Bit 0: 1 ambient, 0 diffuse + specular.
export function lightColorTarget(c) {
  if (c.targetColor != null) return c.targetColor;
  const f = c.flags ?? 0;
  return ((((f & 0xfff0) << 1) | (f & 0xf)) & 0x7e0) >> 5;
}

// The controller's colour at application time t: each component clamped to [0, 1]. Inactive controllers (flags bit 3
// clear) are skipped by 0x6e03c0: null.
export function lightColorAt(c, keys, t, out = [0, 0, 0]) {
  if (!((c.flags ?? 0) & 8) || !keys?.times?.length) return null;
  sampleKeys(keys, scaledTime(c, t), 3, out);
  for (let i = 0; i < 3; i++) out[i] = Math.min(1, Math.max(0, out[i]));
  return out;
}

// Ticks the colours of one nifLights record: `anims` [{ i (its slot in col), c, keys, dim }]. An ambient target leaves
// the D3D light's diffuse black; the per-light ambient term is not drawn by the engine renderer (no fixture has one).
export function trackLightColors(nl, anims) {
  const rec = { ref: new WeakRef(nl), anim: { update(t) {
    for (const a of anims) {
      const v = lightColorAt(a.c, a.keys, t, _c3);
      if (!v) continue;
      const amb = lightColorTarget(a.c) & 1;
      for (let k = 0; k < 3; k++) nl.col[a.i * 3 + k] = amb ? 0 : v[k] * a.dim;
    }
  } } };
  rec.anim.update(0);
  live.add(rec);
  return rec;
}

// One frame of every live shape animation at application time `t` (seconds).
export function tickNifAnimations(t) {
  for (const rec of live) {
    const m = rec.ref.deref();
    if (!m) { live.delete(rec); continue; }
    try { if (rec.anim.apply) rec.anim.apply(m, t); else rec.anim.update(t); } catch (e) { live.delete(rec); console.warn('nif animation stopped', e); }
  }
}
export const liveNifAnimations = () => live.size;
