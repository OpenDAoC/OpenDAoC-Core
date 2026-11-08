// Plays a .kfa animation on a figure NIF by skinning its meshes on the CPU.
//
// A .kfa is a NIF whose root node carries two parallel chains: NiStringExtraData blocks
// (via extra -> next) holding bone numbers, which index the lines of figures/animnode.dat,
// and NiKeyframeControllers (via controller -> next) holding each bone's keys. Key times
// are seconds at the animation's base rate. Keys are interpolated, looped / clamped and stripped of translations as
// game1127 does it (kfinterp.js: linear / Bezier / TCB / XYZ keys, per-controller cycle, root-only translations).
//
// Skinning follows NiSkinInstance/NiSkinData: a vertex lands at
//   sum over bones of weight * boneWorld * boneSkinTransform * vertex
// in the figure's model space, which reproduces the static mesh exactly at the bind pose.
// Parts that are not skinned follow their (possibly animated) parent nodes rigidly.
//
// Every instance of a figure shares one pose, so a whole herd moves in step; instancing
// is what keeps thousands of spawns cheap.
//
// GPU skinning (`gpu` option, the game's Rigs): the parts keep their bind-pose vertices, and each geometry carries
// static `skinIndex` / `skinWeight` attributes (4 influences a vertex, as game1127's vs_SkinBody blends: BLENDINDICES
// x 3 into a c27.. palette of 4x3 matrices, three stored weights and 1 minus their sum; Gamebryo's skin partition keeps
// a vertex's 4 largest weights, renormalised). Each update then only fills `gpu.palette`: per palette entry
// (a distinct bone node + skin transform) boneWorld x boneSkin as 3 rows of 4 floats; the renderer (engine/renderer.js)
// puts the palettes in a float texture and skins position and normal in the vertex shader. A part without a skin
// is one palette entry (its node's world matrix) with weight 1. skinVertices() is the same math on the CPU (picking).
// (vs_SkinBody turns the normal by the first bone only; the normal here is blended like the CPU path's.)
import * as THREE from '../engine/three.js';
import { engineCore, packInfluences } from '../engine/wasm.js';
import { INVALID_REF } from './nif.js';
import { localMatrix } from './nifmesh.js';
import { cycleTime, keepsScale, sampleEuler, sampleFloat, sampleKeys, sampleRotation, slerp, takesTranslation } from './kfinterp.js';

const valid = (ref) => ref != null && ref !== INVALID_REF;

function chain(blocks, start) {
  const out = [];
  for (let ref = start, guard = 0; valid(ref) && guard < 1024; guard++) {
    const b = blocks[ref];
    if (!b) break;
    out.push(b);
    ref = b.next;
  }
  return out;
}

// Bone name -> track, from a parsed .kfa: { rotation, euler, translation, scale } (the NiKeyframeData key groups; a
// controller without data or keys gives an empty track, which holds the bind pose as in game1127), `bone` its
// animnode.dat line and `lo` / `hi` the controller's start / stop times (its cycle runs over them, 0x67c130).
export function readTracks(kfa, boneNames) {
  const root = kfa.blocks[kfa.roots[0]];
  if (!root) return new Map();
  // Up to NIF 4.2 the bone numbers are chained through `next`; Gamebryo 10.x files (the Catacombs "cat_*.kfa"
  // clips) list them all in the root's extra data array instead.
  const bones = root.extra?.length > 1 ? root.extra.map((r) => kfa.blocks[r]).filter(Boolean) : chain(kfa.blocks, root.extra?.[0]);
  const controllers = chain(kfa.blocks, root.controller);
  const tracks = new Map();
  controllers.forEach((c, i) => {
    const bone = Number(bones[i]?.value);
    const name = boneNames[bone];
    if (!name) return;
    const data = (valid(c.data) && kfa.blocks[c.data]) || {};
    tracks.set(name.toLowerCase(), {
      rotation: data.rotation ?? null, euler: data.euler ?? null, translation: data.translation ?? null, scale: data.scale ?? null,
      bone, lo: c.start, hi: c.stop,
    });
  });
  return tracks;
}

// The last key time of a track's groups (worked out once per track: setTracks asks on every clip change).
const lastKeys = new WeakMap();
function lastKey(k) {
  let end = lastKeys.get(k);
  if (end !== undefined) return end;
  end = 0;
  for (const g of [k.rotation, k.translation, k.scale, ...(k.euler ?? [])]) if (g?.times?.length) end = Math.max(end, g.times[g.times.length - 1]);
  lastKeys.set(k, end);
  return end;
}

const qk = [0, 0, 0, 0], qf = [0, 0, 0, 0], pv = [0, 0, 0];
const IDENTITY = new THREE.Matrix4();

// Whether new Rigs skin on the GPU (game/rig.js); `?cpuskin` in the page URL turns it off for comparison.
export const gpuSkinning = { on: !(typeof location !== 'undefined' && /[?&]cpuskin\b/.test(location.search)) };

