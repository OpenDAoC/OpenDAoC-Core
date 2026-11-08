// The NetImmerse particle system of game1127's effect NIFs, as its statically linked Gamebryo runs it. Its one import
// (engine/fx-particles.js) has none, so node tests can run it (particles.test.ts); game/nifeffect.js draws it on the
// CPU, game/effectbatch.js on the GPU.
//
// NiParticleSystemController (vtable 0x90a5e8):
//   Update 0x72a770: the controller's scaled time t (NiTimeController); on the first update the system is stepped from
//     the emit start to t in 1/30 s steps; if t went back (the controller looped) and resetParticleSystem is set, every
//     particle goes. Then 0x72a300(t).
//   0x72a300(t): if t < last (looped): last -= (stop - start) x frequency (or all cleared when resetting). Each living
//     particle is updated (0x72a1c0); then births: rate = birthRate when emit flag bit 0 is set, else (the pool size)
//     / lifespan when the controller's span is longer than the lifespan, else / (emitStop - emitStart); between
//     max(emitStart, lastEmit) and min(t, emitStop) floor(span x rate) are born and lastEmit moves on by count / rate
//     (otherwise lastEmit = t). Births stop while numValid + 1 >= the pool size.
//   Birth 0x7287d0 (rand() / 32767 = r): age (t - lastEmit) r, speed + speedRandom (r - 0.5), declination
//     + declinationVar (2r - 1), planar angle likewise, velocity (cos p sin d, sin p sin d, cos d) x speed, lifespan
//     + lifespanVar (r - 0.5), position ((r - 0.5) x emitter dimensions); with an emitter node both are turned into the
//     particles' frame and the emitter's offset added; colour = initial colour, radius = initial size, size 1; then
//     the modifiers' birth hooks (+0x40) and an update (0x72a1c0 as new).
//   Particle update 0x72a1c0: age += t - last (a new one: born at t - age); past its lifespan it dies (0x728750);
//     otherwise the modifiers update it (+0x3c, at t + the loop offset) and it moves by velocity x (t - last).
// Modifiers (each names the next):
//   NiGravity 0x72cff0: type 0 (planar) pushes along `direction`, type 1 (spherical) towards `position`, the force
//     x exp(-decay x distance) when decay != 0; velocity += that x 1.6 x (t - particle's last update).
//   NiParticleBomb 0x72ca00: between start and start + duration, velocity += dir x deltaV x k x dt (dir from the
//     bomb: spherical, cylindrical about `direction`, or planar +-direction; k 1, linear (decay - d) / decay, or
//     exp(-d / decay); past `decay` nothing for decay types 1 and 2).
//   NiParticleGrowFade 0x72b150: size = min(age / grow (generation 0 only), (lifespan - age) / fade (last
//     generation only)), at least DAT_0098cea0 (0 here).
//   NiParticleColorModifier 0x72ae60: colour = the NiColorData keys at age / lifespan (clamped to the keys), each
//     channel clamped to 0..1.
//   NiParticleRotation 0x72b4d0 (birth: the fixed axis, or a random unit one) / 0x72b3d0 (angle += (t - last update)
//     x speed, wrapped to 2 pi; past 20 pi it restarts at 0).

// GPU mode (options.gpu, engine/fx-particles.js): the births, each particle's first update and the deaths run here as
// below; the rest of a particle's life is drawn by the vertex shader from the record written after its first update
// (this.rec, this.clock: the controller time without its loops, as the particles see it).
// Analytic emission (options.emit = engine/fx-particles.js analyticEmission()): the emit clock below runs as ever, but
// a step's births are not made here: the step leaves { clock, lastEmit before it as a clock, births after and before it } in
// this.ring (the newest emit.slots of them) and the vertex shader makes the particles. The file's particles still go
// through the record path.

import { REC, REC_FLAGS } from '../engine/fx-particles.js';
import { hypot3 } from '../engine/math.js';

export const RAND_MAX = 32767;

