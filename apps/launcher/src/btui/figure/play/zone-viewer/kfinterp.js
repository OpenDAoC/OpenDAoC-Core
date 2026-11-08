// Keyframe interpolation of figure animation (.kfa NiKeyframeData) as game1127 does it, as plain math with no imports
// (node tests: kfinterp.test.ts). Quaternions are arrays [w, x, y, z], the order the files store them in.
//
// The controller (0x6e0650, NiKeyframeController::Update) samples each key group at the clip time through the
// key type's interpolator:
//   rotation 0x6df1a0 -> table 0x9a4100: 1 linear 0x6e4b10 (slerp), 2 Bezier 0x6e3140 (squad through the
//     intermediates 0x68fb70, filled by 0x6e3190), 3 TCB 0x6e5a40 (squad through the A / B quaternions of 0x6e5a90,
//     filled by 0x6e5cf0), 4 XYZ 0x6e3a20 (three float groups, angles about X, Y, Z: q = qZ * qY * qX, order table
//     0x98cce8 row 0; every shipped clip has order 0);
//   translation 0x6df7a0 -> table 0x9a40ec and float 0x6dfdc0 -> table 0x9a40d8: 1 linear, 2 Bezier (Hermite 0x6ee380
//     with the stored tangents: key i's out tangent, key i+1's in tangent), 3 TCB (Hermite with the Kochanek-Bartels
//     tangents of 0x6e6290, filled by 0x6e6330 with mirrored neighbours at the ends).
// Every quaternion key group is first put in one hemisphere (0x6df4c0: a key whose dot with the one before is
// negative is negated; w clamped to [-1, 1]). Slerp is the client's fast approximation 0x6901a0 (a corrected lerp,
// then normalised), which does not flip to the short arc itself.
//
// Time: the controller's cycle (0x67c130): the clip's animnifs.csv 'type' (col 6) makes every bone loop ('loop') or
// clamp (anything else) over that controller's own start / stop times (loader 0x459c31 rewrites the flags; frequency 1).
//
// Translation stripping (0x49b715, per bone of a clip as it starts, flag +0x25 of the bone's blender): a bone takes the
// clip's translations only if it is bone 0 'Bip01', 1 'Bip01 Pelvis', 0x30 'Bip01 L Thigh' or 0x36 'Bip01 R Thigh'
// (figures/animnode.dat lines), or the clip has animnifs.csv col 11 'No Strip'; every other bone keeps the
// translation its node has (0x49bb1d writes none). The loader also deletes the translation and scale keys of the bones
// 0x459a36 lists unless the clip is No Strip (0x459c31 -> 0x6e0890 / 0x6e0910), so those bones keep their bind scale.

export const KEY_LINEAR = 1, KEY_BEZIER = 2, KEY_TCB = 3, KEY_XYZ = 4;

// ---- strip rules ----------------------------------------------------------
const ROOT_BONES = new Set([0, 1, 0x30, 0x36]);
// 0x459a36: bones whose translation and scale keys the loader deletes (No Strip clips keep them)
const SCALE_STRIPPED = [[3, 5], [6, 10], [12, 21], [26, 34], [39, 47], [52, 53], [58, 59], [65, 93], [94, 121]];
/** Whether bone `bone` (animnode.dat line) takes a clip's translations (0x49b715). */
export function takesTranslation(bone, noStrip = false) {
  return !!noStrip || bone == null || ROOT_BONES.has(bone);
}
/** Whether bone `bone` keeps a clip's scale keys (0x459c31 / 0x459a36). */
export function keepsScale(bone, noStrip = false) {
  return !!noStrip || bone == null || !SCALE_STRIPPED.some(([a, b]) => bone >= a && bone <= b);
}