// Shared poses: figures of the same skeleton playing the same tracks at (nearly) the same clip time take one pose,
// evaluated once. POSE_SHARE_STEP is the time bucket (seconds): two updates whose clip times fall in one bucket share
// the pose of the first (at most 1/120 s apart, under a frame). Only a figure in a plain state shares: no crossfade
// running and no bone carrying a translation a No Strip clip left it (both depend on the figure's own past). Rigs are
// still updated only on the frames riglod.js gives them; this only changes what an update costs. `poseShare.on`
// switches it off, `hits` / `misses` count lookups.
export const POSE_SHARE_STEP = 1 / 120;
// `maxBytes` caps the whole cache (every key's buckets): past it the key used longest ago goes. Without it the cache
// only grew, one key per clip mix a skeleton ever played (~4.4 MB each): 208 MB of the page's heap after a few minutes
// of the 200-caster scene (heap snapshot 2026-10-12). `bytes` is what it holds now.
// `palettes` keeps each pose's GPU palettes with it (off: every update fills its own). `palHits`: hits that also
// found the GPU palette of their layout kept with the pose (no palette work at all).
export const poseShare = { on: true, palettes: true, hits: 0, misses: 0, palHits: 0, maxBytes: 48e6, bytes: 0 };
// what a shared pose holds: world matrices, kept poses and the palettes kept with it
const entryBytes = (e) => e.w.byteLength + e.l.byteLength + e.pals.reduce((s, c) => s + c.arr.byteLength, 0);
const POSE_CACHE = new Map(); // share key -> Map(bucket -> { w: Float64Array (16 a node), l: Float64Array (8 a node) })
const POSE_CACHE_MAX = 256; // buckets kept per key (oldest dropped)
let poseClock = 0;
const poseUse = new Map(); // share key -> { at: poseClock of its last use, bytes }
function poseCacheTrim(keep) {
  while (poseShare.bytes > poseShare.maxBytes && POSE_CACHE.size > 1) {
    let oldest = null, at = Infinity;
    for (const [k, u] of poseUse) if (k !== keep && u.at < at) { at = u.at; oldest = k; }
    if (oldest === null) return;
    poseShare.bytes -= poseUse.get(oldest).bytes;
    poseUse.delete(oldest);
    POSE_CACHE.delete(oldest);
  }
}
const ids = new WeakMap();
let nextId = 1;
const idOf = (o) => { let i = ids.get(o); if (!i) { i = nextId++; ids.set(o, i); } return i; };
const shapeIds = new Map();
// Share keys (numbers from 1) of node-code lists (setTracks): hash -> [{ codes: Int32Array, key }]; a new list is
// copied once, a known one is found without allocating.
const SHARE_KEYS = new Map();
let nextShareKey = 1;
function shareKeyOf(codes) {
  let h = 0x811c9dc5 | 0;
  for (let i = 0; i < codes.length; i++) h = Math.imul(h ^ codes[i], 0x01000193);
  let list = SHARE_KEYS.get(h);
  if (!list) SHARE_KEYS.set(h, (list = []));
  for (const e of list) {
    const c = e.codes;
    if (c.length !== codes.length) continue;
    let i = 0;
    while (i < c.length && c[i] === codes[i]) i++;
    if (i === c.length) return e.key;
  }
  const key = nextShareKey++;
  list.push({ codes: codes.slice(), key });
  return key;
}

// Influences a vertex keeps on the GPU (game1127 vs_SkinBody: 4).
export const GPU_INFLUENCES = 4;

// The static skin attributes of one part for GPU skinning: per vertex 4 palette indices and 4 weights (the largest
// four of its bone weights, normalised to sum 1; unused ones 0). `bones` as createAnimator keeps them ({ vertices,
// weights }), `slots` the palette entry of each bone. A part without bones (`bones` null) is rigid: slot `slots[0]`,
// weight 1. Returns { index, weight, over } (`over`: vertices that had more than 4 influences).
export function packSkinInfluences(count, bones, slots) {
  const index = new Float32Array(count * 4), weight = new Float32Array(count * 4);
  let over = 0;
  if (!bones) {
    for (let v = 0; v < count; v++) { index[v * 4] = slots[0]; weight[v * 4] = 1; }
    return { index, weight, over };
  }
  const n = new Uint8Array(count);
  // more than 4: kept in a side list per vertex until every bone is in
  const extra = new Map();
  bones.forEach((b, bi) => {
    for (let k = 0; k < b.vertices.length; k++) {
      const v = b.vertices[k], w = b.weights[k];
      if (!(w > 0)) continue;
      if (n[v] < 4) { index[v * 4 + n[v]] = slots[bi]; weight[v * 4 + n[v]] = w; n[v]++; continue; }
      let list = extra.get(v);
      if (!list) {
        list = [];
        for (let i = 0; i < 4; i++) list.push([index[v * 4 + i], weight[v * 4 + i]]);
        extra.set(v, list);
      }
      list.push([slots[bi], w]);
    }
  });
  for (const [v, list] of extra) {
    over++;
    list.sort((a, b) => b[1] - a[1]);
    for (let i = 0; i < 4; i++) { index[v * 4 + i] = list[i][0]; weight[v * 4 + i] = list[i][1]; }
  }
  for (let v = 0; v < count; v++) {
    const o = v * 4, t = weight[o] + weight[o + 1] + weight[o + 2] + weight[o + 3];
    if (t > 0) { const k = 1 / t; weight[o] *= k; weight[o + 1] *= k; weight[o + 2] *= k; weight[o + 3] *= k; }
  }
  return { index, weight, over };
}