// NiTimeController's scaled time: t x frequency + phase, then the cycle type (flags bits 1-2: 0 loop, 1 reverse,
// 2 clamp) over [start, stop].
export function scaledTime(c, t) {
  const lo = c.start ?? 0, hi = c.stop ?? 0;
  let s = t * (c.frequency ?? 1) + (c.phase ?? 0);
  const span = hi - lo;
  const cycle = ((c.flags ?? 0) >> 1) & 3;
  if (cycle === 2) return Math.min(hi, Math.max(lo, s));
  if (!(span > 0)) return lo;
  if (cycle === 1) {
    // reverse: forwards then backwards over 2 x span
    let u = (s - lo) % (2 * span);
    if (u < 0) u += 2 * span;
    return u <= span ? lo + u : hi - (u - span);
  }
  s = lo + ((s - lo) % span);
  if (s < lo) s += span;
  return s;
}

// Linear interpolation of a key group ({ type, times, values }) with `size` values a key; clamped at both ends.
export function sampleKeys(keys, t, size, out) {
  const { times, values } = keys;
  const n = times.length;
  let i = 0;
  if (t <= times[0]) i = -1;
  else if (t >= times[n - 1]) i = n - 1;
  else while (i < n - 2 && times[i + 1] <= t) i++;
  if (i < 0 || i >= n - 1) {
    const k = i < 0 ? 0 : n - 1;
    for (let j = 0; j < size; j++) out[j] = values[k * size + j];
    return out;
  }
  const f = (t - times[i]) / Math.max(times[i + 1] - times[i], 1e-9);
  for (let j = 0; j < size; j++) out[j] = values[i * size + j] + (values[(i + 1) * size + j] - values[i * size + j]) * f;
  return out;
}

const TWO_PI = Math.PI * 2;
const ZERO3 = [0, 0, 0];
const _col4 = [0, 0, 0, 0];

// The simulation of one NiParticleSystemController over its NiParticlesData.
//   ctrl: the parsed controller; data: the parsed NiParticlesData (numVertices, vertices, colors, sizes, radii /
//   particleRadius, rotations); modifiers: the parsed modifier chain (in order); colorData(block): the NiColorData a
//   colour modifier names; rand(): 0..32767 like the CRT's.
export class ParticleSystem {
  /**
   * @param {any} ctrl @param {any} data @param {any[]} [modifiers]
   * @param {{ colorData?: (ref: number) => any, rand?: () => number, rotating?: boolean, gpu?: boolean, emit?: any }} [options]
   */
  constructor(ctrl, data, modifiers = [], { colorData = () => null, rand = () => Math.floor(Math.random() * (RAND_MAX + 1)), rotating = false, gpu = false, emit = null } = {}) {
    this.ctrl = ctrl;
    this.modifiers = modifiers.map((m) => (m.type === 'NiParticleColorModifier' ? { ...m, keys: colorData(m.colorData)?.keys ?? null } : m));
    this.rand = rand;
    const max = (this.max = Math.max(ctrl.particles?.length ?? 0, data.numVertices ?? 0));
    this.pos = new Float32Array(max * 3);
    // births and the colour modifier write colours only when the data has them (0x7287d0 / 0x72ae60); without them
    // the quads are drawn white (D3D's default diffuse)
    this.hasColors = !!data.colors;
    this.col = new Float32Array(max * 4);
    this.radius = new Float32Array(max);
    this.size = new Float32Array(max);
    this.angle = new Float32Array(max); // the rotation about each particle's axis (NiRotatingParticles)
    this.rotating = rotating;
    this.data = data;
    this.gpu = gpu || !!emit;
    this.emit = emit; // set again by a pooled instance's start (game/effectbatch.js)
    this.ring = new Float64Array(4 * (emit?.slots ?? 0)); // circular: clock, lastEmit (clock), births after, before
    this.ringHead = 0; // the next record's place
    this.ringLen = 0;
    this.born = 0; // births so far (analytic emission)
    this.rec = this.gpu ? new Float32Array(Math.min(max, 64) * REC) : null; // grows with the live count (record)
    this.spare = []; // dead particles' objects, for the next births
    /** @type {any[]} */
    this.particles = [];
    this.last = 0; // +0x44
    this.lastEmit = 0; // +0xf0
    this.first = true; // +0xec
    this.clock = 0; // the controller time the particles have lived (no loops), gpu mode
    this.reset();
  }

