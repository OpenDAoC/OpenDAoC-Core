// Casting animations as game1127 plays them on a creature (ours and everyone else's alike), as plain functions and a
// small state machine with no imports (node tests: castanim.test.ts).
//
// A spell names its animations by number (spells.csv Anim1-3, castPlan in spellfx-rules.js): the heading index of
// anims.csv (0 Walk, 16-18 Cast Start / Mid / End, 22-24 Lute, 25-27 drums, 29-31 Flute, 32-34 1H Circ, 35-37 2H Wax,
// 38-40 Upraised, 41-43 Bk-Hand, 44-46 Stamp, 47-49 Crossed, 120-122 Warlock, 158-160 the bow's spell version...).
// The creature's animation set (its anims.csv row: race and body; a Catacombs figure its own row) turns that into a
// clip, 0x42c507: table 0xa3cc40[set * 200 + anim] (loaded by 0x42de63, the row's clip columns in order), and a 0 there
// takes the row's first clip (Walk). Nothing else picks the clip: not the class, the weapon or a held instrument (a
// bard's songs name the Lute / drums / Flute columns themselves).
//
// The creature plays one "action" at a time over its movement clips ([obj+0x18b4] = -1 while it runs):
//   0x42c5ff(anim, flag, ms, category) starts one now: [obj+0x1780] = category, [obj+0xac] = ms / 1000 (0: the clip's
//     own length, frames / fps, 0x49990d / 0x499948, fps 15 when unset);
//   0x42c6de(anim, flag, category, ms) with EDI = delay queues one in four slots ([obj+0x1758] anims, +0x1730 lengths,
//     +0x30 categories, +0x17d0 delays; all full: the last slot is overwritten; no delay: refused);
//   per frame 0x42d398 counts the delays down by the frame's ms and starts each that reaches 0 (0x42c5ff), then ends the
//     action once its time reaches its length (0x18b4 = -2), else advances it (0x42c289). Movement does not stop it
//     (0x42cff0's locomotion clip waits; only a rider moving ends it, 0x42c414);
//   InterruptSpellCast 0x73 (0x413ebe -> 0x42c75f(category), the packet's second u16: DOL sends 1) drops the queued ones
//     of that category and ends the action when it is of that category;
//   death / revive (0x42c7c6 / 0x42c826) empty the queue and end the action.
// Spell casts are category 1. The cast starts no animation on the client by itself: UseSpell 0x7D (0x42b567) only
// asks the server, and the animation comes back in SpellCastAnimation 0x72, which DOL sends to every player in range,
// the caster too (SpellHandler.SendCastAnimation).

export const QUEUE_SLOTS = 4;
export const CAST_CATEGORY = 1;
export const ANIM_COLUMNS = 200; // per row of 0xa3cc40
const BOW_AIM = 0x10, BOW_FIRE = 0x11; // canims.csv 'Bow Aim' / 'Bow Fire'
const DEFAULT_FPS = 15; // 0x42d398: 0x499948 returning 0

// 0x424f2b: starting a combat 'Bow Aim' (0x42c5ff, flag set, anim 0x10) puts item model [0x1082ff0] in figure equip
// slot 5 on 'Bip01 R Held' (0x472ac6(fig, 5, model, 0x200, "Bip01 R Held")) and sets [obj+0x186e]; the next action
// start (any 0x42c5ff) clears slot 5 again first (0x424f7e: model 0) and the flag. Slot 5 is used by nothing else
// (0-3 the held items 0x422630, 4 helmet, 6 neck). [0x1082ff0] is in .data's zero-filled tail (raw 0x20000 of
// 0x1afa504) and no instruction writes it, so the model is 0 and 0x472ac6 only empties the slot: nothing is drawn in
// the hand while aiming. Kept as state only (no model to draw).
export const HELD_SLOT = 5;
export const HELD_NODE = 'Bip01 R Held';
export const BOW_AIM_HELD_MODEL = 0;

