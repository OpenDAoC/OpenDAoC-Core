// game1127's rules for spell visual effects, as plain functions (no imports, so node tests can run them;
// spellfx-rules.test.ts). The tables are the server's effect/spell/<id> answer (src/server/zone-viewer/spell-effects.ts):
// `spell` a spells.csv row, `effects` its speffects.csv rows by id.
//
// An effect is started on an object by 0x4336cf (from 0x4346ed for the cast effects, 0x412ef9 for the landing ones):
// the speffects row gives the NIF, attach node, duration (ms), rate (%), track angle, auto scale, spin axis and angle;
// the call adds the delay (ms) before it starts and, for a projectile, the object it flies from. The object keeps up to
// 20 such slots (obj+0xe0c + k * 0x74): a slot waits out its delay (elapsed counts up from -delay, 0x432c60), then
// loads the NIF (0x46c36b), plays it at elapsed x rate (0x42e225) and is dropped once elapsed reaches the duration.

export const MAX_SLOTS = 20; // 0x4336cf / 0x432c60 loop to 0x14
export const SPELL_NIF_LIMIT = 1500; // spnifs.csv ids; MonEffectNifs.csv ones are 10000 + id

// The caster's effects of SpellCastAnimation 0x72 (handler 0x413df3 -> 0x42629d): `ms` the cast time (tenths x 100),
// `playAnims` 0 when the spell's Play Anims is 2 and the caster is moving or in attack mode (0x413df3, castanim.js
// castPlaysAnims), else 1.
//   ms 0: Effect3 at once.
//   else: Effect1A at once; with anims Effect1B at once and Effect2 after 1 s; Effect3 at ms - 1000 (at once when
//   that is not above 0). Each with its own speffects duration.
// Anims (castanim.js runs them): Anim1 at once for its clip's length (0x42c5ff(anim1, 0, 0, 1)); Anim2 queued 1 s on
// (0x42c6de, EDI 1000) when ms > 1500, held for ms - 1500 (ms when the spell removes cast effects); Anim3 queued at
// ms - 500 (EDI ecx - 0x1f4) when ms > 500 and nothing is removed; all category 1. Sounds (0x4547d9 kind): 0 at the start, 1 after 1 s when
// ms > 1500, 2 at ms - 500 when ms > 500 (kind 2 at once for an instant cast).
/** @param {any} spell @param {number} ms @param {number} [playAnims] */
export function castPlan(spell, ms, playAnims = 1) {
  /** @type {{ id: number, delay: number }[]} */
  const effects = [];
  /** @type {{ anim: number, delay: number, length?: number }[]} */
  const anims = [];
  /** @type {{ kind: number, delay: number }[]} */
  const sounds = [];
  if (!spell) return { effects, anims, sounds };
  if (ms === 0) {
    effects.push({ id: spell.effect3, delay: 0 });
    sounds.push({ kind: 2, delay: 0 });
    return { effects: effects.filter((e) => e.id > 0), anims, sounds };
  }
  effects.push({ id: spell.effect1a, delay: 0 });
  if (playAnims) {
    effects.push({ id: spell.effect1b, delay: 0 });
    effects.push({ id: spell.effect2, delay: 1000 });
  }
  effects.push({ id: spell.effect3, delay: Math.max(0, ms - 1000) });
  if (spell.anims[0] && playAnims) anims.push({ anim: spell.anims[0], delay: 0, length: 0 });
  sounds.push({ kind: 0, delay: 0 });
  const removes = spell.remove.a || spell.remove.b || spell.remove.e2 || spell.remove.e3;
  let castMs = ms;
  if (spell.focusCasterFx) castMs = 60000;
  if (spell.anims[1] && castMs > 1500) {
    if (playAnims) anims.push({ anim: spell.anims[1], delay: 1000, length: removes ? castMs : castMs - 1500 });
    sounds.push({ kind: 1, delay: 1000 });
  }
  if (spell.anims[2] && castMs > 500 && !removes) {
    if (playAnims) anims.push({ anim: spell.anims[2], delay: castMs - 500 });
    sounds.push({ kind: 2, delay: castMs - 500 });
  }
  return { effects: effects.filter((e) => e.id > 0), anims, sounds };
}