  // The state the controller starts from (a pooled effect instance starts again with it, game/effectbatch.js).
  reset() {
    const { ctrl, data } = this;
    this.col.fill(1);
    this.radius.fill(ctrl.initialSize ?? data.particleRadius ?? 1);
    this.size.fill(1);
    this.angle.fill(0);
    this.particles = [];
    // the file's particles (numValid of them), each moved to the vertex slot of its index
    const fileParticles = (ctrl.particles ?? []).slice(0, ctrl.numValid ?? 0);
    fileParticles.forEach((p, i) => {
      const v = p.vertex < (data.numVertices ?? 0) ? p.vertex : i;
      if (data.vertices) for (let j = 0; j < 3; j++) this.pos[i * 3 + j] = data.vertices[v * 3 + j];
      if (data.colors) for (let j = 0; j < 4; j++) this.col[i * 4 + j] = data.colors[v * 4 + j];
      if (data.radii) this.radius[i] = data.radii[v];
      else if (data.particleRadius != null) this.radius[i] = data.particleRadius;
      if (data.sizes) this.size[i] = data.sizes[v];
      if (data.rotations) this.angle[i] = 2 * Math.acos(Math.max(-1, Math.min(1, data.rotations[v * 4])));
      // (the shape births give them: one object shape for every particle keeps the per-frame loops monomorphic)
      this.particles.push({ velocity: [...p.velocity], axis: [...p.axis], age: p.age, lifespan: p.lifespan, lastUpdate: p.lastUpdate, generation: p.generation, recorded: false });
    });
    this.last = 0; // +0x44
    this.lastEmit = 0; // +0xf0
    this.first = true; // +0xec
    this.clock = 0;
    this.ringHead = 0;
    this.ringLen = 0;
    this.born = 0;
  }

  get count() { return this.particles.length; }

  r01() { return this.rand() / RAND_MAX; }

  // 0x72a770: `t` is the effect's time; `emitter` = { rot: [9] row-major (emitter -> particle frame), offset: [3] } or
  // null (no emitter node: the particles' own frame).
  /** @param {number} t @param {{ rot: number[], offset: number[] } | null} [emitter] */
  update(t, emitter = null) {
    const c = this.ctrl;
    const st = scaledTime(c, t);
    if (st < this.last && c.resetParticleSystem) { this.particles.length = 0; this.first = true; }
    if (this.first) {
      let f = c.emitStart ?? 0;
      this.last = f;
      while (st - f > 0.0001) { this.step(f, emitter); f += 1 / 30; }
    }
    this.step(st, emitter);
  }