// The vertex shader's skinning on the CPU (renderer.js VERT, `skinned`): position and normal of every vertex of a
// geometry with skinIndex / skinWeight, through `palette` (3 rows of 4 floats an entry). Normals are not normalised
// (the shader normalises after the view transform). `outNor` may be null.
/** @param {any} geometry @param {Float32Array} palette @param {Float32Array} outPos @param {Float32Array | null} [outNor] */
export function skinVertices(geometry, palette, outPos, outNor = null) {
  const pos = geometry.attributes.position.array, nor = geometry.attributes.normal?.array;
  const si = geometry.attributes.skinIndex.array, sw = geometry.attributes.skinWeight.array;
  const count = geometry.attributes.position.count;
  for (let v = 0; v < count; v++) {
    const x = pos[v * 3], y = pos[v * 3 + 1], z = pos[v * 3 + 2];
    const a = nor ? nor[v * 3] : 0, b = nor ? nor[v * 3 + 1] : 0, c = nor ? nor[v * 3 + 2] : 0;
    let px = 0, py = 0, pz = 0, nx = 0, ny = 0, nz = 0;
    for (let i = 0; i < 4; i++) {
      const w = sw[v * 4 + i];
      if (w === 0) continue;
      const m = si[v * 4 + i] * 12;
      px += w * (palette[m] * x + palette[m + 1] * y + palette[m + 2] * z + palette[m + 3]);
      py += w * (palette[m + 4] * x + palette[m + 5] * y + palette[m + 6] * z + palette[m + 7]);
      pz += w * (palette[m + 8] * x + palette[m + 9] * y + palette[m + 10] * z + palette[m + 11]);
      nx += w * (palette[m] * a + palette[m + 1] * b + palette[m + 2] * c);
      ny += w * (palette[m + 4] * a + palette[m + 5] * b + palette[m + 6] * c);
      nz += w * (palette[m + 8] * a + palette[m + 9] * b + palette[m + 10] * c);
    }
    outPos[v * 3] = px; outPos[v * 3 + 1] = py; outPos[v * 3 + 2] = pz;
    if (outNor) { outNor[v * 3] = nx; outNor[v * 3 + 1] = ny; outNor[v * 3 + 2] = nz; }
  }
}

// Returns an animator for `parts` (from buildParts, before any are dropped) or null when the
// animation drives none of the figure's nodes. `update(seconds)` rewrites every part's
// positions and normals in model space, so the parts must be drawn with identity matrices.
// `setTracks` switches the animator to another clip of the same figure (options `rate`, `loop` the clip's type,
// `noStrip` its animnifs.csv col 11, `blend` the crossfade in seconds), and `extraNodes`
// (bone names, such as a hand's "Bip01 R Held") are posed too so `nodeWorld` can place
// things that are held or worn, which no skinned part depends on.
// `gpu`: skin on the GPU (see the top of the file): update() fills `gpu.palette` and leaves the vertices alone; the
// parts' geometries get skinIndex / skinWeight (kept when another animator of the same figure already gave them).
/**
 * @param {any} nif @param {any[]} parts @param {Map<string, any>} tracks
 * @param {{ rate?: number, loop?: boolean, noStrip?: boolean, extraNodes?: string[], gpu?: boolean }} [options]
 */