// SpellEffectAnimation 0x1B (handler 0x412f8d). `pkt` = { caster, target, boltMs (the packet's u16, tenths), noBolt
// (byte 8), result (byte 9) }; `casterKnown` whether the caster object is drawn.
//   result 4 is a hit (0) that may be drawn twice as far (the 0x4336cf distance check takes 4096 instead of 2048).
//   remove: the caster's Effect1A / 1B / 2 / 3 NIFs the spell's remove flags name (0x433cde), then Anim3 (`anims`, 100 ms
//     on) and sound 2.
//   castMs: the bolt time (x 100, at least 500) when Play Anims is 1: the cast effects play again (0x42629d).
//   first: the projectile from the caster (when the spell has one and the caster is known; lag delays it and shortens
//     its flight, at least 500 ms; its duration is the flight or the row's), else the buildup (not for results 2 / 3;
//     the flight or the row's duration); the second effect then waits lag + flight, or 2 s after a buildup.
//   second: with noBolt the pulse effect (and nothing else: no sound); else results 0 / 3 the resist effect, result 2
//     the radius effect (when the spell has one), otherwise the target effect; with the row's own duration.
//   sound: kind 4 for a hit, 5 for a resist.
/**
 * @param {any} spell @param {Record<number, any>} effects
 * @param {{ target?: number, boltMs?: number, noBolt?: number, result?: number }} pkt @param {{ casterKnown?: boolean }} [options]
 */
export function effectPlan(spell, effects, pkt, { casterKnown = true } = {}) {
  /** @type {{ remove: number[], castMs: number | null, starts: { id: number, ms: number, delay: number, source: boolean }[], sound: number | null, anim3: boolean, anims: { anim: number, delay: number, length: number }[], far: boolean }} */
  const out = { remove: [], castMs: null, starts: [], sound: null, anim3: false, anims: [], far: false };
  if (!spell) return out;
  let result = pkt.result ?? 0;
  if (result === 4) { result = 0; out.far = true; }
  const nifOf = (id) => effects[id]?.nifId ?? 0;
  const flagged = [[spell.remove.a, spell.effect1a], [spell.remove.b, spell.effect1b], [spell.remove.e2, spell.effect2], [spell.remove.e3, spell.effect3]];
  for (const [on, id] of flagged) if (on) out.remove.push(nifOf(id));
  // the caster's Anim3 queued 100 ms on (0x4130ad: 0x42c6de(anim3, 0, 1, 0), EDI 0x64), whatever it is
  if (out.remove.length) { out.anim3 = true; if (spell.anims[2]) out.anims.push({ anim: spell.anims[2], delay: 100, length: 0 }); }
  if (!pkt.target || !spell.id) return out;
  const fail23 = result === 2 || result === 3;
  const resisted = result === 0 || result === 3;
  let bolt = pkt.boltMs ? Math.max(500, pkt.boltMs * 100) : 0;
  if (spell.playAnims === 1) out.castMs = bolt;
  let lag = 0, delay = 0, first = { id: 0, ms: -1, source: false };
  if (!pkt.noBolt) {
    if (spell.projectile && casterKnown) {
      if (spell.projectileLag) { lag = spell.projectileLag; if (bolt) bolt = Math.max(500, bolt - lag); }
      const ms = bolt || (effects[spell.projectile]?.duration ?? 0);
      first = { id: spell.projectile, ms, source: true };
      delay = lag + ms;
    } else if (spell.buildup) {
      const id = fail23 ? 0 : spell.buildup;
      first = { id, ms: bolt || (effects[id]?.duration ?? 0), source: false };
      delay = 2000;
    }
  }
  if (first.id) out.starts.push({ id: first.id, ms: first.ms, delay: lag, source: first.source });
  let second;
  if (pkt.noBolt) second = spell.pulse;
  else if (resisted) second = spell.resist;
  else if (fail23 && spell.radius) second = spell.radius;
  else second = spell.target;
  if (second) out.starts.push({ id: second, ms: -1, delay, source: false });
  if (!pkt.noBolt) out.sound = result !== 0 ? 4 : 5;
  return out;
}

// The /effects choice (DAT_00f96fa4: 0 all, 1 self, 2 none, 3 group) as 0x4336cf applies it to spell NIFs (below
// 1500, and MonEffect ones it is not asked to force): self draws only what involves us (as target, caster, source,
// or our pet), group also what involves a group member.
export function effectShown(mode, { mine = false, group = false } = {}) {
  if (mode === 2) return false;
  if (mode === 1) return mine;
  if (mode === 3) return mine || group;
  return true;
}