  // 0x72a300
  /** @param {number} t @param {{ rot: number[], offset: number[] } | null} emitter */
  step(t, emitter) {
    const c = this.ctrl;
    if (this.first) { this.last = t; this.lastEmit = t; }
    let loopOffset = 0;
    if (t < this.last) {
      loopOffset = ((c.stop ?? 0) - (c.start ?? 0)) * (c.frequency ?? 1);
      if (!c.resetParticleSystem) this.last -= loopOffset;
      else { this.lastEmit = 0; this.last = 0; this.particles.length = 0; }
    }
    this.clock += t - this.last;
    const step = t - this.last, P = this.particles;
    for (let i = 0; i < P.length; i++) {
      const p = P[i];
      if (p.recorded) {
        // GPU mode: only the age and the death (0x72a1c0); the record carries the rest
        p.age += step;
        if (p.age > p.lifespan) { this.kill(i); i--; }
        continue;
      }
      if (!this.updateParticle(i, t, loopOffset, false)) i--;
      else if (this.gpu) this.record(i);
    }
    // births
    const max = this.max;
    let rate;
    if ((c.emitFlags ?? 0) & 1) rate = c.birthRate ?? 0;
    else if ((c.stop ?? 0) - (c.start ?? 0) > (c.lifespan ?? 0)) rate = max / (c.lifespan || 1e-6);
    else rate = max / (((c.emitStop ?? 0) - (c.emitStart ?? 0)) || 1e-6);
    let count = 0, nextEmit = t;
    if (t >= (c.emitStart ?? 0)) {
      const from = Math.max(c.emitStart ?? 0, this.lastEmit);
      const to = Math.min(t, c.emitStop ?? 0);
      if (to > from && rate > 0) {
        count = Math.floor((to - from) * rate) & 0xffff;
        nextEmit = count / rate + this.lastEmit;
      }
    }
    const emitFrom = this.lastEmit;
    if (this.emit && count > 0) {
      // the shader's births (fx-particles.js analyticEmission: the pool cannot fill, so all count of them)
      const cap = this.emit.slots;
      if (this.ring.length < cap * 4) { this.ring = new Float64Array(cap * 4); this.ringHead = 0; this.ringLen = 0; }
      const r = this.ring, o = this.ringHead * 4;
      r[o] = this.clock; r[o + 1] = this.clock - (t - emitFrom); r[o + 3] = this.born;
      this.born += count;
      r[o + 2] = this.born;
      this.ringHead = (this.ringHead + 1) % cap;
      if (this.ringLen < cap) this.ringLen++;
      count = 0;
    }
    while (count > 0 && this.particles.length + 1 < max) {
      count--;
      const i = this.birth(t, emitFrom, emitter);
      if (this.updateParticle(i, t, 0, true) && this.gpu) this.record(i);
    }
    this.lastEmit = nextEmit;
    this.last = t;
    this.first = false;
  }

  // 0x7287d0
  /** @param {number} t @param {number} lastEmit @param {{ rot: number[], offset: number[] } | null} emitter */
  birth(t, lastEmit, emitter) {
    const c = this.ctrl;
    const i = this.particles.length;
    const age = (t - lastEmit) * this.r01();
    const speed = (this.r01() - 0.5) * (c.speedRandom ?? 0) + (c.speed ?? 0);
    const decl = (this.r01() * 2 - 1) * (c.declinationVar ?? 0) + (c.declination ?? 0);
    const planar = (this.r01() * 2 - 1) * (c.planarAngleVar ?? 0) + (c.planarAngle ?? 0);
    let vx = Math.cos(planar) * Math.sin(decl) * speed, vy = Math.sin(planar) * Math.sin(decl) * speed, vz = Math.cos(decl) * speed;
    const lifespan = (this.r01() - 0.5) * (c.lifespanVar ?? 0) + (c.lifespan ?? 0);
    const d = c.emitterDimensions ?? ZERO3;
    const rz = this.r01(), ry = this.r01(), rx = this.r01();
    let px = (rx - 0.5) * d[0], py = (ry - 0.5) * d[1], pz = (rz - 0.5) * d[2];
    if (emitter) {
      // both turned into the particles' frame, the emitter's offset added
      const R = emitter.rot, o = emitter.offset;
      const tx = R[0] * vx + R[1] * vy + R[2] * vz, ty = R[3] * vx + R[4] * vy + R[5] * vz, tz = R[6] * vx + R[7] * vy + R[8] * vz;
      vx = tx; vy = ty; vz = tz;
      const qx = R[0] * px + R[1] * py + R[2] * pz, qy = R[3] * px + R[4] * py + R[5] * pz, qz = R[6] * px + R[7] * py + R[8] * pz;
      px = qx + o[0]; py = qy + o[1]; pz = qz + o[2];
    }
    this.pos[i * 3] = px; this.pos[i * 3 + 1] = py; this.pos[i * 3 + 2] = pz;
    if (this.hasColors && c.initialColor) this.col.set(c.initialColor, i * 4);
    this.radius[i] = c.initialSize ?? 1;
    this.size[i] = 1;
    this.angle[i] = 0;
    // a dead particle's object is taken again (no garbage per birth)
    const particle = this.spare.pop() ?? { velocity: [0, 0, 0], axis: [0, 0, 0], age: 0, lifespan: 0, lastUpdate: 0, generation: 0, recorded: false };
    particle.velocity[0] = vx; particle.velocity[1] = vy; particle.velocity[2] = vz;
    particle.axis[0] = 0; particle.axis[1] = 0; particle.axis[2] = 0;
    particle.age = age; particle.lifespan = lifespan; particle.lastUpdate = t - age; particle.generation = 0; particle.recorded = false;
    this.particles.push(particle);
    // the modifiers' birth hooks: NiParticleRotation's axis
    for (const m of this.modifiers) {
      if (m.type !== 'NiParticleRotation') continue;
      if (!m.randomAxis) { particle.axis[0] = m.axis[0]; particle.axis[1] = m.axis[1]; particle.axis[2] = m.axis[2]; }
      else {
        const z = Math.cos(this.r01() * Math.PI), s = Math.sqrt(1 - z * z), phi = this.r01() * TWO_PI;
        particle.axis[0] = Math.cos(phi) * s; particle.axis[1] = Math.sin(phi) * s; particle.axis[2] = z;
      }
      this.angle[i] = 0;
    }
    return i;
  }