// ---- time -----------------------------------------------------------------
/** 0x67c130: the time a controller samples for clip time `t`, looping or clamping over [lo, hi]. */
export function cycleTime(t, lo, hi, loop) {
  if (!(hi >= lo)) return t; // a controller without keys (start FLT_MAX, stop -FLT_MAX)
  if (loop) {
    const span = hi - lo;
    if (span === 0) return lo;
    t = ((t - lo) % span) + lo;
    if (t < lo) t += span;
  }
  return t > hi ? hi : t < lo ? lo : t;
}

// The two keys around `t` and the fraction between them (the key search of 0x6df1a0 / 0x6df7a0 / 0x6dfdc0: the
// segment ends at the first key at or after t). Before the first key or after the last one the end key holds.
function segment(times, t, out) {
  const n = times.length;
  if (n === 1 || t <= times[0]) { out[0] = 0; out[1] = 0; out[2] = 0; return out; }
  if (t >= times[n - 1]) { out[0] = n - 1; out[1] = n - 1; out[2] = 0; return out; }
  let lo = 0, hi = n - 1;
  while (hi - lo > 1) {
    const mid = (lo + hi) >> 1;
    if (times[mid] < t) lo = mid; else hi = mid;
  }
  out[0] = lo; out[1] = hi;
  out[2] = (t - times[lo]) / (times[hi] - times[lo]);
  return out;
}
const seg = [0, 0, 0];

// ---- quaternion math (0x68f9b0 product, 0x68fa40 conjugate, 0x68fae0 log, 0x690100 exp) ---------------------
export function qmul(a, b, out = [0, 0, 0, 0]) {
  const w = a[0] * b[0] - a[1] * b[1] - a[2] * b[2] - a[3] * b[3];
  const x = a[0] * b[1] + a[1] * b[0] + a[2] * b[3] - a[3] * b[2];
  const y = a[0] * b[2] + a[2] * b[0] + a[3] * b[1] - a[1] * b[3];
  const z = a[0] * b[3] + a[3] * b[0] + a[1] * b[2] - a[2] * b[1];
  out[0] = w; out[1] = x; out[2] = y; out[3] = z;
  return out;
}
const conj = (q) => [q[0], -q[1], -q[2], -q[3]];
function qlog(q) {
  const a = q[0] <= -1 ? Math.PI : q[0] >= 1 ? 0 : Math.acos(q[0]);
  const s = Math.sin(a);
  const k = Math.abs(s) >= 0.001 ? a / s : 1;
  return [0, k * q[1], k * q[2], k * q[3]];
}
function qexp(v) {
  const a = Math.sqrt(v[1] * v[1] + v[2] * v[2] + v[3] * v[3]);
  const s = Math.sin(a);
  const k = Math.abs(s) >= 0.001 ? s / a : 1;
  return [Math.cos(a), k * v[1], k * v[2], k * v[3]];
}
// (not Math.hypot: Chrome's optimiser calls it as a builtin with boxed arguments, which allocated ~60 bytes per sample
// and doubled the cost of every slerp; measured in the page 2026-10-12)
function normalize(q) {
  const l = Math.sqrt(q[0] * q[0] + q[1] * q[1] + q[2] * q[2] + q[3] * q[3]) || 1;
  q[0] /= l; q[1] /= l; q[2] /= l; q[3] /= l;
  return q;
}

/** 0x6901a0: game1127's slerp (a lerp with a correction on the fraction, normalised; no short-arc flip). */
export function slerp(p, q, t, out = [0, 0, 0, 0]) {
  const d = p[0] * q[0] + p[1] * q[1] + p[2] * q[2] + p[3] * q[3];
  const k = 1 - d * 0.8227969;
  let u;
  if (t > 0.5) {
    const s = 1 - t;
    u = 1 - (k * k * 0.5854922 * ((2 * s - 3) * s + 1) + 1) * s;
  } else {
    u = (k * k * 0.5854922 * ((2 * t - 3) * t + 1) + 1) * t;
  }
  out[0] = p[0] + (q[0] - p[0]) * u;
  out[1] = p[1] + (q[1] - p[1]) * u;
  out[2] = p[2] + (q[2] - p[2]) * u;
  out[3] = p[3] + (q[3] - p[3]) * u;
  return normalize(out);
}

