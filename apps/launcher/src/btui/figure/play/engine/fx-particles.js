// GPU particles for the effect NIFs' NetImmerse particle systems (game/particles.js runs the controller, game/
// effectbatch.js draws them through the renderer's effect batches, renderer.js fxInst 2).
//
// The split: the CPU keeps what is sequential in the controller - the births (rand(), the emit clock and its quirks,
// the pool limit numValid + 1 < size, the emitter node's turn at the birth), each particle's FIRST update (0x72a1c0
// with the modifiers' first-step quirks) and the deaths (age += t - last, kill-swap 0x728750, so the pool order is
// the client's). It writes one record per particle when the particle's first update is done; from then on every
// modifier the record's system has is a closed form of the particle's age, so the vertex shader draws the particle
// from its record and the system's clock alone:
//   position  P1 + V1 s + 1/2 A s^2   (s = clock - T0; NiGravity planar, no decay: velocity += A dt each update, A =
//                                      direction x force x 1.6, then position += velocity dt - the continuous limit)
//   angle     angle1 + spin s         (NiParticleRotation: + (t - last) x speed each update; wrapping by 2 pi as
//                                      0x72b3d0 does leaves cos / sin as they are)
//   size      NiParticleGrowFade 0x72b150 of the age (generation flags in the record), else the record's
//   colour    NiParticleColorModifier 0x72ae60 keys at age / lifespan (clamped to the keys, each channel to 0..1),
//             else the record's
// A system with NiParticleBomb, spherical NiGravity or a decaying NiGravity is not a closed form (the velocity
// change depends on where the particle is): analyticParticles() says null and game/effectbatch.js runs it on the CPU
// (nifeffect.js updateParticles) as before.
// The only difference from the per-frame CPU integration is its step: CPU semi-implicit Euler adds 0.8 |A| s dt over
// s seconds at frame step dt (1.3 units after 1 s of a 100-unit gravity at 60 fps); particles.test / fx-particles
// tests bound it.

// Record layout (floats; 5 vec4 attributes: imat0..3 and icolor in the renderer's particle mode)
export const REC = 20;
// 0-2 P1, 3 T0 (the system's clock at the first update)
// 4-6 V1, 7 age at T0
// 8 lifespan, 9 radius, 10 size (without GrowFade), 11 angle at T0
// 12-15 colour (stored, gamma; without a colour modifier)
// 16 the effect batch entry (written by the batch when packing), 17 flags (1 generation 0, 2 last generation)
export const REC_ENTRY = 16, REC_FLAGS = 17;
// floats an effect batch entry (16 texels): world (0-3), opacity | clock + emissive (4), the base / dark / detail /
// glow stage affines (5-12, two texels each), ambient (13), diffuse (14), spare (15); game/effectbatch.js
export const FX_ENTRY = 64;
export const COLOR_KEYS = 6; // effects/*.nif colour modifiers have at most 6 keys (1804 of them, all linear)

// The closed-form parameters of a modifier chain, or null when one of its modifiers is not a closed form.
//   accel [3] (x 1.6), spin (rad / s), grow / fade (seconds; growFade false without NiParticleGrowFade), color keys
//   ({ times, values } of the last colour modifier that has keys) and the flags the shader needs.
/** @param {any[]} modifiers (with NiParticleColorModifier keys resolved, particles.js ParticleSystem.modifiers) */
export function analyticParticles(modifiers, { hasColors = false, rotating = false } = {}) {
  const p = { accel: [0, 0, 0], spin: 0, growFade: false, grow: 0, fade: 0, colorTimes: null, colorValues: null, hasColors, rotating };
  for (const m of modifiers) {
    if (m.type === 'NiParticleBomb') return null;
    if (m.type === 'NiGravity') {
      if (m.gravityType !== 0 || m.decay) return null;
      for (let j = 0; j < 3; j++) p.accel[j] += m.direction[j] * m.force * 1.6;
    } else if (m.type === 'NiParticleRotation') p.spin += m.rotationSpeed;
    else if (m.type === 'NiParticleGrowFade') { p.growFade = true; p.grow = m.grow; p.fade = m.fade; }
    else if (m.type === 'NiParticleColorModifier' && hasColors && m.keys?.times?.length) {
      if (m.keys.times.length > COLOR_KEYS) return null;
      p.colorTimes = m.keys.times;
      p.colorValues = m.keys.values;
    }
  }
  return p;
}

const TWO_PI = Math.PI * 2;