  // 0x72a1c0; false when the particle died (it was removed: the last one moved into its slot)
  updateParticle(i, t, loopOffset, isNew) {
    const p = this.particles[i];
    let from;
    if (!isNew) { p.age += t - this.last; from = this.last; } else from = t - p.age;
    if (p.age > p.lifespan) { this.kill(i); return false; }
    const now = t + loopOffset;
    for (const m of this.modifiers) this.modify(m, i, p, now);
    const dt = t - from;
    this.pos[i * 3] += dt * p.velocity[0];
    this.pos[i * 3 + 1] += dt * p.velocity[1];
    this.pos[i * 3 + 2] += dt * p.velocity[2];
    p.lastUpdate = t;
    return true;
  }

  modify(m, i, p, t) {
    const v = p.velocity;
    if (m.type === 'NiGravity') {
      const x = this.pos[i * 3], y = this.pos[i * 3 + 1], z = this.pos[i * 3 + 2];
      let ax, ay, az;
      if (m.gravityType === 1) {
        let dx = m.position[0] - x, dy = m.position[1] - y, dz = m.position[2] - z;
        const dist = hypot3(dx, dy, dz);
        if (dist !== 0) { dx /= dist; dy /= dist; dz /= dist; }
        const k = m.decay ? Math.exp(-dist * m.decay) : 1;
        ax = dx * k * m.force; ay = dy * k * m.force; az = dz * k * m.force;
      } else {
        let k = 1;
        if (m.decay) {
          const d = (m.position[0] - x) * m.direction[0] + (m.position[1] - y) * m.direction[1] + (m.position[2] - z) * m.direction[2];
          k = Math.exp(-Math.abs(d) * m.decay);
        }
        ax = k * m.direction[0] * m.force; ay = k * m.direction[1] * m.force; az = k * m.direction[2] * m.force;
      }
      const dt = t - p.lastUpdate;
      v[0] += ax * 1.6 * dt; v[1] += ay * 1.6 * dt; v[2] += az * 1.6 * dt;
    } else if (m.type === 'NiParticleBomb') {
      const from = Math.max(m.start, p.lastUpdate), to = Math.min(t, m.start + m.duration);
      if (to <= from) return;
      let dx = this.pos[i * 3] - m.position[0], dy = this.pos[i * 3 + 1] - m.position[1], dz = this.pos[i * 3 + 2] - m.position[2];
      let dist = hypot3(dx, dy, dz);
      if (m.decayType !== 0 && dist >= m.decay) return;
      const [nx, ny, nz] = m.direction;
      if (m.symmetryType === 0) { if (dist) { dx /= dist; dy /= dist; dz /= dist; } }
      else {
        const along = dx * nx + dy * ny + dz * nz;
        if (m.symmetryType === 2) {
          const s = along >= 0 ? 1 : -1;
          dist = Math.abs(along); dx = nx * s; dy = ny * s; dz = nz * s;
        } else {
          dx -= along * nx; dy -= along * ny; dz -= along * nz;
          dist = hypot3(dx, dy, dz);
          if (dist) { dx /= dist; dy /= dist; dz /= dist; }
        }
      }
      const k = m.decayType === 1 ? (m.decay - dist) / m.decay : m.decayType === 2 ? Math.exp(-dist / m.decay) : 1;
      const dv = k * m.deltaV * (to - from);
      v[0] += dx * dv; v[1] += dy * dv; v[2] += dz * dv;
    } else if (m.type === 'NiParticleGrowFade') {
      let grow = 1, fade = 1;
      if (p.generation === 0 && p.age < m.grow) grow = p.age / m.grow;
      if (p.generation === (this.ctrl.spawnGenerations ?? 0) && p.lifespan - p.age < m.fade) fade = (p.lifespan - p.age) / m.fade;
      this.size[i] = Math.max(0, Math.min(grow, fade));
    } else if (m.type === 'NiParticleColorModifier') {
      if (!this.hasColors || !m.keys?.times?.length) return;
      const n = m.keys.times.length;
      const a = Math.min(Math.max(p.age / p.lifespan, m.keys.times[0]), m.keys.times[n - 1]);
      const c = sampleKeys(m.keys, a, 4, _col4);
      for (let j = 0; j < 4; j++) this.col[i * 4 + j] = Math.min(1, Math.max(0, c[j]));
    } else if (m.type === 'NiParticleRotation') {
      let a = this.angle[i] + (t - p.lastUpdate) * m.rotationSpeed;
      if (a > 10 * TWO_PI) a = 0;
      else while (a > TWO_PI) a -= TWO_PI;
      this.angle[i] = a;
    }
  }