export function createAnimator(nif, parts, tracks, { rate = 1, loop = true, noStrip = false, extraNodes = [], gpu = false } = {}) {
  const blocks = nif.blocks;
  const parent = new Map();
  for (const b of blocks) for (const c of b.children || []) if (valid(c)) parent.set(c, b.index);

  // Every scene-graph node that some part depends on, parents before children.
  const order = [];
  const seen = new Set();
  const need = (i) => {
    if (seen.has(i)) return;
    if (parent.has(i)) need(parent.get(i));
    seen.add(i);
    order.push(i);
  };

  const skinned = [];
  for (const part of parts) {
    const shape = blocks[part.block];
    const skin = valid(shape?.skin) && blocks[shape.skin];
    const data = skin && valid(skin.data) && blocks[skin.data];
    const pos = part.geometry.attributes.position, nor = part.geometry.attributes.normal;
    const entry = gpu ? { part } : { part, basePos: pos.array.slice(), baseNor: nor?.array.slice() };
    // an unskinned shape (no skin instance) follows its node
    if (skin && data && data.bones?.length === skin.bones?.length) {
      skin.bones.forEach(need);
      entry.bones = skin.bones.map((b, i) => ({ node: b, skin: localMatrix(data.bones[i]), vertices: data.bones[i].vertices, weights: data.bones[i].weights }));
      if (!gpu) {
        // Weights are meant to sum to 1 but are stored rounded; normalise so limbs keep shape.
        const total = new Float32Array(pos.count);
        for (const b of entry.bones) for (let k = 0; k < b.vertices.length; k++) total[b.vertices[k]] += b.weights[k];
        entry.inverseTotal = total.map((w) => (w > 0 ? 1 / w : 0));
      }
    } else {
      need(part.block);
    }
    skinned.push(entry);
  }

  const byName = new Map();
  for (const b of blocks) {
    const name = (b.name || '').trim().toLowerCase();
    if (name && !byName.has(name)) byName.set(name, b.index);
  }
  for (const name of extraNodes) if (byName.has(name.toLowerCase())) need(byName.get(name.toLowerCase()));

  const nodes = order.map((i) => {
    const b = blocks[i];
    const name = (b.name || '').trim().toLowerCase();
    const n = { index: i, name, parent: parent.get(i), bind: localMatrix(b), track: null, bindScale: b.scale || 1 };
    // Bind translation and rotation of the node, for tracks that animate only one of them.
    n.bindPos = new THREE.Vector3().setFromMatrixPosition(n.bind);
    n.bindRot = new THREE.Quaternion().setFromRotationMatrix(new THREE.Matrix4().extractRotation(n.bind));
    return n;
  });

  let duration = 0, playRate = rate;
  // pose sharing (POSE_CACHE): this skeleton's node list, and the current tracks' key (null: not shareable)
  const shapeKey = `${idOf(nif)}:${order.join('.')}`;
  if (!shapeIds.has(shapeKey)) shapeIds.set(shapeKey, shapeIds.size + 1);
  const shapeId = shapeIds.get(shapeKey);
  let shareKey = null, uniform = null;
  const codes = new Int32Array(nodes.length + 1); // setTracks' scratch: the skeleton, then each node's track code
  // The last pose each node was given (local translation, rotation, scale), for a crossfade's starting pose: 8 floats a
  // node in `nodes` order (x, y, z, qx, qy, qz, qw, s), the layout of a shared pose's `l` (one copy on a share hit).
  // `posed`: written at least once (every update writes every node).
  const lastBuf = new Float64Array(nodes.length * 8);
  let posed = false;
  // Seconds since the last clip change, game1127's [anim+0x44] (real time: it does not follow the clip's rate or the
  // walking pace); null until the first update after a change when the caller gives no frame time.
  let elapsed = 0, startT = null;
  // Points the nodes at another clip's tracks; false when it drives none of them. As game1127 does on every clip change
  // (0x499177 -> vtable 0x4c 0x49b93b -> per bone 0x49b715):
  // - a bone the clip names takes its track, loops or clamps it by the clip's type (`loop`), takes its translations
  //   only when it is a root bone or the clip is No Strip (`noStrip`, animnifs.csv col 11; kfinterp.js
  //   takesTranslation) and keeps the bone's current pose to crossfade from over `blend` seconds (0x49bd60; 0x49bb1d
  //   each frame: weight w = 1 - elapsed / blend of the kept pose, rotation slerped, translation and scale lerped);
  // - a bone the clip does not name keeps the track, cycle and kept pose it had (0x49b715 returns early), sampled at
  //   the new clip's time.
  function setTracks(next, options = {}) {
    const fade = options.blend > 0 ? options.blend : 0;
    const noStrip = !!options.noStrip, loop = options.loop ?? true;
    elapsed = 0; startT = null;
    duration = 0;
    let any = false;
    for (let i = 0; i < nodes.length; i++) {
      const n = nodes[i];
      const k = next.get(n.name);
      if (!k) continue;
      any = true;
      n.track = k;
      n.loop = loop;
      const end = lastKey(k);
      duration = Math.max(duration, end);
      n.lo = k.lo ?? 0; n.hi = k.hi ?? end;
      n.takeT = takesTranslation(k.bone, noStrip);
      n.useScale = keepsScale(k.bone, noStrip);
      n.fade = posed ? fade : 0;
      // (the kept pose's holder is the node's own, refilled: clips change often in a crowd of casters)
      if (posed) {
        const f = (n.fromBuf ??= { p: new THREE.Vector3(), q: [0, 0, 0, 0], s: 1 }), o = i * 8;
        f.p.set(lastBuf[o], lastBuf[o + 1], lastBuf[o + 2]);
        f.q[0] = lastBuf[o + 6]; f.q[1] = lastBuf[o + 3]; f.q[2] = lastBuf[o + 4]; f.q[3] = lastBuf[o + 5]; f.s = lastBuf[o + 7];
        n.from = f;
      } else n.from = null;
    }
    playRate = options.rate ?? 1;
    // The pose is a function of the clip time alone when no bone keeps a No Strip translation (pose(): a bone that
    // does not take translations holds n.pos). Bones that share one cycle sample one time (cycleTime), so the key
    // takes that time and looping clips share across cycles.
    shareKey = null;
    uniform = null;
    if (!nodes.some((n) => n.pos && !n.takeT)) {
      // The key is the skeleton and each node's code, interned (shareKeyOf): no string per clip change. A node's track
      // decides its lo / hi (readTracks, lastKey), so track id + loop + takeT + useScale is all the old text key held.
      let lo = null, hi = null, lp = null, same = true;
      codes[0] = shapeId;
      for (let i = 0; i < nodes.length; i++) {
        const n = nodes[i];
        let code = 0;
        if (n.track) {
          if (lo === null) { lo = n.lo; hi = n.hi; lp = n.loop; } else if (n.lo !== lo || n.hi !== hi || n.loop !== lp) same = false;
          code = idOf(n.track) * 8 + (n.loop ? 4 : 0) + (n.takeT ? 2 : 0) + (n.useScale ? 1 : 0);
        }
        codes[i + 1] = code;
      }
      shareKey = shareKeyOf(codes);
      if (same && lo !== null) uniform = { lo, hi, loop: lp };
    }
    return any;
  }
  if (!setTracks(tracks, { rate, loop, noStrip })) return null;

  // GPU skinning: the palette entries (distinct bone node + skin transform) and each part's static attributes
  const gpuState = gpu ? buildGpuSkin(skinned) : null;

  // Each node's world matrix (model space): n.wm, its parent's n.pw (or the identity). (Plain Matrix4s: elements of
  // another kind, such as Float64Array views, make every Matrix4 method in the page polymorphic and slower.)
  const world = new Map();
  for (const n of nodes) world.set(n.index, (n.wm = new THREE.Matrix4()));
  for (const n of nodes) n.pw = (valid(n.parent) && world.get(n.parent)) || IDENTITY;
  // the palette entries' node matrices (fillPalette)
  const slotWorld = gpuState ? gpuState.slots.map((sl) => world.get(sl.node)) : null;
  const nodeWorlds = new Map(); // nodeWorld's answers by the name asked

  const local = new THREE.Matrix4(), q = new THREE.Quaternion(), p = new THREE.Vector3(), s = new THREE.Vector3();
  const m = new THREE.Matrix4(), nm = new THREE.Matrix3();

  function pose(t) {
    posed = true;
    for (let i = 0; i < nodes.length; i++) {
      const n = nodes[i];
      const k = n.track;
      let sc = n.bindScale, w = 0;
      if (k) {
        const tk = cycleTime(t, n.lo, n.hi, n.loop);
        if (k.rotation) sampleRotation(k.rotation, tk, qk);
        else if (k.euler) sampleEuler(k.euler, tk, qk);
        else { qk[0] = n.bindRot.w; qk[1] = n.bindRot.x; qk[2] = n.bindRot.y; qk[3] = n.bindRot.z; }
        // a bone that does not take translations keeps the one its node has: the bind pose's, or what a No Strip
        // clip last gave it
        if (!n.takeT) p.copy(n.pos ?? n.bindPos);
        else if (k.translation) p.fromArray(sampleKeys(k.translation, tk, 3, pv));
        else p.copy(n.bindPos);
        if (n.useScale && k.scale) sc = sampleFloat(k.scale, tk);
        w = n.fade > elapsed ? 1 - elapsed / n.fade : 0;
        if (w > 0 && n.from) {
          const f = n.from.q;
          // 0x49bb1d: the kept rotation is turned onto the new one's hemisphere first (0x49bee4 < 0 -> 0x68f980)
          if (f[0] * qk[0] + f[1] * qk[1] + f[2] * qk[2] + f[3] * qk[3] < 0) { f[0] = -f[0]; f[1] = -f[1]; f[2] = -f[2]; f[3] = -f[3]; }
          slerp(f, qk, 1 - w, qf);
          qk[0] = qf[0]; qk[1] = qf[1]; qk[2] = qf[2]; qk[3] = qf[3];
          if (n.takeT) p.multiplyScalar(1 - w).addScaledVector(n.from.p, w);
          sc = sc * (1 - w) + n.from.s * w;
        }
        sc = Math.abs(sc);
        q.set(qk[1], qk[2], qk[3], qk[0]);
        if (n.takeT) (n.pos ??= new THREE.Vector3()).copy(p);
      } else { q.copy(n.bindRot); p.copy(n.bindPos); }
      const o = i * 8;
      lastBuf[o] = p.x; lastBuf[o + 1] = p.y; lastBuf[o + 2] = p.z;
      lastBuf[o + 3] = q.x; lastBuf[o + 4] = q.y; lastBuf[o + 5] = q.z; lastBuf[o + 6] = q.w; lastBuf[o + 7] = sc;
      mulAffine(n.pw.elements, k ? local.compose(p, q, s.set(sc, sc, sc)).elements : n.bind.elements, n.wm.elements);
    }
  }

  // pose(t), or the shared pose of this key and time bucket (POSE_CACHE), which it fills on a miss. Not while a
  // crossfade runs (each figure fades from its own last pose). Returns the shared pose on a hit, else null.
  function poseShared(t) {
    if (!poseShare.on || !shareKey) { pose(t); return; }
    for (const n of nodes) if (n.from && n.fade > elapsed) { pose(t); return; }
    const tk = uniform ? cycleTime(t, uniform.lo, uniform.hi, uniform.loop) : t;
    const bucket = Math.round(tk / POSE_SHARE_STEP);
    let cache = POSE_CACHE.get(shareKey);
    if (!cache) { POSE_CACHE.set(shareKey, (cache = new Map())); poseUse.set(shareKey, { at: 0, bytes: 0 }); }
    const use = poseUse.get(shareKey);
    use.at = ++poseClock;
    const e = cache.get(bucket);
    if (e) {
      poseShare.hits++;
      // the entry holds the world matrices (16 a node) and kept poses (lastBuf's layout) in `nodes` order
      const W = e.w;
      lastBuf.set(e.l);
      posed = true;
      for (let i = 0; i < nodes.length; i++) {
        const n = nodes[i], we = n.wm.elements, o = i * 16;
        for (let j = 0; j < 16; j++) we[j] = W[o + j];
        if (n.track && n.takeT) (n.pos ??= new THREE.Vector3()).set(lastBuf[i * 8], lastBuf[i * 8 + 1], lastBuf[i * 8 + 2]);
      }
      return e;
    }
    poseShare.misses++;
    pose(t);
    let entry = null;
    if (cache.size >= POSE_CACHE_MAX) {
      const oldest = cache.keys().next().value;
      entry = cache.get(oldest);
      cache.delete(oldest);
    }
    if (!entry || entry.w.length !== nodes.length * 16) {
      if (entry) { const b = entryBytes(entry); use.bytes -= b; poseShare.bytes -= b; }
      entry = { w: new Float64Array(nodes.length * 16), l: new Float64Array(nodes.length * 8), pals: [], palN: 0 };
      const b = entryBytes(entry);
      use.bytes += b; poseShare.bytes += b;
    }
    const W = entry.w;
    for (let i = 0; i < nodes.length; i++) {
      const we = nodes[i].wm.elements, o = i * 16;
      for (let j = 0; j < 16; j++) W[o + j] = we[j];
    }
    entry.l.set(lastBuf);
    entry.palN = 0; // (a reused entry's palettes were of another pose; their arrays are refilled)
    cache.set(bucket, entry);
    if (poseShare.bytes > poseShare.maxBytes) poseCacheTrim(shareKey);
    return null; // (the pose's palette is kept by its first hit: most poses of a crowd of unlike figures get none)
  }

  // The palette for the GPU: boneWorld x boneSkin per entry, 3 rows of 4 (rows 0-2 of Matrix4.multiplyMatrices, the
  // same sums in the same order).
  function fillPalette() {
    const pal = gpuState.palette, slots = gpuState.slots;
    for (let i = 0; i < slots.length; i++) {
      const sk = slots[i].skin, ae = slotWorld[i].elements, o = i * 12;
      if (!sk) {
        pal[o] = ae[0]; pal[o + 1] = ae[4]; pal[o + 2] = ae[8]; pal[o + 3] = ae[12];
        pal[o + 4] = ae[1]; pal[o + 5] = ae[5]; pal[o + 6] = ae[9]; pal[o + 7] = ae[13];
        pal[o + 8] = ae[2]; pal[o + 9] = ae[6]; pal[o + 10] = ae[10]; pal[o + 11] = ae[14];
        continue;
      }
      const be = sk.elements;
      const b11 = be[0], b12 = be[4], b13 = be[8], b14 = be[12], b21 = be[1], b22 = be[5], b23 = be[9], b24 = be[13];
      const b31 = be[2], b32 = be[6], b33 = be[10], b34 = be[14], b41 = be[3], b42 = be[7], b43 = be[11], b44 = be[15];
      for (let r = 0; r < 3; r++) {
        const a1 = ae[r], a2 = ae[r + 4], a3 = ae[r + 8], a4 = ae[r + 12], q = o + r * 4;
        pal[q] = a1 * b11 + a2 * b21 + a3 * b31 + a4 * b41;
        pal[q + 1] = a1 * b12 + a2 * b22 + a3 * b32 + a4 * b42;
        pal[q + 2] = a1 * b13 + a2 * b23 + a3 * b33 + a4 * b43;
        pal[q + 3] = a1 * b14 + a2 * b24 + a3 * b34 + a4 * b44;
      }
    }
    gpuState.version++;
  }

  // The palette of a shared pose `e` a hit found (poseShared): copied when a figure of the same palette layout already
  // filled it for that pose, else filled and kept with the pose (counted in its bytes).
  function sharedPalette(e) {
    const id = gpuState.layoutId, pal = gpuState.palette;
    for (let k = 0; k < e.palN; k++) {
      const c = e.pals[k];
      if (c.id === id && c.arr.length === pal.length) { pal.set(c.arr); gpuState.version++; poseShare.palHits++; return; }
    }
    fillPalette();
    let c = e.pals[e.palN];
    if (!c || c.arr.length !== pal.length) {
      const use = poseUse.get(shareKey), was = c ? c.arr.byteLength : 0;
      c = e.pals[e.palN] = { id, arr: new Float32Array(pal.length) };
      const d = c.arr.byteLength - was;
      if (use) use.bytes += d;
      poseShare.bytes += d;
    }
    c.id = id;
    c.arr.set(pal);
    e.palN++;
  }

  // Weighted skinning in the engine's WebAssembly core when it is loaded (engine/wasm.js): the figure's
  // vertices, normals and weights are laid out in its memory once, then each frame only the bone
  // matrices go in and the posed vertices come back.
  const boneMatrix = new THREE.Matrix4();
  function skinWasm(entry, core) {
    const { part } = entry;
    const pos = part.geometry.attributes.position, nor = part.geometry.attributes.normal;
    let w = entry.wasm;
    if (!w || w.core !== core) {
      const n = pos.count * 3;
      w = entry.wasm = {
        core,
        base: core.floats(n, entry.basePos),
        baseNor: entry.baseNor ? core.floats(n, entry.baseNor) : null,
        out: core.floats(n),
        outNor: nor ? core.floats(n) : null,
        mats: core.floats(entry.bones.length * 16),
        infl: packInfluences(core, entry.bones, entry.inverseTotal),
      };
    }
    const mats = w.mats.view();
    entry.bones.forEach((bone, b) => mats.set(boneMatrix.copy(world.get(bone.node)).multiply(bone.skin).elements, b * 16));
    core.x.skinBones(w.mats.ptr, entry.bones.length, w.infl, w.base.ptr, w.baseNor?.ptr ?? 0, w.out.ptr, w.outNor?.ptr ?? 0, pos.count);
    pos.array.set(w.out.view());
    if (nor && w.outNor) nor.array.set(w.outNor.view());
    pos.needsUpdate = true;
    if (nor) nor.needsUpdate = true;
  }

  function skin(entry) {
    const core = engineCore();
    if (core && entry.bones) { skinWasm(entry, core); return; }
    const { part, basePos, baseNor } = entry;
    const pos = part.geometry.attributes.position, nor = part.geometry.attributes.normal;
    const out = pos.array, outN = nor?.array;
    if (!entry.bones) {
      m.copy(world.get(part.block));
      nm.getNormalMatrix(m);
      const e = m.elements, ne = nm.elements;
      for (let v = 0; v < pos.count; v++) {
        const x = basePos[v * 3], y = basePos[v * 3 + 1], z = basePos[v * 3 + 2];
        out[v * 3] = e[0] * x + e[4] * y + e[8] * z + e[12];
        out[v * 3 + 1] = e[1] * x + e[5] * y + e[9] * z + e[13];
        out[v * 3 + 2] = e[2] * x + e[6] * y + e[10] * z + e[14];
        if (outN) {
          const a = baseNor[v * 3], b = baseNor[v * 3 + 1], c = baseNor[v * 3 + 2];
          outN[v * 3] = ne[0] * a + ne[3] * b + ne[6] * c;
          outN[v * 3 + 1] = ne[1] * a + ne[4] * b + ne[7] * c;
          outN[v * 3 + 2] = ne[2] * a + ne[5] * b + ne[8] * c;
        }
      }
    } else {
      out.fill(0);
      outN?.fill(0);
      for (const bone of entry.bones) {
        m.copy(world.get(bone.node)).multiply(bone.skin);
        const e = m.elements;
        for (let k = 0; k < bone.vertices.length; k++) {
          const v = bone.vertices[k], w = bone.weights[k] * entry.inverseTotal[v];
          const x = basePos[v * 3], y = basePos[v * 3 + 1], z = basePos[v * 3 + 2];
          out[v * 3] += w * (e[0] * x + e[4] * y + e[8] * z + e[12]);
          out[v * 3 + 1] += w * (e[1] * x + e[5] * y + e[9] * z + e[13]);
          out[v * 3 + 2] += w * (e[2] * x + e[6] * y + e[10] * z + e[14]);
          if (outN) {
            // Bones carry no non-uniform scale, so the rotation part transforms normals.
            const a = baseNor[v * 3], b = baseNor[v * 3 + 1], c = baseNor[v * 3 + 2];
            outN[v * 3] += w * (e[0] * a + e[4] * b + e[8] * c);
            outN[v * 3 + 1] += w * (e[1] * a + e[5] * b + e[9] * c);
            outN[v * 3 + 2] += w * (e[2] * a + e[6] * b + e[10] * c);
          }
        }
      }
    }
    pos.needsUpdate = true;
    if (nor) nor.needsUpdate = true;
  }

  return {
    get duration() { return duration; },
    setTracks,
    // GPU skinning: { palette: Float32Array (12 floats an entry), count, version (bumped by each update) }; null on
    // the CPU path
    gpu: gpuState,
    // CPU path: replace the bind-pose vertices a part is skinned from (an emote's face expression, game/rig.js
    // setExpression). Takes effect at the next update. Returns false for an unknown part or on the GPU path.
    setBasePositions(part, positions) {
      if (gpuState) return false;
      const entry = skinned.find((e) => e.part === part);
      if (!entry) return false;
      entry.basePos.set(positions);
      entry.wasm?.base.view().set(positions);
      return true;
    },
    // World matrix (model space) of a posed node by name, as of the last update; null if unknown.
    // (by the name as given: Rig.update asks for each attachment's bone every update)
    nodeWorld(name) {
      let w = nodeWorlds.get(name);
      if (w === undefined) {
        const i = byName.get(name.toLowerCase());
        nodeWorlds.set(name, (w = i == null ? null : world.get(i) ?? null));
      }
      return w;
    },
    // `seconds` is the clip's time (each bone's controller loops or clamps it over its own keys, 0x67c130); `only`
    // limits the work to the parts still drawn (selectParts drops the rest); `dt` the frame's real seconds, which run
    // the crossfade clock (game1127 0x4990c3 [anim+0x44]); without it the clock follows the clip's time.
    update(seconds, only, dt) {
      const t = seconds * playRate;
      if (dt != null) elapsed += dt;
      else { startT ??= t; elapsed = t - startT; }
      const e = poseShared(t);
      if (gpuState) { if (e && poseShare.palettes) sharedPalette(e); else fillPalette(); }
      else for (const entry of skinned) if (!only || only.has(entry.part)) skin(entry);
    },
  };
}