// 0x68fa70: squad(t; p, a, b, q) = slerp(slerp(p, q, t), slerp(a, b, t), 2t(1 - t))
const sq1 = [0, 0, 0, 0], sq2 = [0, 0, 0, 0];
function squad(t, p, a, b, q, out) {
  slerp(p, q, t, sq1);
  slerp(a, b, t, sq2);
  return slerp(sq1, sq2, 2 * t * (1 - t), out);
}

// The derived values of a rotation key group, computed once (the client's FillDerivedVals at load): the keys in one
// hemisphere, and per key the Bezier intermediate or the TCB A / B quaternions.
function rotationKeys(keys) {
  if (keys._gb) return keys._gb;
  // (worked out with an array per quaternion, then packed flat below)
  const n = keys.times.length, v = keys.values;
  const q = [];
  for (let i = 0; i < n; i++) q.push([v[i * 4], v[i * 4 + 1], v[i * 4 + 2], v[i * 4 + 3]]);
  // 0x6df4c0
  for (let i = 0; i + 1 < n; i++) {
    const a = q[i], b = q[i + 1];
    if (a[0] * b[0] + a[1] * b[1] + a[2] * b[2] + a[3] * b[3] < 0) { b[0] = -b[0]; b[1] = -b[1]; b[2] = -b[2]; b[3] = -b[3]; }
  }
  for (const k of q) k[0] = Math.max(-1, Math.min(1, k[0]));
  const gb = { q, a: null, b: null };
  if (n > 1 && keys.type === KEY_BEZIER) {
    // 0x6e3190 -> 0x68fb70 Intermediate(prev, cur, next) = cur * exp(-(log(cur^-1 next) + log(cur^-1 prev)) / 4),
    // the end keys standing in for their missing neighbour; one quaternion serves both sides of a key
    gb.a = q.map((cur, i) => {
      const prev = q[Math.max(0, i - 1)], next = q[Math.min(n - 1, i + 1)];
      const c = conj(cur), l1 = qlog(qmul(c, next)), l2 = qlog(qmul(c, prev));
      return qmul(cur, qexp([0, -0.25 * (l1[1] + l2[1]), -0.25 * (l1[2] + l2[2]), -0.25 * (l1[3] + l2[3])]));
    });
    gb.b = gb.a;
  } else if (n > 1 && keys.type === KEY_TCB) {
    // 0x6e5cf0 -> 0x6e5a90(cur; prev, next), the end keys standing in for their missing neighbour:
    //   Lp = log(prev^-1 cur), Ln = log(cur^-1 next), s = 1 / (t_next - t_prev)
    //   out (A) = cur * exp((TS - Ln) / 2), TS = (t_cur - t_prev) s (1-T) [(1+C)(1+B) Lp + (1-C)(1-B) Ln]
    //   in  (B) = cur * exp((Lp - TD) / 2), TD = (t_next - t_cur) s (1-T) [(1-C)(1+B) Lp + (1+C)(1-B) Ln]
    const tcb = keys.tcb, times = keys.times;
    gb.a = []; gb.b = [];
    for (let i = 0; i < n; i++) {
      const ip = Math.max(0, i - 1), inx = Math.min(n - 1, i + 1);
      const cur = q[i], prev = q[ip], next = q[inx];
      const lp = qlog(qmul(conj(prev), cur)), ln = qlog(qmul(conj(cur), next));
      const T = tcb ? tcb[i * 3] : 0, C = tcb ? tcb[i * 3 + 1] : 0, B = tcb ? tcb[i * 3 + 2] : 0;
      const span = times[inx] - times[ip];
      const s = span !== 0 ? 1 / span : 0;
      const fo = (times[i] - times[ip]) * s, fi = (times[inx] - times[i]) * s;
      const ts = (j) => fo * (1 - T) * ((1 + C) * (1 + B) * lp[j] + (1 - C) * (1 - B) * ln[j]);
      const td = (j) => fi * (1 - T) * ((1 - C) * (1 + B) * lp[j] + (1 + C) * (1 - B) * ln[j]);
      gb.a.push(qmul(cur, qexp([0, 0.5 * (ts(1) - ln[1]), 0.5 * (ts(2) - ln[2]), 0.5 * (ts(3) - ln[3])])));
      gb.b.push(qmul(cur, qexp([0, 0.5 * (lp[1] - td(1)), 0.5 * (lp[2] - td(2)), 0.5 * (lp[3] - td(3))])));
    }
  }
  // kept flat (4 numbers a key): an array per quaternion cost ~80 bytes each, ~15 MB over a zone's animations
  const flat = (list) => { const f = new Float64Array(n * 4); list.forEach((k, i) => f.set(k, i * 4)); return f; };
  const packed = { q: flat(q), a: gb.a ? flat(gb.a) : null, b: null };
  packed.b = gb.b === gb.a ? packed.a : gb.b ? flat(gb.b) : null;
  Object.defineProperty(keys, '_gb', { value: packed, enumerable: false });
  return packed;
}