// The JS twin of fxParticle below (tests; it must stay the same arithmetic). `rec` / `o`: the record; out = { pos [3],
// half (radius x size), angle, color [4] (stored, gamma) }.
export function fxParticleState(rec, o, p, clock, out) {
  const s = clock - rec[o + 3];
  const age = rec[o + 7] + s;
  for (let j = 0; j < 3; j++) out.pos[j] = rec[o + j] + rec[o + 4 + j] * s + 0.5 * p.accel[j] * s * s;
  out.angle = (rec[o + 11] + p.spin * s) % TWO_PI;
  let size = rec[o + 10];
  const life = rec[o + 8], flags = rec[o + REC_FLAGS];
  if (p.growFade) {
    let grow = 1, fade = 1;
    if (flags & 1 && age < p.grow) grow = age / p.grow;
    if (flags & 2 && life - age < p.fade) fade = (life - age) / p.fade;
    size = Math.max(0, Math.min(grow, fade));
  }
  out.half = rec[o + 9] * size;
  if (p.colorTimes) {
    const T = p.colorTimes, V = p.colorValues, n = T.length;
    const a = Math.min(Math.max(age / life, T[0]), T[n - 1]);
    let i = 0;
    if (a <= T[0]) i = -1;
    else if (a >= T[n - 1]) i = n - 1;
    else while (i < n - 2 && T[i + 1] <= a) i++;
    for (let j = 0; j < 4; j++) {
      let v;
      if (i < 0 || i >= n - 1) v = V[(i < 0 ? 0 : n - 1) * 4 + j];
      else {
        const f = (a - T[i]) / Math.max(T[i + 1] - T[i], 1e-9);
        v = V[i * 4 + j] + (V[(i + 1) * 4 + j] - V[i * 4 + j]) * f;
      }
      out.color[j] = Math.min(1, Math.max(0, v));
    }
  } else for (let j = 0; j < 4; j++) out.color[j] = rec[o + 12 + j];
  if (!p.rotating) out.angle = 0;
  return out;
}

// The uniforms of a system's closed form, as the renderer sets them (fxp*).
export function fxParticleUniforms(p) {
  const times = new Float32Array(COLOR_KEYS), values = new Float32Array(COLOR_KEYS * 4);
  const n = p.colorTimes ? p.colorTimes.length : 0;
  for (let i = 0; i < n; i++) { times[i] = p.colorTimes[i]; for (let j = 0; j < 4; j++) values[i * 4 + j] = p.colorValues[i * 4 + j]; }
  return {
    accel: new Float32Array(p.accel), spin: p.spin, growFade: p.growFade ? 1 : 0, grow: p.grow, fade: p.fade,
    colorN: n, colorTimes: times, colorValues: values, rotating: p.rotating ? 1 : 0,
  };
}

// ---- births on the GPU (analytic emission) ---------------------------------------------------------------------------
// The births of a system can leave the CPU too when nothing in them depends on the pool or the draw order:
//   - the values: the client's rand() is the CRT's (0x7710ad: holdrand x 0x343fd + 0x269ec3, >> 16 & 0x7fff, per
//     thread), seeded from the clock (0x7710a0 with GetTickCount / time() at start-up and on later paths) and drawn by
//     every system of the game (61 callers: sounds, combat, figures, ...), so the values a particle gets are not a
//     sequence the particles own: any stream of independent rand() values (0..32767 / 32767) is as faithful. Here
//     value i of birth g is a hash of (instance seed, g, i) quantised to rand()'s 32,768 steps.
//   - the emit clock stays the CPU's, exactly (particles.js step: rate, count = floor(span x rate) & 0xffff, lastEmit
//     += count / rate, the catch-up's 1/30 s steps, the empty step after a wrap, emitStart / emitStop): it is O(1) a
//     step. A step with births leaves one record { its clock, lastEmit before it (as a clock), births so far } in a
//     ring (EMIT_RING texels); the shader finds birth g's step by binary search and draws the birth 0x7287d0 (age =
//     (t - lastEmit) r, speed, declination, planar angle, lifespan, position in the emitter's dimensions, the emitter's
//     turn), the first update 0x72a1c0 (velocity += A age, position += age x velocity, angle = age x spin; dead when
//     age > lifespan) and the closed form after it (fxParticle). So the particles are the CPU path's with other
//     random values: the same births at the same frames from the same windows.
//   - kept on the CPU (analyticEmission says null): a pool that could fill (births stop at numValid + 1 >= size; the
//     live bound below must stay under it), a draw order that matters (a system's quads are drawn in pool order and
//     kill-swap reorders the pool: only a commutative blend - dst ONE, source-only src factor, no z write - may draw
//     them in birth order), an emitter that moves against the particles' frame (each birth takes the emitter's turn
//     at its step), a colour left by the slot's last occupant (data colours without initialColor), resetting systems,
//     spawn generations.
// The file's own particles (numValid) stay on the record path (they are in the pool from the start and die with their
// lifespans).