// 0x413df3: whether a cast plays its animations (and the effects that go with them, castPlan `playAnims`). A spell
// whose Play Anims is 2 plays none while the caster moves ([obj+0x17a8] speed, ours [0x104a7fc+0x10]) or is in attack
// mode ([obj+0x1790] == 1).
export function castPlaysAnims(spell, { moving = false, attackMode = false } = {}) {
  return spell?.playAnims === 2 && (moving || attackMode) ? 0 : 1;
}

// The rig key of an anims.csv heading index, or with `combat` of a canims.csv one (rig.js clipId resolves them with
// indexClip / combatClip). The flag is 0x42c5ff's second argument: 0x42c2fb hands it to 0x42c507 as the table choice.
// (the keys are asked for per creature per frame: made once per index, not a new string each time)
const ANIM_KEYS = [], COMBAT_KEYS = [];
export const animKey = (anim, combat = false) => {
  const memo = combat ? COMBAT_KEYS : ANIM_KEYS;
  if (Number.isInteger(anim) && anim >= 0 && anim < 1024) return (memo[anim] ??= combat ? `c#${anim}` : `#${anim}`);
  return combat ? `c#${anim}` : `#${anim}`;
};

// 0x42c507 for the movement table: the clip id the animation set `set` (the server's animSet answer: `index` the row's
// clip ids by heading index, `anims` the clips the client has) plays for `anim`, or 0.
export function indexClip(set, anim) {
  const row = set?.index;
  if (!row || !(anim >= 0) || anim >= ANIM_COLUMNS) return 0;
  const id = row[anim] || row[0] || 0;
  return id && set.anims?.[id] ? id : 0;
}

// 0x42c507 for the combat table (its argument 1: canims.csv, 0x9db1c0[set * 200 + anim], loaded by 0x42de63; the
// server's animSet `cindex`): the clip id for canims heading index `anim`, or 0. A 0 there takes the row's 'C-Idle'
// (index 4) for the idle stances 5 'C-Idle 2H', 6 'C-Idle Pole', 7 'C-Idle Bow', 14 'C-Idle Staff' and 21 'Xbow Idle',
// else the row's 'Att Med' (index 0). Swings, parries, blocks, evades, the flinch and the bow / crossbow / thrown
// draw-aim-fire clips all come from here (0x405417 / 0x40580b / 0x405a62, combatfx-rules.js).
const IDLE_FALLBACK = new Set([5, 6, 7, 0xe, 0x15]);
export function combatClip(set, anim) {
  const row = set?.cindex;
  if (!row?.length || !(anim >= 0) || anim >= ANIM_COLUMNS) return 0;
  const id = row[anim] || (IDLE_FALLBACK.has(anim) ? row[4] : row[0]) || 0;
  return id && set.anims?.[id] ? id : 0;
}

// The crossfade (seconds) game1127 gives a clip change (0x499177; the per-bone blend 0x49bd60 / 0x49bb1d): the new
// clip's animnifs.csv Blend Time (column 9; 0 is read as 250 ms, loader 0x459ebb), none when the clip it leaves has
// No Blend Out (column 10) unless the new clip is a swimming alternate (col 14, taken while swimming: bVar3), none when
// no clip played before or the creature just went into or out of the water ([anim+0x31], set by 0x42d398 when its
// swimming or riding state changes). Every change blends: into a cast clip, between them, and out of the last one back
// to the movement clips (Idle / Walk). `prev` / `next` the server's clips ({ blend ms, noBlendOut }).
export const DEFAULT_BLEND_MS = 250;
/**
 * @param {{ blend?: number, noBlendOut?: boolean } | null | undefined} prev
 * @param {{ blend?: number } | null | undefined} next
 * @param {{ swimAlt?: boolean, reset?: boolean }} [o]
 */
export function clipBlend(prev, next, { swimAlt = false, reset = false } = {}) {
  if (!prev || !next || reset || (prev.noBlendOut && !swimAlt)) return 0;
  return (next.blend || DEFAULT_BLEND_MS) / 1000;
}

// The clip's playback rate, [anim+0x38] = fps / base fps (0x499177; either 0 counts as 15).
export const clipRate = (clip) => (clip?.fps || DEFAULT_FPS) / (clip?.base || DEFAULT_FPS);