// Palette layouts (buildGpuSkin's slot list) as numbers: a shared pose keeps the palette of each layout that used it.
const LAYOUT_IDS = new Map();

// te = a x b for affine matrices (bottom row 0 0 0 1), as Matrix4.multiplyMatrices without the terms that are 0: the
// same sums (x + 0 is x), so the same numbers. Node matrices (NIF binds, compose) are affine.
function mulAffine(ae, be, te) {
  const a11 = ae[0], a12 = ae[4], a13 = ae[8], a14 = ae[12], a21 = ae[1], a22 = ae[5], a23 = ae[9], a24 = ae[13];
  const a31 = ae[2], a32 = ae[6], a33 = ae[10], a34 = ae[14];
  const b11 = be[0], b12 = be[4], b13 = be[8], b14 = be[12], b21 = be[1], b22 = be[5], b23 = be[9], b24 = be[13];
  const b31 = be[2], b32 = be[6], b33 = be[10], b34 = be[14];
  te[0] = a11 * b11 + a12 * b21 + a13 * b31; te[4] = a11 * b12 + a12 * b22 + a13 * b32;
  te[8] = a11 * b13 + a12 * b23 + a13 * b33; te[12] = a11 * b14 + a12 * b24 + a13 * b34 + a14;
  te[1] = a21 * b11 + a22 * b21 + a23 * b31; te[5] = a21 * b12 + a22 * b22 + a23 * b32;
  te[9] = a21 * b13 + a22 * b23 + a23 * b33; te[13] = a21 * b14 + a22 * b24 + a23 * b34 + a24;
  te[2] = a31 * b11 + a32 * b21 + a33 * b31; te[6] = a31 * b12 + a32 * b22 + a33 * b32;
  te[10] = a31 * b13 + a32 * b23 + a33 * b33; te[14] = a31 * b14 + a32 * b24 + a33 * b34 + a34;
  te[3] = 0; te[7] = 0; te[11] = 0; te[15] = 1;
}