// Whether 0x4336cf takes a new effect into the object's slots: the same NIF without a node is not started twice (with
// a node the client compares the node string's address with the slot's copy, which never matches); a free slot is one
// without an effect that is not waiting out a delay. Returns the slot index or -1.
export function freeSlot(slots, nifId, node) {
  if (!node) for (const s of slots) if (s && s.nifId === nifId) return -1;
  for (let i = 0; i < MAX_SLOTS; i++) if (!slots[i]) return i;
  return -1;
}

// 0x42e225: the NIF's time and, for a projectile, how far along it is (0..1; the placement clamps it to 0.99,
// 0x46cb35). Past duration - 0.1 s a projectile's NIF runs 5 x faster (its impact plays out).
// A row's Rate 0 plays at 1 (0x42e225 multiplies only by a non-zero rate) and then gets no 5 x run-out (that term is
// multiplied by the rate itself).
export function slotTime(elapsed, duration, rate, projectile) {
  let time = rate ? elapsed * rate : elapsed;
  let frac = 0;
  if (projectile) {
    frac = elapsed / (duration - 0.1);
    if (frac >= 1) { time += (elapsed - (duration - 0.1)) * (rate || 0) * 5; frac = 1; }
    else if (!(frac > 0)) frac = 0;
  }
  return { time, frac };
}

// VisualEffect 0x4C subcode 3 (0x423d77): the five bytes' low nibbles that are set count the hexes on the creature;
// the client then starts MonEffectSets.csv set 0x4a + count (75-79: 'warlock1' .. 'warlock5') on it (0x433beb), none
// for 0.
export function hexEffectSet(bytes = []) {
  let n = 0;
  for (const b of bytes.slice(0, 5)) if (b & 0xf) n++;
  return n ? 0x4a + n : 0;
}

// The caster's set of a focus spell (0x42629d, not for an instant cast): Focus CasterFX, a MonEffectSets.csv set
// started on the caster in its set group 0 (0x433beb(caster, 0)) with the flag [obj+0xdbc] = 1, so the focus drop
// (0x4333b5) clears it again. (castPlan times the anims / sounds of such a spell as a 60 s cast.)
/** @param {any} spell @param {number} ms */
export function castSets(spell, ms) {
  return spell && ms !== 0 && spell.focusCasterFx ? [{ group: 0, set: spell.focusCasterFx }] : [];
}

// The sounds of a 0x1B (0x412f8d), from its effectPlan: with any remove flag the cast sound (kind 2) on the caster
// at once (kept in [obj+0x178c]: an interrupt stops it); unless noBolt the hit (4) / miss (5) sound at the target, at
// once (0x41330e: not when the effect lands).
/** @param {{ remove: number[], sound: number | null }} plan */
export function effectSounds(plan) {
  /** @type {{ kind: number, on: 'caster' | 'target' }[]} */
  const out = [];
  if (plan.remove.length) out.push({ kind: 2, on: 'caster' });
  if (plan.sound != null) out.push({ kind: plan.sound, on: 'target' });
  return out;
}

// The speffects row whose focus fields 0x412f8d hands to 0x4332e3 (its local_1c): the projectile (when the spell has
// one and the caster is known), else the buildup (0 for results 2 / 3); none with noBolt or without a target.
/** @param {any} spell @param {{ target?: number, noBolt?: number, result?: number }} pkt @param {{ casterKnown?: boolean }} [options] */
export function focusFrom(spell, pkt, { casterKnown = true } = {}) {
  if (!spell?.id || !pkt.target || pkt.noBolt || !casterKnown) return 0;
  if (spell.projectile) return spell.projectile;
  const r = pkt.result === 4 ? 0 : pkt.result ?? 0;
  return spell.buildup && r !== 2 && r !== 3 ? spell.buildup : 0;
}

// ---- focus (0x4332e3 start, 0x43342c each frame, 0x4333b5 drop) ----
// A 0x1B whose projectile / buildup row (effectPlan focus) has a speffects 'Focus Effect' (+0x9c) starts a focus on
// the caster, when the caster is a player object ([obj+0xda6] == 4): [obj+0x1944] the focus effect, [+0x15e] Freq ms
// (+0x9e), [+0xd9e] Speed (+0xa0, units / s), [+0x1878] Timeout (+0xa2, ms -> s), [+0xd98] the target. TargetFX
// (+0xa4) is a MonEffectSets.csv set started on the target in its set group 1 (0x433beb(target, 1); skipped while
// the target's [obj+0x470] is set, not identified). A new focus effect (not the one running) fires at once (the
// freq timer [+0x9c] is zeroed); the same one keeps its timer.
/** @param {any} row the speffects row */
export function focusOf(row) {
  const f = row?.focus;
  if (!f || !f.effect) return null;
  return { effect: f.effect, freq: f.freq / 1000, speed: f.speed, timeout: f.timeout / 1000, targetFx: f.targetFx };
}