// The constants of a system's analytic emission, or null when its births must stay on the CPU.
//   ctrl: NiParticleSystemController; data: NiParticlesData; params: analyticParticles(); commutes: the material's
//   blend is order-free; emitterStatic: the emitter node does not move against the particle node; max: the pool size.
//   slots: the most births alive at once (+ margin): births alive at T were born at steps in [T - maxLife, T], at most
//   rate x maxLife + 1 of them a cycle (the emit clock is floor((t - L) rate) after its first step, +1 for that step's
//   emitStart base, +2 across a wrap).
/** @param {any} ctrl @param {any} data @param {any} params @param {{ commutes?: boolean, emitterStatic?: boolean, max?: number }} [o] */
export function analyticEmission(ctrl, data, params, { commutes = false, emitterStatic = false, max = 0 } = {}) {
  const c = ctrl;
  if (!params || !commutes || !emitterStatic) return null;
  if (c.resetParticleSystem || (c.spawnGenerations ?? 0) !== 0) return null;
  const hasColors = !!data?.colors;
  if (hasColors && !c.initialColor) return null;
  let rate;
  if ((c.emitFlags ?? 0) & 1) rate = c.birthRate ?? 0;
  else if ((c.stop ?? 0) - (c.start ?? 0) > (c.lifespan ?? 0)) rate = max / (c.lifespan || 1e-6);
  else rate = max / (((c.emitStop ?? 0) - (c.emitStart ?? 0)) || 1e-6);
  if (!(rate > 0) || !isFinite(rate)) return null;
  const maxLife = (c.lifespan ?? 0) + Math.abs(c.lifespanVar ?? 0) / 2;
  const slots = Math.ceil(rate * maxLife) + 6;
  if ((c.numValid ?? 0) + slots + 2 > max || slots > 4096) return null;
  const d = c.emitterDimensions ?? [0, 0, 0];
  const col = hasColors ? c.initialColor : [1, 1, 1, 1];
  return {
    slots, maxLife,
    birth: new Float32Array([
      c.speed ?? 0, c.speedRandom ?? 0, c.declination ?? 0, c.declinationVar ?? 0,
      c.planarAngle ?? 0, c.planarAngleVar ?? 0, c.lifespan ?? 0, c.lifespanVar ?? 0,
      d[0], d[1], d[2], c.initialSize ?? 1,
      col[0], col[1], col[2], col[3],
      3, 0, 0, 0, // the record flags: generation 0 is also the last (spawnGenerations 0)
    ]),
  };
}

// lowbias32 (fxHash in the GLSL below: the same uint arithmetic)
export function fxHash(x) {
  x = (x ^ (x >>> 16)) >>> 0;
  x = Math.imul(x, 0x7feb352d) >>> 0;
  x = (x ^ (x >>> 15)) >>> 0;
  x = Math.imul(x, 0x846ca68b) >>> 0;
  return (x ^ (x >>> 16)) >>> 0;
}
// birth g of the instance `seed`: its hash base; value i as rand() (0..32767) and / 32767 as the controller uses it
export function fxBirthBase(seed, g) { return fxHash((Math.imul(seed >>> 0, 0x85ebca6b) ^ fxHash(g >>> 0)) >>> 0); }
export function fxRandInt(base, i) { return (fxHash((base + Math.imul(i, 0x9e3779b9)) >>> 0) >>> 17) & 0x7fff; }
export const fxRand = (base, i) => fxRandInt(base, i) / 32767;

// An emitting instance's entry (game/effectbatch.js, 32 floats): 0-15 the particle node's world, then texel 4: the
// system's clock, the instance's seed, the births so far, the first texel of its ring; texel 5: the ring's length and
// the births before its oldest step. A ring texel: the step's clock, lastEmit before it (as a clock), the births after
// and before it.
export const EMIT_CLOCK = 16, EMIT_SEED = 17, EMIT_BORN = 18, EMIT_RING = 19, EMIT_RING_N = 20, EMIT_RING_BASE = 21;