// The time an action runs before the creature goes back to its movement clips (real seconds). 0x42d398 ends it once
// the clip's own time ([anim+0x40], which runs at fps / base) reaches [obj+0xac] = its length in ms / 1000, else the
// clip's frames / base fps (0x49990d / 0x499948, 0 -> 1 frame / 15): frames / fps of real time.
export function actionLength(lengthMs, clip) {
  if (lengthMs) return lengthMs / 1000 / clipRate(clip);
  if (!clip) return 0;
  return (clip.frames || 1) / (clip.fps || DEFAULT_FPS); // (frames / base) / (fps / base)
}

// What a creature stands in once its idle clip has run a cycle (0x42c915, movement kind 9 'idle' continuing): each
// frame the clip time advances, and when floor(base x time) mod frames goes down (a cycle ended; frames and base fps
// of the clip playing) the clip starts again, through the crossfade like any clip start:
//   - after a variant: the plain idle (anims.csv heading 8 'Idle'; 0xa4 for ourselves while hidden, [obj+0xdbe]);
//   - else, when the last pick was not a variant, roll = rand() % 100 >= 50 and the creature is not hidden
//     ([obj+0xdbe], stealth): Idle1 (heading 13) below 80, Idle2 (14) below 95, else Idle3 (15);
//   - else the plain idle again.
// game1127 keeps the two flags in globals (DAT_02477974 the variant playing, DAT_0245bdb0 the last pick), so every
// creature shares them; `idleShared` is that pair. Coming to idle from any other clip plays the plain idle from its
// start and clears the variant flag. Every anims.csv row with an Idle has Idle1 set (410 of them to the Idle itself);
// a row without the column would play its first clip (0x42c507, indexClip).
export const IDLE = 8;
export const IDLE_VARIANTS = [13, 14, 15];

// Sitting (0x411d0c(0x17): CharacterStatusUpdate sitting for us, PlayerPosition state 4 for others): when the creature
// was not sitting ([obj+0x1940] == 0) it starts anims.csv 19 'Sit Down' as an action, 0x42c5ff(0x13, 0, 0, 0): category
// 0, its clip's own length, then sets [obj+0x1940]; while that is set and the creature stands still the locomotion
// picks movement kind 0x17 with 20 'Sit Idle' (0x42cff0, a loop by its col 6). Standing (any other state) only clears
// [obj+0x1940]: no clip is played for it, the next locomotion clip (Idle / Run...) comes in through the crossfade. The
// 21 'Stand Up' column is read nowhere (in the Catacombs rows it is the idle itself, 120 frames = 8 s). Moving does not
// cut a running Sit Down (0x42d398), so standing within its first second still waits for its end.
export const SIT_DOWN = 19;
export const SIT_IDLE = 20;
export const SIT_CATEGORY = 0;
export const idleShared = { playing: 0, last: 0 };
/** @param {number} before @param {number} after @param {{ frames?: number, base?: number } | null | undefined} clip */
export function idleWrapped(before, after, clip) {
  const base = clip?.base || DEFAULT_FPS, frames = clip?.frames || 1;
  return Math.trunc(base * before) % frames > Math.trunc(base * after) % frames;
}
/** The anims.csv heading the idle plays next once a cycle ends. */
export function nextIdle(state = idleShared, roll = Math.floor(Math.random() * 100), { variants = true } = {}) {
  if (state.playing) { state.playing = 0; return IDLE; }
  if (!state.last && roll >= 50 && variants) {
    const v = roll < 80 ? 1 : roll < 95 ? 2 : 3;
    state.playing = state.last = v;
    return IDLE_VARIANTS[v - 1];
  }
  state.last = 0;
  state.playing = 0;
  return IDLE;
}

export class CastActions {
  constructor() {
    this.slots = new Array(QUEUE_SLOTS).fill(null);
    this.action = null; // { anim, category, lengthMs, t (s), id }
    this.serial = 0;
    this.held = null; // 0x424f2b's slot 5 ([obj+0x186e]): { slot, node, model } while set
    // 0x42c2fb (called by 0x42c5ff for every action it starts): `onStart(anim, combat, category)`, the clip sound
    this.onStart = null;
  }