// The palette and static skin attributes of an animator's parts (createAnimator `gpu`). Entries are shared by every
// bone (of any part) with the same node and skin transform, so one palette serves the whole figure. A geometry keeps
// the attributes of the palette layout it was given (`userData.gpuSkinKey`): animators built over the same parts (a
// template's Rigs) lay the palette out the same way and reuse them.
function buildGpuSkin(entries) {
  const keyOf = new Map(), slots = [];
  const slot = (node, skin) => {
    const k = skin ? `${node}|${skin.elements.join(',')}` : `${node}|rigid`;
    let i = keyOf.get(k);
    if (i == null) { i = slots.length; keyOf.set(k, i); slots.push({ node, skin }); }
    return i;
  };
  for (const entry of entries) entry.slots = entry.bones ? entry.bones.map((b) => slot(b.node, b.skin)) : [slot(entry.part.block, null)];
  const key = [...keyOf.keys()].join(';');
  let over = 0;
  for (const entry of entries) {
    const g = entry.part.geometry;
    const pkey = `${key}#${entry.slots.join(',')}`;
    if (g.userData?.gpuSkinKey === pkey && g.attributes.skinIndex) continue;
    const packed = packSkinInfluences(g.attributes.position.count, entry.bones ?? null, entry.slots);
    over += packed.over;
    g.setAttribute('skinIndex', new THREE.BufferAttribute(packed.index, 4));
    g.setAttribute('skinWeight', new THREE.BufferAttribute(packed.weight, 4));
    (g.userData ??= {}).gpuSkinKey = pkey;
  }
  let layoutId = LAYOUT_IDS.get(key);
  if (layoutId == null) LAYOUT_IDS.set(key, (layoutId = LAYOUT_IDS.size + 1));
  const state = {
    slots, palette: new Float32Array(slots.length * 12), count: slots.length, version: 0, over, layoutId,
    // The posed positions of one of the parts on the CPU (skinVertices), for what reads vertices (picking:
    // engine/scene.js raycastMesh); computed when asked, once per update.
    positions(geometry) {
      let c = cache.get(geometry);
      if (!c) cache.set(geometry, (c = { version: -1, attr: new THREE.BufferAttribute(new Float32Array(geometry.attributes.position.count * 3), 3) }));
      if (c.version !== state.version) { skinVertices(geometry, state.palette, c.attr.array); c.version = state.version; c.attr.bounds = null; }
      return c.attr;
    },
  };
  const cache = new WeakMap();
  return state;
}