const rp = [0, 0, 0, 0], rq = [0, 0, 0, 0], ra = [0, 0, 0, 0], rb = [0, 0, 0, 0]; // sampleRotation's keys
const load4 = (f, o, out) => { out[0] = f[o]; out[1] = f[o + 1]; out[2] = f[o + 2]; out[3] = f[o + 3]; return out; };

/** A quaternion rotation key group at time `t` ([w, x, y, z]). */
export function sampleRotation(keys, t, out = [0, 0, 0, 0]) {
  // (the cache read and the key search inline: as calls, Chrome boxed the time and allocated on every sample)
  const gb = keys._gb ?? rotationKeys(keys);
  const times = keys.times, n = times.length;
  let i = 0, j = 0, u = 0;
  if (n === 1 || t <= times[0]) { /* the first key holds */ } else if (t >= times[n - 1]) { i = j = n - 1; } else {
    let lo = 0, hi = n - 1; // as segment()
    while (hi - lo > 1) { const mid = (lo + hi) >> 1; if (times[mid] < t) lo = mid; else hi = mid; }
    i = lo; j = hi; u = (t - times[lo]) / (times[hi] - times[lo]);
  }
  const Q = gb.q;
  if (i === j) return load4(Q, i * 4, out);
  const p = load4(Q, i * 4, rp), q = load4(Q, j * 4, rq);
  if (gb.a) return squad(u, p, load4(gb.a, i * 4, ra), load4(gb.b, j * 4, rb), q, out);
  return slerp(p, q, u, out);
}

// 0x6ee380: Hermite between p0 (out tangent m0) and p1 (in tangent m1)
const hermite = (u, p0, m0, p1, m1) => {
  const d = p1 - p0;
  return ((d * 3 - (m0 + m0 + m1) + (m0 + m1 - (d + d)) * u) * u + m0) * u + p0;
};