  // 0x42c5ff: plays `anim` now, replacing the action that runs; `combat` picks canims.csv (the flag, [obj+0xd9c]).
  // A combat 'Bow Fire' (canims 17) drops the queued combat 'Bow Aim' (16) entries (0x42c5ff: param_1 0x11 clears the
  // queue slots whose anim is 0x10 and flag set). Anim 0 is a clip (canims 'Att Med', anims 'Walk'); spells never ask
  // for it (castPlan / effectPlan skip an unset Anim).
  play(anim, { lengthMs = 0, category = CAST_CATEGORY, combat = false } = {}) {
    if (!(anim >= 0)) return false;
    if (this.held) this.held = null; // 0x424f7e
    this.onStart?.(anim, combat, category); // 0x42c2fb
    if (combat && anim === BOW_AIM) this.held = { slot: HELD_SLOT, node: HELD_NODE, model: BOW_AIM_HELD_MODEL }; // 0x424f2b
    if (combat && anim === BOW_FIRE) this.slots = this.slots.map((s) => (s && s.combat && s.anim === BOW_AIM ? null : s));
    this.action = { anim, category, lengthMs, combat, t: 0, id: ++this.serial };
    return true;
  }

  // 0x42c6de: plays `anim` after `delay` ms (refused without a delay: EDI 0 returns 0).
  queue(anim, { delay, lengthMs = 0, category = CAST_CATEGORY, combat = false }) {
    if (!(anim >= 0) || !delay) return false;
    let i = this.slots.findIndex((s) => !s);
    if (i < 0) i = QUEUE_SLOTS - 1;
    this.slots[i] = { anim, delay, lengthMs, category, combat };
    return true;
  }

  // A plan's anims: cast plans (castPlan / effectPlan: { anim, delay, length }, category 1, anims.csv) and the combat
  // plans of combatfx-rules.js ({ anim, delay, lengthMs, category, combat }): at once when there is no delay (0x42c5ff),
  // queued otherwise (0x42c6de).
  start(anims) {
    for (const a of anims ?? []) {
      const o = { lengthMs: a.lengthMs ?? a.length ?? 0, category: a.category ?? CAST_CATEGORY, combat: !!a.combat };
      if (a.delay > 0) this.queue(a.anim, { ...o, delay: a.delay });
      else this.play(a.anim, o);
    }
  }

  // 0x42c75f
  interrupt(category = CAST_CATEGORY) {
    this.slots = this.slots.map((s) => (s && s.category === category ? null : s));
    if (this.action?.category === category) this.action = null;
  }

  // Another action took over (a swing or flinch of CombatAnimation 0xBC goes through the same 0x42c5ff, 0x405417 /
  // 0x40580b): the running one stops, the queued ones still come.
  cut() { this.action = null; }

  // 0x42c7c6 / 0x42c826
  clear() {
    this.slots.fill(null);
    this.action = null;
  }

  get busy() { return !!this.action || this.slots.some(Boolean); }

  // One frame of 0x42d398: `clipOf(anim, combat)` gives the clip ({ frames, fps }) the creature plays for it, or null.
  // Returns the action to show this frame, or null.
  /** @param {number} dt @param {(anim: number, combat: boolean) => ({ frames?: number, fps?: number, base?: number } | null)} [clipOf] */
  update(dt, clipOf = () => null) {
    const ms = Math.round(dt * 1000);
    for (let i = 0; i < QUEUE_SLOTS; i++) {
      const s = this.slots[i];
      if (!s) continue;
      s.delay -= ms;
      if (s.delay < 1) {
        this.slots[i] = null;
        this.play(s.anim, { lengthMs: s.lengthMs, category: s.category, combat: s.combat });
      }
    }
    const a = this.action;
    if (!a) return null;
    if (actionLength(a.lengthMs, clipOf(a.anim, !!a.combat)) <= a.t) {
      this.action = null;
      return null;
    }
    a.t += dt;
    return a;
  }
}