  // GPU mode: the particle's record once its first update is done (engine/fx-particles.js REC)
  record(i) {
    if ((i + 1) * REC > this.rec.length) { const g = new Float32Array(Math.min(this.max, (i + 1) * 2) * REC); g.set(this.rec); this.rec = g; }
    const p = this.particles[i], r = this.rec, o = i * REC;
    r[o] = this.pos[i * 3]; r[o + 1] = this.pos[i * 3 + 1]; r[o + 2] = this.pos[i * 3 + 2]; r[o + 3] = this.clock;
    r[o + 4] = p.velocity[0]; r[o + 5] = p.velocity[1]; r[o + 6] = p.velocity[2]; r[o + 7] = p.age;
    r[o + 8] = p.lifespan; r[o + 9] = this.radius[i]; r[o + 10] = this.size[i]; r[o + 11] = this.angle[i];
    r[o + 12] = this.col[i * 4]; r[o + 13] = this.col[i * 4 + 1]; r[o + 14] = this.col[i * 4 + 2]; r[o + 15] = this.col[i * 4 + 3];
    r[o + REC_FLAGS] = (p.generation === 0 ? 1 : 0) | (p.generation === (this.ctrl.spawnGenerations ?? 0) ? 2 : 0);
    p.recorded = true;
  }

  // 0x728750: the last particle takes the dead one's place
  kill(i) {
    const last = this.particles.length - 1;
    this.spare.push(this.particles[i]);
    if (i !== last) {
      // (element copies: copyWithin's call costs more than these few floats; a kill per particle per lifespan)
      const r = this.rec;
      if (r && this.particles[last].recorded) for (let k = 0, a = i * REC, b = last * REC; k < REC; k++) r[a + k] = r[b + k];
      this.particles[i] = this.particles[last];
      const pos = this.pos, col = this.col;
      pos[i * 3] = pos[last * 3]; pos[i * 3 + 1] = pos[last * 3 + 1]; pos[i * 3 + 2] = pos[last * 3 + 2];
      col[i * 4] = col[last * 4]; col[i * 4 + 1] = col[last * 4 + 1]; col[i * 4 + 2] = col[last * 4 + 2]; col[i * 4 + 3] = col[last * 4 + 3];
      this.radius[i] = this.radius[last];
      this.size[i] = this.size[last];
      this.angle[i] = this.angle[last];
    }
    this.particles.length = last;
  }
}