// The JS twin of fxEmit below: slot `slot` of the entry at `o` in `ent` (its ring at texel ent[o + EMIT_RING] of
// `tex`, 4 floats a texel) as a record (REC floats into `rec`), or false when that slot holds no live particle. `ep`:
// analyticEmission(); `p`: analyticParticles(); `rot` (9, row-major) / `off` (3): the emitter in the particles' frame.
export function fxEmitRecord(ent, o, tex, slot, ep, p, rot, off, rec) {
  const P = ep.birth;
  const T = ent[o + EMIT_CLOCK], g = ent[o + EMIT_BORN] - 1 - slot;
  const r0 = ent[o + EMIT_RING], n = ent[o + EMIT_RING_N];
  if (g < 0 || n <= 0 || g < ent[o + EMIT_RING_BASE]) return false;
  let lo = 0, hi = n - 1;
  while (lo < hi) { const mid = (lo + hi) >> 1; if (tex[(r0 + mid) * 4 + 2] > g) hi = mid; else lo = mid + 1; }
  const at = (r0 + lo) * 4;
  if (tex[at + 2] <= g) return false;
  const st = tex[at], w = tex[at + 1];
  const base = fxBirthBase(ent[o + EMIT_SEED], g);
  const age0 = (st - w) * fxRand(base, 0);
  const speed = (fxRand(base, 1) - 0.5) * P[1] + P[0];
  const decl = (fxRand(base, 2) * 2 - 1) * P[3] + P[2];
  const planar = (fxRand(base, 3) * 2 - 1) * P[5] + P[4];
  const life = (fxRand(base, 4) - 0.5) * P[7] + P[6];
  const rz = fxRand(base, 5), ry = fxRand(base, 6), rx = fxRand(base, 7);
  if (age0 > life || T - st + age0 > life) return false;
  const v = [Math.cos(planar) * Math.sin(decl) * speed, Math.sin(planar) * Math.sin(decl) * speed, Math.cos(decl) * speed];
  const q = [(rx - 0.5) * P[8], (ry - 0.5) * P[9], (rz - 0.5) * P[10]];
  const A = p.accel;
  for (let i = 0; i < 3; i++) {
    const vi = rot[i * 3] * v[0] + rot[i * 3 + 1] * v[1] + rot[i * 3 + 2] * v[2];
    const qi = rot[i * 3] * q[0] + rot[i * 3 + 1] * q[1] + rot[i * 3 + 2] * q[2] + off[i];
    // the first update 0x72a1c0: velocity += A x age, then position += age x velocity
    const v1 = vi + A[i] * age0;
    rec[i] = qi + age0 * v1;
    rec[4 + i] = v1;
  }
  rec[3] = st; rec[7] = age0;
  rec[8] = life; rec[9] = P[11]; rec[10] = 1; rec[11] = (age0 * p.spin) % TWO_PI;
  rec[12] = P[12]; rec[13] = P[13]; rec[14] = P[14]; rec[15] = P[15];
  rec[REC_FLAGS] = P[16];
  return true;
}