// ---- movement clips (0x42d398 -> 0x42cff0 -> 0x42c915, 2026-10-12)
// Each frame a creature not running an action picks a movement kind and an anims.csv heading (or a canims.csv one,
// `combat`) from its state, speed and flags (0x42cff0); 0x42c915 starts that clip when the kind changed (kind 9 'idle'
// cycles its variants, nextIdle) and sets its pace. States ([obj+0x1754]; ours [0x104a7f0+0x30]): 0 ground, 1 swimming
// at the surface, 2 jumping, 3 falling (PlayerPosition 3 'flying'), 7 climbing, 0xb dead, 0x15 a flying NPC
// (ObjectUpdate flag 0x20, [obj+0x19de] without underwater), 0x18 riding. PlayerPosition byte 26 bits 2-4 map 5 -> 0xb,
// 4 -> sitting (state 0 with [obj+0x1940]), 6 -> 0x18, the rest as they are (0x411e42).
export const STATE = { GROUND: 0, SWIM: 1, JUMP: 2, FALL: 3, CLIMB: 7, DEAD: 0xb, FLY: 0x15, RIDE: 0x18 };
export const MOVE = {
  WALK: 0, CRAWL: 1, JUMP: 2, FALL: 3, LADDER: 7, RUN: 8, IDLE: 9, DEAD: 0xb, BACK: 0xc, SLIDE_LEFT: 0xd, SLIDE_RIGHT: 0xe,
  COMBAT_IDLE: 0x16, SIT: 0x17, RIDE: 0x18, FAST: 0x19, STEALTH_RUN: 0x1c, STEALTH_IDLE: 0x1d,
};
// anims.csv headings the movement uses
export const ANIM = { WALK: 0, BACK: 1, RUN: 2, TURN_LEFT: 3, TURN_RIGHT: 4, JUMP: 5, LAND: 6, IDLE: 8, DEATH: 9, LADDER: 10, SLIDE_LEFT: 11, SLIDE_RIGHT: 12, CRAWL: 28, RUN2: 126, STEALTH_IDLE: 164, STEALTH_RUN: 165 };
// 0x99e9e8: the states other than ground and riding -> [kind, anim]
const STATE_CLIPS = new Map([[STATE.SWIM, [MOVE.CRAWL, ANIM.CRAWL]], [STATE.JUMP, [MOVE.JUMP, ANIM.JUMP]], [STATE.FALL, [MOVE.FALL, ANIM.JUMP]], [STATE.FLY, [MOVE.FALL, ANIM.RUN]], [STATE.CLIMB, [MOVE.LADDER, ANIM.LADDER]], [STATE.DEAD, [MOVE.DEAD, ANIM.DEATH]]]);
// 0x42cff0 in attack mode: objects.csv col 19 'Combat Stance' of the active weapon (right active slot, else the left)
// -> canims.csv idle: 2 'C-Idle 2H', 3 'C-Idle Pole', 4 'C-Idle Staff', 5 'C-Idle Bow', 6 'Xbow Idle', 13 'H2H Cidle',
// 14 'Scy C-Idle', any other (1, 7, 8, none) 4 'C-Idle'
const STANCE_IDLE = new Map([[2, 5], [3, 6], [4, 14], [5, 7], [6, 21], [13, 104], [14, 113]]);
export const COMBAT_IDLE = 4;
/** @param {number} stance */
export const combatIdle = (stance) => STANCE_IDLE.get(stance) ?? COMBAT_IDLE;

