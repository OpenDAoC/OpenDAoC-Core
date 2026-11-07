// The node controllers game1127's Gamebryo runs on a zone fixture or world object (windmill sails, water wheels, flags
// on keyframes, the root halls' NiVisController lights) on the application clock, as it updates every placed clone with
// the same time: every placement of a model shows the same state at the same moment.
//   - NiKeyframeController Update 0x6e0650: nothing unless active (0x6e03c0: flags bit 3); then the controller's scaled
//     time (0x67c130: t x frequency + phase, loop / reverse / clamp over [start, stop]) samples the rotation keys
//     (0x6df1a0: slerp / squad / XYZ), the translation keys (0x6df7a0) and the scale keys (0x6dfdc0, |scale|) into the
//     node's local transform; a group without keys leaves that part of the node as it was (zone-viewer/kfinterp.js).
//   - NiVisController: the last visibility key at or before the scaled time culls the node (and what is under it).
// A controller that is active but whose keys never change (1380 of the zone fixtures' 3800) only sets the node once,
// so it is folded into the static transform; a moving one (windmill.nif, k_fish, the Darkness Falls doors' torches...)
// makes the parts under it `part.motion` (PartMotion). The game places those parts per frame: an instanced fixture's
// instances (trackInstances: root x motion, written only when the motion or the LOD selection changed) or a world
// object's mesh (trackMotion). Particles: fixture-particles.js.
import * as THREE from '../engine/three.js';
import { sampleEuler, sampleFloat, sampleKeys, sampleRotation } from '../zone-viewer/kfinterp.js';
import { scaledTime } from './particles.js';

const active = (c) => !!c && ((c.flags ?? 0) & 8) !== 0;

const varies = (keys, size) => {
  if (!keys?.times?.length || keys.times.length < 2) return false;
  const v = keys.values;
  for (let i = size; i < v.length; i++) if (Math.abs(v[i] - v[i % size]) > 1e-6) return true;
  return false;
};

const fileMatrix = (o) => {
  const r = o.rotation, t = o.translation, s = o.scale || 1;
  return new THREE.Matrix4().set(r[0] * s, r[1] * s, r[2] * s, t[0], r[3] * s, r[4] * s, r[5] * s, t[1], r[6] * s, r[7] * s, r[8] * s, t[2], 0, 0, 0, 1);
};

const _q4 = [0, 0, 0, 0], _p3 = [0, 0, 0];
const _q = new THREE.Quaternion(), _p = new THREE.Vector3(), _s = new THREE.Vector3();

// A node's keyframe transform at controller time tt into `out` (0x6e0650).
function keyframeLocal(k, tt, out) {
  const d = k.data;
  if (d.rotation?.times?.length) { sampleRotation(d.rotation, tt, _q4); _q.set(_q4[1], _q4[2], _q4[3], _q4[0]); }
  else if (d.euler?.some((g) => g?.times?.length)) { sampleEuler(d.euler, tt, _q4); _q.set(_q4[1], _q4[2], _q4[3], _q4[0]); }
  else _q.copy(k.bindRot);
  if (d.translation?.times?.length) _p.fromArray(sampleKeys(d.translation, tt, 3, _p3)); else _p.copy(k.bindPos);
  const sc = d.scale?.times?.length ? Math.abs(sampleFloat(d.scale, tt)) : k.bindScale;
  return out.compose(_p, _q, _s.set(sc, sc, sc));
}

/**
 * What a node's controllers do: { fixed (its local matrix with a constant active keyframe controller applied), kf, vis
 * (only when they move), shown (a visibility that never changes, else null) }, or null when it has neither active. `o` the parsed NiAVObject.
 */
export function nodeMotion(o, get) {
  let kf = null, vis = null;
  for (let c = get(o.controller), n = 0; c && n < 32; c = get(c.next), n++) {
    if (c.type === 'NiKeyframeController' && !kf && active(c) && get(c.data)) kf = { c, data: get(c.data) };
    else if (c.type === 'NiVisController' && !vis && active(c) && get(c.data)?.times?.length) vis = { c, data: get(c.data) };
  }
  if (!kf && !vis) return null;
  const fixed = fileMatrix(o);
  if (kf) {
    const base = fileMatrix({ ...o, scale: 1 });
    kf.bindRot = new THREE.Quaternion().setFromRotationMatrix(base);
    kf.bindPos = new THREE.Vector3(o.translation[0], o.translation[1], o.translation[2]);
    kf.bindScale = o.scale || 1;
    const d = kf.data;
    const moving = varies(d.rotation, 4) || (d.euler ?? []).some((g) => varies(g, 1)) || varies(d.translation, 3) || varies(d.scale, 1);
    if (!moving) { keyframeLocal(kf, scaledTime(kf.c, 0), fixed); kf = null; }
  }
  // a visibility that never changes shows or culls the node for good (shown: true / false; null without one)
  let shown = null;
  if (vis && new Set(vis.data.visible).size < 2) { shown = vis.data.visible[0] !== 0; vis = null; }
  return { fixed, kf, vis, shown };
}

/** Whether NiVisController `vis` shows its node at application time t. */
export function visibleAt(vis, t) {
  const tt = scaledTime(vis.c, t);
  const { times, visible } = vis.data;
  let k = 0;
  while (k < times.length - 1 && times[k + 1] <= tt) k++;
  return visible[k] !== 0;
}