// The vertex shader's births (renderer.js VERT includes it after FX_PARTICLE_GLSL and its fxTexel / fxTexelAt): the
// record of slot `slot` of the emitting entry `ent` and the system's clock, or false. The arithmetic of fxEmitRecord.
// Uniforms (renderer draw(), from the batch's fxEmit): fxeSlots slots an entry, fxeP the birth constants
// (analyticEmission birth), fxeRot / fxeOff the emitter.
export const FX_EMIT_GLSL = `
uniform int fxeSlots;
uniform vec4 fxeP[5];
uniform mat3 fxeRot;
uniform vec3 fxeOff;
uint fxHash(uint x) { x ^= x >> 16; x *= 0x7feb352du; x ^= x >> 15; x *= 0x846ca68bu; x ^= x >> 16; return x; }
float fxRand(uint base, uint i) { return float((fxHash(base + i * 0x9e3779b9u) >> 17) & 0x7fffu) / 32767.0; }
bool fxEmit(int ent, int slot, out vec4 r0, out vec4 r1, out vec4 r2, out vec4 r3, out float flags, out float clock) {
  vec4 a = fxTexel(ent, 4), b = fxTexel(ent, 5);
  clock = a.x;
  float g = a.z - 1.0 - float(slot);
  int ring = int(a.w), n = int(b.x);
  r0 = vec4(0.0); r1 = vec4(0.0); r2 = vec4(0.0); r3 = vec4(0.0); flags = 0.0;
  if (g < 0.0 || n <= 0 || g < b.y) return false;
  int lo = 0, hi = n - 1;
  for (int it = 0; it < 13 && lo < hi; it++) { int mid = (lo + hi) >> 1; if (fxTexelAt(ring + mid).z > g) hi = mid; else lo = mid + 1; }
  vec4 e = fxTexelAt(ring + lo);
  if (e.z <= g) return false;
  float st = e.x, w = e.y;
  uint base = fxHash((uint(a.y) * 0x85ebca6bu) ^ fxHash(uint(g)));
  float age0 = (st - w) * fxRand(base, 0u);
  float speed = (fxRand(base, 1u) - 0.5) * fxeP[0].y + fxeP[0].x;
  float decl = (fxRand(base, 2u) * 2.0 - 1.0) * fxeP[0].w + fxeP[0].z;
  float planar = (fxRand(base, 3u) * 2.0 - 1.0) * fxeP[1].y + fxeP[1].x;
  float life = (fxRand(base, 4u) - 0.5) * fxeP[1].w + fxeP[1].z;
  float rz = fxRand(base, 5u), ry = fxRand(base, 6u), rx = fxRand(base, 7u);
  if (age0 > life || clock - st + age0 > life) return false;
  vec3 v = fxeRot * (vec3(cos(planar) * sin(decl), sin(planar) * sin(decl), cos(decl)) * speed);
  vec3 q = fxeRot * (vec3(rx - 0.5, ry - 0.5, rz - 0.5) * fxeP[2].xyz) + fxeOff;
  vec3 v1 = v + fxpAccel * age0;
  r0 = vec4(q + age0 * v1, st);
  r1 = vec4(v1, age0);
  r2 = vec4(life, fxeP[2].w, 1.0, mod(age0 * fxpSpin, 6.28318530718));
  r3 = fxeP[3];
  flags = fxeP[4].x;
  return true;
}
`;

// The vertex shader's half (renderer.js VERT includes it): the particle's place in its system's frame, its half size,
// angle and stored colour from its record (r0..r3, flags) at the system's clock.
export const FX_PARTICLE_GLSL = `
uniform vec3 fxpAccel;
uniform float fxpSpin;
uniform bool fxpGrowFade;
uniform float fxpGrow;
uniform float fxpFade;
uniform int fxpColorN;
uniform float fxpColorT[${COLOR_KEYS}];
uniform vec4 fxpColorV[${COLOR_KEYS}];
uniform bool fxpRotating;
void fxParticle(vec4 r0, vec4 r1, vec4 r2, vec4 r3, float flags, float clock, out vec3 pos, out float halfSize, out float angle, out vec4 col) {
  float s = clock - r0.w;
  float age = r1.w + s;
  pos = r0.xyz + r1.xyz * s + 0.5 * fxpAccel * s * s;
  angle = mod(r2.w + fxpSpin * s, 6.28318530718);
  float size = r2.z;
  float life = r2.x;
  int fl = int(flags + 0.5);
  if (fxpGrowFade) {
    float grow = 1.0, fade = 1.0;
    if ((fl & 1) != 0 && age < fxpGrow) grow = age / fxpGrow;
    if ((fl & 2) != 0 && life - age < fxpFade) fade = (life - age) / fxpFade;
    size = max(0.0, min(grow, fade));
  }
  halfSize = r2.y * size;
  col = r3;
  if (fxpColorN > 0) {
    int n = fxpColorN;
    float a = clamp(age / life, fxpColorT[0], fxpColorT[n - 1]);
    vec4 v = fxpColorV[n - 1];
    if (a <= fxpColorT[0]) v = fxpColorV[0];
    else if (a < fxpColorT[n - 1]) {
      for (int i = 0; i < ${COLOR_KEYS - 1}; i++) {
        if (i >= n - 1) break;
        if (a < fxpColorT[i + 1]) {
          float f = (a - fxpColorT[i]) / max(fxpColorT[i + 1] - fxpColorT[i], 1e-9);
          v = fxpColorV[i] + (fxpColorV[i + 1] - fxpColorV[i]) * f;
          break;
        }
      }
    }
    col = clamp(v, 0.0, 1.0);
  }
  if (!fxpRotating) angle = 0.0;
}
`;