/**
 * 0x42cff0(oid, state, strafe, speed, moved, sitting, attackMode): the movement kind and clip. `speed` the creature's
 * speed along its heading (signed, whole units: ours [0x104a7fc+0x10], others [obj+0x17a8]); `strafe` 1 left / 2 right
 * (ours DAT_01049894 & 0xf while a strafe key moves us, others PlayerPosition byte 26 0x40 / 0x80 -> [obj+0x19d0] >> 4);
 * `moved` the 500 ms after a position update that moved it 9 units or more (others only, [obj+0x1816], 0x412413);
 * `hidden` ours only ([obj+0xdbe] read for our own object); `swimsNpc` an NPC at or under the water surface and not
 * flagged underwater (0x4341ca); `flyer` a vampiir that can fly ([obj+0x1756]); `diving` ours [0x104a7fc+0x68], others
 * [obj+0x1760]; `runAbove` the run threshold [0x104a7fc+0x6c], our own speed percentage, for every creature; `stance`
 * the combat stance of the active weapon. Returns { kind, anim, combat }.
 * @param {{ state?: number, strafe?: number, speed?: number, moved?: boolean, sitting?: boolean, attackMode?: boolean, hidden?: boolean, swimsNpc?: boolean, flyer?: boolean, diving?: boolean, runAbove?: number, stance?: number }} [o]
 */
export function movementClip({ state = STATE.GROUND, strafe = 0, speed = 0, moved = false, sitting = false, attackMode = false, hidden = false, swimsNpc = false, flyer = false, diving = false, runAbove = 100, stance = 0 } = {}) {
  speed = Math.trunc(speed);
  const out = (kind, anim, combat = false) => ({ kind, anim, combat });
  if (state === STATE.RIDE) return out(MOVE.RIDE, IDLE);
  if (state !== STATE.GROUND && state !== 6) {
    const c = STATE_CLIPS.get(state);
    return c ? out(c[0], c[1]) : out(MOVE.WALK, ANIM.WALK);
  }
  if (speed !== 0 || moved) {
    if (hidden) return out(MOVE.STEALTH_RUN, ANIM.STEALTH_RUN);
    if (swimsNpc && !diving) return out(MOVE.CRAWL, ANIM.CRAWL);
    if (speed > 250 && flyer && !diving) return out(MOVE.FAST, ANIM.RUN2);
    if (speed > runAbove) return out(MOVE.RUN, ANIM.RUN);
    if (speed < 1 && !moved) return out(MOVE.BACK, ANIM.BACK);
    return out(MOVE.WALK, ANIM.WALK);
  }
  if (strafe === 1) return out(MOVE.SLIDE_LEFT, ANIM.SLIDE_LEFT);
  if (strafe === 2) return out(MOVE.SLIDE_RIGHT, ANIM.SLIDE_RIGHT);
  if (sitting) return out(MOVE.SIT, SIT_IDLE);
  if (swimsNpc && !diving) return out(MOVE.CRAWL, ANIM.CRAWL);
  if (!attackMode) return hidden ? out(MOVE.STEALTH_IDLE, ANIM.STEALTH_IDLE) : out(MOVE.IDLE, ANIM.IDLE);
  return out(MOVE.COMBAT_IDLE, combatIdle(stance), true);
}

/**
 * PlayerModelTypeChange 0x8D on our own object (0x413cad): what it changes. A figure whose monsters.csv 'Shdw' column
 * ([obj+0x1814]) is 2 takes nothing from it (only 0x471ff2(0, 3)); else type 3 hides us ([0xf9672c] = 1, [obj+0xdbe] = 1:
 * 0x42cff0 then picks 164 'stealth_idle' / 165 'stealth_run' on the ground), 2 shows us again, 1 wireframe on, any
 * other wireframe off. Returns { hidden } or { wireframe } or null (no change).
 * @param {number} type @param {number} [shadowMode]
 */
export function modelTypeChange(type, shadowMode = 0) {
  if (shadowMode === 2) return null;
  if (type === 3 || type === 2) return { hidden: type === 3 };
  return { wireframe: type === 1 };
}