// The chain of node transforms from a model's root to one of its shapes, each step a fixed matrix or a moving node.
export class PartMotion {
  // steps: [{ fixed: Matrix4, motion: nodeMotion result or null }], root first, the shape's own node last
  constructor(steps) {
    // consecutive fixed steps multiplied together
    this.steps = [];
    let acc = null;
    for (const s of steps) {
      if (!s.motion?.kf && !s.motion?.vis) { acc = acc ? acc.multiply(s.fixed) : s.fixed.clone(); continue; }
      if (acc) { this.steps.push({ fixed: acc }); acc = null; }
      this.steps.push({ fixed: s.fixed, kf: s.motion.kf, vis: s.motion.vis });
    }
    if (acc) this.steps.push({ fixed: acc });
    this.local = new THREE.Matrix4();
    // the time the keys cover, for the bounds (trackInstances)
    this.span = Math.max(1e-3, ...this.steps.map((s) => (s.kf ? ((s.kf.c.stop ?? 0) - (s.kf.c.start ?? 0)) / Math.max(1e-3, Math.abs(s.kf.c.frequency ?? 1)) : 0)));
  }

  /** The part's model-space matrix at application time t into `out`; returns whether it is shown. */
  evaluate(t, out) {
    out.identity();
    let shown = true;
    for (const s of this.steps) {
      if (s.vis && !visibleAt(s.vis, t)) shown = false;
      out.multiply(s.kf ? keyframeLocal(s.kf, scaledTime(s.kf.c, t), this.local) : s.fixed);
    }
    return shown;
  }
}

// ---- the parts the game draws with motion

const live = new Set();
const _m = new THREE.Matrix4(), _w = new THREE.Matrix4();

/**
 * An instanced fixture part with motion: instance i = roots[i] x the part's motion. `roots` the instances' model roots
 * (scene space, as the mesh was built with). The mesh's bounds take the part over its keys' span.
 */
export function trackInstances(mesh, part, roots) {
  const n = roots.length;
  const rootArr = new Float32Array(n * 16);
  roots.forEach((r, i) => rootArr.set(r.elements, i * 16));
  // bounds: the geometry's sphere at 8 times over the span, every instance
  const g = part.geometry;
  if (!g.boundingSphere) g.computeBoundingSphere();
  const box = new THREE.Box3(), s = new THREE.Sphere();
  const pts = [];
  for (let k = 0; k < 8; k++) {
    part.motion.evaluate((part.motion.span * k) / 8, _m);
    for (const r of roots) {
      s.copy(g.boundingSphere).applyMatrix4(_w.multiplyMatrices(r, _m));
      box.expandByPoint(s.center);
      pts.push(s.clone());
    }
  }
  const sphere = new THREE.Sphere();
  box.getCenter(sphere.center);
  sphere.radius = Math.max(0, ...pts.map((p) => p.center.distanceTo(sphere.center) + p.radius));
  mesh.boundingSphere = sphere;
  const rec = { ref: new WeakRef(mesh), part, roots: rootArr, n, last: new Float32Array(16).fill(NaN), shown: null, sel: undefined };
  live.add(rec);
  return rec;
}

/** A plain mesh (a world object's part, remote.js): mesh.matrix = the part's motion (in its group). */
export function trackMotion(mesh, part) {
  const rec = { ref: new WeakRef(mesh), part, roots: null, n: 1, last: new Float32Array(16).fill(NaN), shown: null, sel: undefined };
  live.add(rec);
  return rec;
}

const sameMatrix = (a, b) => { for (let i = 0; i < 16; i++) if (a[i] !== b[i]) return false; return true; };

/** One frame of every tracked part at application time `t` (seconds). Hidden cells are skipped. */
export function tickFixtureMotion(t) {
  for (const rec of live) {
    const mesh = rec.ref.deref();
    if (!mesh) { live.delete(rec); continue; }
    if (!mesh.parent || mesh.parent.visible === false) continue;
    // a part whose motion throws is logged once and left as it is, not the frame loop
    try { tickOne(rec, mesh, t); } catch (e) { live.delete(rec); console.warn('fixture motion stopped', mesh.name, e); }
  }
}

function tickOne(rec, mesh, t) {
  const shown = rec.part.motion.evaluate(t, _m);
  const e = _m.elements;
  const sel = mesh.userData.lodSel; // the LOD selection (zone-viewer/lod.js LodInstances.apply), when it has one
  if (shown === rec.shown && sel === rec.sel && sameMatrix(e, rec.last)) return;
  rec.last.set(e);
  rec.shown = shown;
  rec.sel = sel;
  if (!rec.roots) {
    mesh.matrix.copy(_m);
    mesh.matrixWorldNeedsUpdate = true;
    mesh.visible = shown;
    return;
  }
  const arr = mesh.instanceMatrix.array;
  const count = sel ? sel.length : rec.n;
  for (let k = 0; k < count; k++) {
    const i = sel ? sel[k] : k;
    _w.fromArray(rec.roots, i * 16).multiply(_m);
    arr.set(_w.elements, k * 16);
  }
  mesh.count = shown ? count : 0;
  if (!sel) mesh.visible = shown;
  mesh.instanceMatrix.needsUpdate = true;
  
}
export const liveFixtureMotions = () => live.size;