// TCB tangents of a float / vector key group, once: per component the in (DS, +0x18) and out (DD, +0x1c) tangents of
// 0x6e6290: d0 = v - prev, d1 = next - v, s = 2 / (dt0 + dt1)
//   in  = s dt0 / 2 [(1-T)(1-C)(1+B) d0 + (1-T)(1+C)(1-B) d1]
//   out = s dt1 / 2 [(1-T)(1+C)(1+B) d0 + (1-T)(1-C)(1-B) d1]
// with the end keys given a mirrored neighbour (2 v0 - v1, 2 vn - vn-1) and intervals of 1 (0x6e6330).
function tcbTangents(keys, size) {
  if (keys._gb) return keys._gb;
  const n = keys.times.length, v = keys.values, times = keys.times, tcb = keys.tcb;
  const tin = new Float64Array(n * size), tout = new Float64Array(n * size);
  for (let i = 0; i < n && n > 1; i++) {
    const T = tcb ? tcb[i * 3] : 0, C = tcb ? tcb[i * 3 + 1] : 0, B = tcb ? tcb[i * 3 + 2] : 0;
    const dt0 = i === 0 || i === n - 1 ? 1 : times[i] - times[i - 1];
    const dt1 = i === 0 || i === n - 1 ? 1 : times[i + 1] - times[i];
    const s = 2 / (dt0 + dt1);
    for (let c = 0; c < size; c++) {
      const cur = v[i * size + c];
      const prev = i > 0 ? v[(i - 1) * size + c] : 2 * cur - v[(i + 1) * size + c];
      const next = i < n - 1 ? v[(i + 1) * size + c] : 2 * cur - v[(i - 1) * size + c];
      const d0 = cur - prev, d1 = next - cur;
      tin[i * size + c] = s * dt0 * 0.5 * (1 - T) * ((1 - C) * (1 + B) * d0 + (1 + C) * (1 - B) * d1);
      tout[i * size + c] = s * dt1 * 0.5 * (1 - T) * ((1 + C) * (1 + B) * d0 + (1 - C) * (1 - B) * d1);
    }
  }
  const gb = { tin, tout };
  Object.defineProperty(keys, '_gb', { value: gb, enumerable: false });
  return gb;
}

/** A float (size 1) or vector (size 3) key group at time `t`, into `out` (an array of `size`). */
export function sampleKeys(keys, t, size, out = new Array(size).fill(0)) {
  segment(keys.times, t, seg);
  const i = seg[0], j = seg[1], u = seg[2]; // (no destructuring: it allocated an iterator per sample)
  const v = keys.values;
  if (i === j) { for (let c = 0; c < size; c++) out[c] = v[i * size + c]; return out; }
  if (keys.type === KEY_BEZIER && keys.tangents) {
    // stored per key: in tangent (size floats) then out tangent
    const tg = keys.tangents;
    for (let c = 0; c < size; c++) out[c] = hermite(u, v[i * size + c], tg[(i * 2 + 1) * size + c], v[j * size + c], tg[j * 2 * size + c]);
    return out;
  }
  if (keys.type === KEY_TCB) {
    const gb = keys._gb ?? tcbTangents(keys, size), tin = gb.tin, tout = gb.tout;
    for (let c = 0; c < size; c++) out[c] = hermite(u, v[i * size + c], tout[i * size + c], v[j * size + c], tin[j * size + c]);
    return out;
  }
  for (let c = 0; c < size; c++) out[c] = v[i * size + c] + (v[j * size + c] - v[i * size + c]) * u;
  return out;
}

const one = [0];
export const sampleFloat = (keys, t) => sampleKeys(keys, t, 1, one)[0];

// 0x6e3a20: XYZ rotation keys, angles about X, Y and Z (a group without keys is 0), combined q = qZ * qY * qX.
const ex = [0, 0, 0, 0], ey = [0, 0, 0, 0], ez = [0, 0, 0, 0], exy = [0, 0, 0, 0];
const axisQuat = (a, axis, out) => {
  const s = Math.sin(a * 0.5);
  out[0] = Math.cos(a * 0.5); out[1] = axis === 0 ? s : 0; out[2] = axis === 1 ? s : 0; out[3] = axis === 2 ? s : 0;
  return out;
};
export function sampleEuler(groups, t, out = [0, 0, 0, 0]) {
  const angle = (g) => (g ? sampleFloat(g, t) : 0);
  axisQuat(angle(groups[0]), 0, ex);
  axisQuat(angle(groups[1]), 1, ey);
  axisQuat(angle(groups[2]), 2, ez);
  return qmul(ez, qmul(ey, ex, exy), out);
}