// 0x42c915's table: per kind how the clip is paced (anim object +0x3c, 0x4990c3). Mode 1: the speed clamped to
// [min, max] (0x499082; made positive while diving) over the stride ([obj+0x18d2] size% x the monnifs.csv stride column
// / 100, `def` when that is 0); mode 3: the clamped speed x 0.02; mode 4: the vertical speed x 0.02; mode 2: the steed's
// speed / 1000 (mount.js rideRate); any other kind 1. Modes 1 and 3 stand still off the ground (+0x30, 0x42de17).
const PACE = new Map([
  [MOVE.WALK, { mode: 1, def: 75, stride: 'walk', min: 50, max: 99999 }],
  [MOVE.STEALTH_RUN, { mode: 1, def: 75, stride: 'walk', min: 50, max: 99999 }],
  [MOVE.BACK, { mode: 1, def: 75, stride: 'back', min: -99999, max: -50 }],
  [MOVE.RUN, { mode: 1, def: 150, stride: 'run', min: 50, max: 300 }],
  [MOVE.FAST, { mode: 1, def: 250, stride: 'run', min: 250, max: 300 }],
  [MOVE.SLIDE_LEFT, { mode: 1, def: 75, stride: 'strafe', min: 80, max: 80 }],
  [MOVE.SLIDE_RIGHT, { mode: 1, def: 75, stride: 'strafe', min: 80, max: 80 }],
  [MOVE.CRAWL, { mode: 3, min: 50, max: 300 }],
  [MOVE.LADDER, { mode: 4 }],
  [MOVE.RIDE, { mode: 2 }],
]);
/**
 * The playback rate 0x4990c3 gives the movement clip of `kind` (before the clip's own fps / base). A negative rate
 * plays the clip backwards: walking backwards on land ('Back' clamps to -50 and below) does, under water it does not.
 * @param {number} kind
 * @param {{ speed?: number, vspeed?: number, strides?: { run?: number, walk?: number, back?: number, strafe?: number } | null, size?: number, diving?: boolean, grounded?: boolean, steedSpeed?: number }} [o]
 */
export function movementRate(kind, { speed = 0, vspeed = 0, strides = null, size = 100, diving = false, grounded = true, steedSpeed = 0 } = {}) {
  const p = PACE.get(kind);
  if (!p) return 1;
  if (p.mode === 2) { const r = (steedSpeed || 0) * 0.001; return r > 0.05 && r < 0.33 ? 0.33 : r; }
  if (p.mode === 4) return Math.trunc(vspeed) * 0.02;
  let s = Math.min(p.max, Math.max(p.min, Math.trunc(speed)));
  if (s < 0 && diving) s = -s;
  if (!grounded) return 0;
  if (p.mode === 3) return s * 0.02;
  const stride = Math.trunc((size * (strides?.[p.stride] || 0)) / 100) || p.def;
  return s / stride;
}

// 0x43a8a3 (our own creature, each frame): standing (speed 0), not swimming or diving, a heading change of 0x200 or
// more (and at most 0xe00) since the last frame starts anims.csv 3 'Turn Left' (heading going down) or 4 'Turn Right'
// as an action, category 0 (0x42c5ff(anim, 0, 0, 0)). DAoC headings run 0..4095. Returns the anim or 0.
/** @param {number} before @param {number} after @param {{ speed?: number, swimming?: boolean, diving?: boolean }} [o] */
export function turnInPlace(before, after, { speed = 0, swimming = false, diving = false } = {}) {
  if (Math.trunc(speed) !== 0 || swimming || diving) return 0;
  before &= 0xfff; after &= 0xfff;
  if (((after - before + 0x1000) % 0x1000) < 0x200 || ((before - after + 0x1000) % 0x1000) < 0x200) return 0;
  const left = (before < 0xdf9 || after > 0x1ff) && ((before > 0x200 && after < before) || (before < 0x200 && after > 0xdf8));
  return left ? ANIM.TURN_LEFT : ANIM.TURN_RIGHT;
}

// 0x412413: after a position update a creature that moved 9 units or more on either axis since the last one counts as
// moving for 500 ms ([obj+0x1816], counted down per frame in 0x42d398; a teleport clears it).
export const MOVED_MS = 500;
/** @param {number} dx @param {number} dy */
export const movedBy = (dx, dy) => Math.abs(Math.trunc(dx)) > 8 || Math.abs(Math.trunc(dy)) > 8;

// Actions the movement starts (category 0): 'Land' on touching down (0x436829 / 0x411d0c), the emotes (0x413949).
export const ACTION_CATEGORY = 0;