/** @param {any} prev the caster's running focus (or null) @param {any} focus focusOf() @param {number} target */
export function focusStart(prev, focus, target) {
  return { ...focus, target, timer: prev && prev.effect === focus.effect ? prev.timer : 0 };
}

// One frame of 0x43342c: the timeout counts down first (below 0: the focus drops, 0x4333b5); then the freq timer;
// at or below 0 it is set back to Freq and a pulse fires: 0x412ef9(focus effect) on the target from the caster, as a
// projectile (source = the caster) whose duration is the flight time (focusFlightMs).
/** @param {{ timeout: number, timer: number, freq: number }} state @param {number} dt */
export function focusStep(state, dt) {
  state.timeout -= dt;
  if (!(state.timeout >= 0)) return 'drop';
  state.timer -= dt;
  if (state.timer > 0) return null;
  state.timer = state.freq;
  return 'fire';
}

// 0x43342c: the distance from the caster's feet to the target's (each axis truncated to an integer first, 0x77733c,
// the length 0x432f31 truncated too) over Speed, in ms (truncated). 0 starts nothing (0x412ef9 needs a duration);
// Speed 0 divides by zero: the slot gets an invalid duration and draws nothing (null here).
/** @param {{ x: number, y: number, z: number }} caster @param {{ x: number, y: number, z: number }} target @param {number} speed */
export function focusFlightMs(caster, target, speed) {
  if (!speed) return null;
  const d = (/** @type {'x' | 'y' | 'z'} */ k) => Math.trunc(target[k]) - Math.trunc(caster[k]);
  const dist = Math.trunc(Math.sqrt(d('x') ** 2 + d('y') ** 2 + d('z') ** 2));
  return Math.trunc((dist / speed) * 1000);
}

// ---- spell sounds (0x4547d9 -> 0x554a5b -> 0x556bb0 / 0x556d2e, the 3D voice 0x55ad9d / 0x55aebf) ----
// spells.csv 'Sound Set' -> <exp>_spells.csv row (server spell-sounds.ts); kinds as that file's columns.
export const SOUND_KINDS = ['gather', 'shape', 'cast', 'travel', 'hit', 'miss', 'resisted', 'fizzle'];

// A sound table value: a number or 'low-high' (0x557bac picks in the range); `rnd` in [0, 1).
/** @param {string | number | undefined} text @param {number} [rnd] @param {number} [fallback] */
export function rangeValue(text, rnd = Math.random(), fallback = 1) {
  const [a, b] = String(text ?? '').split('-').map((x) => parseFloat(x));
  if (Number.isFinite(a) && Number.isFinite(b)) return a + rnd * (b - a);
  return Number.isFinite(a) ? a : fallback;
}

// 0x55aebf: the voice's gain by the listener's distance: 1 up to r1, falling linearly to 0 at r2, nothing past r2
// (a voice that starts past r2 is not played, 0x55ad9d returns -6). Returns null past r2.
/** @param {number} dist @param {number} r1 @param {number} r2 */
export function soundGain(dist, r1, r2) {
  if (dist > r2) return null;
  if (dist <= r1) return 1;
  const span = r2 - r1;
  return span > 0 ? (span - (dist - r1)) / span : 0;
}

// 0x55aebf: the pan (0 left .. 0.5 centre .. 1 right) from the source's angle to the listener's facing in DAoC
// heading units (4096 a turn; `rel` positive to the right): a triangle wave, full right at 1024, centre straight
// ahead and behind; centred within 20 units. Returned as -1 .. 1 (a StereoPannerNode's pan).
/** @param {number} rel @param {number} [dist] */
export function soundPan(rel, dist = Infinity) {
  if (dist < 20) return 0;
  let a = Math.round(rel) % 4096;
  if (a < 0) a += 4096;
  if (a > 2048) a -= 4096;
  let p;
  if (a === 0 || a === 2048) p = 0.5;
  else if (a > 0 && a <= 1024) p = a / 2048 + 0.5;
  else if (a > 1024) p = 1 - (a - 1024) / 2048;
  else if (a >= -1024) p = 0.5 + a / 2048;
  else p = (-1024 - a) / 2048;
  return p * 2 - 1;
}
