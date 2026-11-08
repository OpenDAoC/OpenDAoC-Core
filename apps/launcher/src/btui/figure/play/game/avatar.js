// The player's character on screen: a race and look from the game's figure tables, a weapon in
// the right hand, and the client's clips picked from what the character is doing (standing,
// walking at the pace it moves, strafing, backing up, jumping, swimming, sitting, fighting,
// casting, flinching, dying). The clip choice is the only logic here; playback is rig.js.
import * as THREE from '../engine/three.js';
import { activeWeaponSlots, attachHelmFor, heldModels, weaponStance } from './rig.js';
import { ACTION_CATEGORY, ANIM, CastActions, MOVE, SIT_CATEGORY, SIT_DOWN, STATE, animKey, movementClip, movementRate, turnInPlace } from './castanim.js';
import { footStep } from './ambience.js';
import { HOOF_SOUND, IDLE as IDLE_ANIM, hoofShared, hoofSounds, hoofStep, mountedActionEnds, saddleRider, sockBarding } from './mount.js';
import { EXPRESSION_SECONDS, faceMorphPrefs } from './fig3.js';

const PRELOAD = [
  'Idle', '#13', '#14', '#15', 'Walk', 'Back', 'Run', 'Slide Left', 'Slide Right', 'Turn Left', 'Turn Right', 'Jump', 'Land', 'Death',
  '#19', '#20', '#28', '#164', '#165', 'Cast Start', 'Cast Mid', 'Cast End', 'c#4', 'c#5',
  'c/Att Med', 'c/Att High', 'c/Att Low', 'c/Att 2H Med', 'c/Att 2H High', 'c/Att 2H Low', 'c/C-Idle 2H', 'c/Flinch', 'c/C-Idle', 'c/Style 1HS 1', 'c/Style 1HS 2',
];
const ATTACKS = ['c/Att Med', 'c/Att High', 'c/Att Low'];
const ATTACKS_2H = ['c/Att 2H Med', 'c/Att 2H High', 'c/Att 2H Low'];
// The style animations of one-handed slashing weapons; the game's two styles use the first two.
export const STYLE_CLIPS = { cleave: 'c/Style 1HS 1', heavy: 'c/Style 1HS 2' };

export class PlayerAvatar {
  constructor(lib) {
    this.lib = lib;
    this.rig = null;
    this.weapons = []; // the attached weapon objects (setWeapons)
    this.weaponSig = null;
    this.weaponTicket = 0;
    this.helm = null;
    this.figure = null;
    this.t = 0;
    this.mode = '';
    this.swingUntil = 0;
    this.swingKey = null;
    this.swingId = 0;
    this.hurtUntil = 0;
    this.castEndUntil = 0;
    this.was = { sitting: false, airborne: false, casting: false, dead: false };
    this.kind = -1; // the movement kind last started (0x42cff0 / 0x42c915 [obj+0x18b4])
    this.heading = null; // our heading last frame, DAoC units (0x43a8a3 [obj+0xc6e])
    this.loading = 0;
    this.twoHanded = false;
    this.actions = new CastActions(); // the server's cast animations (SpellCastAnimation 0x72, castanim.js)
    this.horse = null; // our own horse's figure while we sit on it: { rig, figure, mount } (setHorse, mount.js)
    this.horseWant = null;
    this.horseTicket = 0;
    this.onSound = null; // (set, kind): a creatures.csv sound played flat (our horse's hoof falls; play.js)
    this.onStep = null; // (kind, soundSet): one of our footsteps (ambience.js footStep; play.js)
    this.stepState = { on: false }; // the stride flag DAT_0245bdac
    this.parent = null;
  }

  get ready() { return !!this.rig; }

  // Loads the character of monsters.csv `model` with an armour `cut`, the outfit `equipment` (FigureLibrary
  // equipmentFor: armour, helmet) and the weapon of objects.csv `weaponId`. Resolves false when the figure cannot be posed (the caller keeps its stand-in).
  async load(model, { cut = 0, equipment = null, weaponId = 0 } = {}) {
    const ticket = ++this.loading;
    const figure = await this.lib.figure(model);
    if (!figure) return false;
    const rig = await this.lib.createRig(figure, { cut, equipment });
    if (ticket !== this.loading) { rig.dispose(); return false; }
    if (!rig.animated) { rig.dispose(); return false; }
    await rig.preload(PRELOAD);
    // the Catacombs helmet on 'Bip01 Helmet' (game1127 0x4222b8; none while hidden, for a head swap or 'Cat No Helm')
    const helm = await attachHelmFor(this.lib, rig, equipment);
    if (ticket !== this.loading) { rig.dispose(); return false; }
    this.unload();
    this.helm = helm;
    this.rig = rig;
    this.figure = rig.figure; // the figure drawn (a Catacombs one, or its classic stand-in)
    rig.setMatrix(new THREE.Matrix4().makeScale(rig.figure.scale, -rig.figure.scale, rig.figure.scale));
    this.mode = '';
    if (weaponId) await this.setWeapon(weaponId);
    return true;
  }

  // Every equipped weapon slot, as game1127 draws our own creature's (0x4224e5 -> 0x422630 for slots 10-13): `weapons`
  // are { slot, model } (inventory slot 10 right hand, 11 left, 12 two-handed, 13 ranged; objects.csv model), `active`
  // { right, left } the active slots (for us the InventoryUpdate header, 0x41be85 -> 0x998014 / 0x998010 ->
  // [obj+0x187e] / [obj+0x1788] by 0x422d58; game-net parseInventoryFlags). An active one is in hand while in attack
  // mode, an 'On Belt' item (active or not) otherwise on the belt or back, any other inactive one is not seen
  // (rig.js weaponPlace / heldModels). Without `active`, the hands take what they carry (activeWeaponSlots).
  async setWeapons(weapons, active = null) {
    const rig = this.rig;
    if (!rig) return;
    active ??= activeWeaponSlots(0xff, weapons.map((w) => w.slot), true);
    this.twoHanded = active.right === 12; // the two-handed stance and swings
    const held = heldModels(rig.figure, weapons, active);
    const sig = JSON.stringify([held, active]);
    if (sig === this.weaponSig && rig === this.weaponRig) return;
    const ticket = ++this.weaponTicket;
    const models = await Promise.all(held.map((h) => this.lib.weapon(h.model)));
    if (ticket !== this.weaponTicket || this.rig !== rig) return;
    for (const o of this.weapons) rig.detach(o);
    rig.setActiveWeapons(active);
    this.weapons = held.flatMap((h, i) => (models[i] ? [rig.attachWeapon(models[i], h.slot)] : []));
    this.weaponSig = sig;
    this.weaponRig = rig;
  }

  // One weapon of objects.csv `objectId` in the right hand (inventory slot 10), as the character preview shows it.
  setWeapon(objectId, slot = 10) {
    return this.setWeapons(objectId ? [{ slot, model: objectId }] : []);
  }

  unload() {
    this.rig?.dispose();
    this.rig = null;
    this.dropHorse();
    this.weapons = [];
    this.weaponSig = null;
    this.helm = null;
  }

  // Adds the figure to `parent` (which stands where the character does).
  mount(parent) {
    this.parent = parent;
    if (this.rig) parent.add(this.rig.group);
    if (this.horseWant) this.setHorse(this.horseWant);
  }

  // Our own horse (ControlledHorse 0x4E with our object id; game1127 0x4353c0): `mount` { horse, barding, ... } puts
  // its horsemap.csv figure under ours, null takes it away. We sit on its "saddle" (update).
  async setHorse(mount) {
    this.horseWant = mount ?? null;
    const key = mount ? `${mount.horse}:${mount.barding}` : '';
    if ((this.horse?.key ?? '') === key && (key || !this.horse)) return;
    this.dropHorse();
    if (!mount || !this.rig) return;
    const ticket = ++this.horseTicket;
    try {
      const kind = (await this.lib.horses())[mount.horse];
      const figure = kind && (await this.lib.figure(kind.model, { horse: true }));
      if (!figure) return;
      const rig = await this.lib.createRig(figure);
      if (rig.animated) await rig.preload(['Idle', 'Walk', 'Run', 'Back', '#13', '#14', '#15']);
      if (ticket !== this.horseTicket || !this.rig || !this.parent) { rig.dispose(); return; }
      rig.sock = sockBarding(mount); // barding above 18: the 'Horse Sock Alt' clips
      rig.setMatrix(new THREE.Matrix4().makeScale(rig.figure.scale, -rig.figure.scale, rig.figure.scale));
      this.parent.add(rig.group);
      this.horse = { rig, figure: rig.figure, key };
      this.horseClip = null;
    } catch (e) { console.warn('horse figure failed', mount.horse, e); }
  }

  dropHorse() {
    this.horseTicket++;
    this.horse?.rig.dispose();
    this.horse = null;
    // off the horse the figure stands on its own spot again
    this.rig?.setMatrix(new THREE.Matrix4().makeScale(this.rig.figure.scale, -this.rig.figure.scale, this.rig.figure.scale));
  }

  // ---- events from the game
  swing(styleKey = null) {
    const rig = this.rig;
    if (!rig) return;
    const styled = styleKey && STYLE_CLIPS[styleKey] && rig.hasClip(STYLE_CLIPS[styleKey]) ? STYLE_CLIPS[styleKey] : null;
    const options = (this.twoHanded ? ATTACKS_2H : ATTACKS).filter((k) => rig.hasClip(k));
    if (!options.length) options.push(...ATTACKS.filter((k) => rig.hasClip(k)));
    const key = styled ?? options[Math.floor(Math.random() * options.length)];
    if (!key) return;
    this.swingKey = key;
    this.swingId++;
    this.actions.cut(); // the swing replaces a cast animation (0x42c5ff)
    this.swingUntil = this.t + this.length(key);
  }

  // An emote (EmoteAnimation 0xF9 -> 0x413949 -> 0x42c5ff(anim, 0, 0, 0)): anims.csv heading `anim` as an action,
  // category 0, for its clip's length. Moving does not stop it (0x42d398), the next action (a swing, a cast, another
  // emote) replaces it; 0x413949 only refuses to start it at |speed| >= 32 or on a steed (the caller's check).
  // Returns false when the figure has no clip for it.
  // An emote's expression (fig3.js EXPRESSION_EMOTES) for EXPRESSION_SECONDS (rig.js setExpression).
  // Facial Morphs 'None' (fig3.js faceMorphPrefs mode 2): 0x426d6a(0) returns without redrawing the face, so no
  // expression shows on the player either.
  expression(x) {
    if (faceMorphPrefs.mode === 2) return;
    this.expressionUntil = this.t + EXPRESSION_SECONDS;
    this.expressionNow = x;
    this.rig?.setExpression?.(x);
  }
  emote(anim) {
    if (!(anim > 0) || !this.rig?.hasClip(animKey(anim))) return false;
    this.actions.play(anim, { category: ACTION_CATEGORY });
    return true;
  }

  hurt() {
    if (this.rig?.hasClip('c/Flinch')) { this.hurtUntil = this.t + this.length('c/Flinch'); this.actions.cut(); }
  }

  // A cast plan's anims (spellfx-rules castPlan / effectPlan) from the server's packets: 0x42c5ff / 0x42c6de.
  castAnims(anims) { this.actions.start(anims); }
  // A live blow's animations (CombatAnimation 0xBC: combatfx-rules attackPlan / reactPlan / flinchPlan, canims.csv),
  // through the same action machine. swing() / hurt() remain for the offline duel.
  combatAnims(anims) { this.actions.start(anims); }
  // InterruptSpellCast 0x73: 0x42c75f(category)
  castInterrupt(category) { this.actions.interrupt(category); }

  castEnded() {
    if (this.rig?.hasClip('Cast End')) this.castEndUntil = this.t + this.length('Cast End');
  }

  length(key) {
    const clip = this.rig?.clipOf(key);
    return clip && clip.fps > 0 ? clip.frames / clip.fps : 0.8;
  }

  // `s`: { dead, sitting, casting, airborne, swimming (at the surface), diving, walking, speed (signed, along the
  // heading), strafe (1 left / 2 right while a strafe key moves us; else from `dir`), dir: {x, y}, turn, heading (DAoC
  // units), climbing (state 7) with vspeed (its vertical pace), inCombat, hidden (stealthed), runAbove (our speed percentage), input (a movement key held), ride ({ anim,
  // rate } on a steed or a vehicle, worldnet.js rideState) }
  update(dt, s) {
    const rig = this.rig;
    if (!rig) return;
    this.t += dt;
    const t = this.t;
    if (this.expressionUntil && t >= this.expressionUntil) { this.expressionUntil = 0; this.expressionNow = 4; }
    rig.setExpression?.(this.expressionNow ?? 4);
    // 0x499177: the swimming alternates (col 14) only while diving ([anim+0x2f] = [0x104a7fc+0x68]); at the surface
    // the state itself picks the clip (STATE.SWIM -> 'Crawl')
    rig.swimming = !!s.diving;
    const horse = this.horse?.rig;
    rig.mounted = !!horse; // 0x499177: the 'Horse Alt' clips on our horse
    // 0x42d398: moving on our horse (|speed| > 50 or strafing) ends a cast animation, unless jumping or landing
    const derivedStrafe = Math.abs(s.dir?.x ?? 0) > Math.abs(s.dir?.y ?? 0) + 0.01 && Math.abs(s.speed) > 3 ? (s.dir.x > 0 ? 1 : 2) : 0;
    const strafe = s.strafe ?? derivedStrafe;
    const running = this.actions.action;
    const landing = !!running && !running.combat && running.anim === ANIM.LAND;
    if (mountedActionEnds({ onHorse: !!horse, acting: !!running, speed: s.speed, strafing: !!strafe, jumping: this.mode === 'jump' || landing })) this.actions.cut();
    // weapons out in attack mode (AttackMode 0x74 -> 0x10498a0 -> our [obj+0x1790], game1127 0x419cd8 / 0x422d58)
    rig.setDrawn(!!s.inCombat);
    // Walking downhill leaves the ground for a frame or two at a time; only a sustained fall is a jump.
    this.airTime = s.airborne ? (this.airTime ?? 0) + dt : 0;
    s = { ...s, airborne: !s.climbing && (s.jumped || this.airTime > 0.18) };
    const was = this.was;
    // 0x411d0c(0x17): sitting down starts 'Sit Down' as an action (category 0, its clip length); standing up plays
    // nothing ('Stand Up' is never read), the locomotion clip comes back at once (castanim.js SIT_DOWN)
    if (s.sitting && !was.sitting && !s.dead) this.actions.play(SIT_DOWN, { category: SIT_CATEGORY });
    // Touching down (0x436829: the jump state 2 ends, or a fall faster than -333 after 128+ units over the ground,
    // player.js landPlays -> `landing`) starts anims.csv 6 'Land' as an action, category 0, unless a movement key is
    // held then (0x440cb6 checks forward, back, turns, strafes and jump). As every action it holds the locomotion clip
    // until its time is up.
    if (!s.airborne && was.airborne && (s.landing ?? true) && !s.dead && !s.swimming && !(s.input ?? Math.abs(s.speed) >= 20)) this.actions.play(ANIM.LAND, { category: ACTION_CATEGORY });
    // 0x43a8a3: standing, a heading change of 45 degrees or more in one frame plays 'Turn Left' / 'Turn Right' as an
    // action (not on a steed, 0x43f2e0; not swimming or diving)
    if (s.heading != null) {
      const turn = this.heading != null && !s.dead && !s.ride ? turnInPlace(this.heading, s.heading, { speed: s.speed, swimming: s.swimming, diving: s.diving }) : 0;
      if (turn) this.actions.play(turn, { category: ACTION_CATEGORY });
      this.heading = s.heading;
    }
    this.was = { sitting: s.sitting, airborne: s.airborne, casting: s.casting, dead: s.dead };

    let key, mode, opts = {};
    const speed = Math.abs(s.speed);
    // an action (a cast animation, a swing, an emote, Sit Down, Land) runs over every movement clip until its time is
    // up (0x42d398); death empties the queue (0x42c7c6) and refuses new ones (0x42c5ff)
    if (s.dead) this.actions.clear();
    const action = this.actions.update(dt, (anim, combat) => rig.clipOf(animKey(anim, combat)));
    let kind = -1;
    // 0x42c7c6: anims.csv 9 'Death' from its start, held on its last frame (a clamp clip) while dead; 0x42c826 (revive)
    // goes back to the movement clips
    if (s.dead) { key = animKey(ANIM.DEATH); mode = 'death'; kind = MOVE.DEAD; }
    else if (action) { key = animKey(action.anim, action.combat); mode = `action${action.id}`; }
    else if (t < this.swingUntil && this.swingKey) { key = this.swingKey; mode = `swing${this.swingId}`; opts = { loop: false }; }
    else if (t < this.hurtUntil && speed < 20) { key = 'c/Flinch'; mode = 'flinch'; opts = { loop: false }; }
    else if (s.casting) {
      // Cast Start plays once, then Cast Mid loops until the spell lands.
      if (!was.casting) this.castStart = t;
      const starting = rig.hasClip('Cast Start') && t - this.castStart < this.length('Cast Start');
      key = starting ? 'Cast Start' : rig.hasClip('Cast Mid') ? 'Cast Mid' : 'Idle';
      mode = starting ? 'cast-start' : 'cast-mid';
      opts = starting ? { loop: false } : {};
    } else if (t < this.castEndUntil) { key = 'Cast End'; mode = 'cast-end'; opts = { loop: false }; }
    else if (s.ride) {
      // on a steed or a vehicle (0x42c915 kind 0x18): its ride clip, at the steed's speed / 1000 (mount.js rideRate)
      key = s.ride.anim === IDLE_ANIM || !rig.hasClip(animKey(s.ride.anim)) ? 'Idle' : animKey(s.ride.anim);
      mode = `ride:${key}`;
      opts = { speed: s.ride.rate };
    } else {
      // the movement clip (0x42cff0) and its pace (0x42c915 / 0x4990c3): our state, forward speed, strafe keys, sit
      // flag, attack mode, stealth and the active weapon's stance; on our horse its strides pace the legs
      const state = s.climbing ? STATE.CLIMB : s.airborne ? STATE.JUMP : s.swimming && !s.diving ? STATE.SWIM : STATE.GROUND;
      const m = movementClip({ state, strafe, speed: s.speed, sitting: !!s.sitting, attackMode: !!s.inCombat, hidden: !!s.hidden, diving: !!s.diving, runAbove: s.runAbove ?? 100, stance: weaponStance(rig) });
      kind = m.kind;
      key = animKey(m.anim, m.combat);
      mode = kind === MOVE.JUMP || kind === MOVE.FALL ? 'jump' : `move${kind}`;
      opts = { speed: movementRate(kind, { speed: s.speed, vspeed: s.vspeed ?? 0, strides: (this.horse?.figure ?? this.figure)?.strides, diving: !!s.diving }) };
    }
    // 0x42c915 starts the clip again only when the movement kind changes; an action or one-shot starts on its own
    const restart = mode !== this.mode;
    this.mode = mode;
    this.kind = kind;
    // standing idle (kind 9) cycles through the idle variants (0x42c915, rig.playIdle); no variants while hidden
    if (kind === MOVE.IDLE) { if (!rig.playIdle('Idle', { variants: !s.hidden })) rig.play('Idle'); }
    else if (!rig.play(key, { ...opts, restart })) rig.play('Idle');
    if (horse) {
      // the horse plays every clip we start, by the same heading in its own set, at our pace (0x42c2fb), and we sit on
      // its saddle (0x47105f)
      const cur = rig.current;
      if (cur) {
        const hkey = horse.hasClip(cur.key) ? cur.key : 'Idle';
        horse.play(hkey, { loop: cur.loopOpt, speed: cur.speed, restart: this.horseClip !== cur });
        this.horseClip = cur;
      }
      horse.update(dt);
      // 0x42d398: its hoof falls, one flat sound a stride while it moves or turns and we are on the ground or swimming
      const hc = horse.current, hf = this.horse.figure;
      const moving = Math.abs(s.speed) >= 1 || !!strafe || Math.abs(s.turn ?? 0) > 0;
      if (hc && hoofStep(hoofShared, { clip: hc.clip, t: hc.t, moving, sounds: hoofSounds({ nifId: hf.nifId, ownHorse: true, grounded: !s.airborne || !!s.swimming }) })) this.onSound?.(hf.soundSet, HOOF_SOUND);
      const hs = this.horse.figure.scale;
      const hm = new THREE.Matrix4().makeScale(hs, -hs, hs);
      const saddle = horse.animator?.nodeWorld('saddle');
      if (saddle) rig.setMatrix(hm.multiply(saddleRider(saddle, rig.figure.scale / hs)));
    }
    rig.update(dt);
    // 0x42d398: our footsteps on the stride edges of the clip playing, while we move or turn (ambience.js footStep)
    if (s.steps && this.onStep && rig.current) {
      const moving = !s.dead && !s.sitting && !s.airborne && (Math.abs(s.speed) >= 1 || !!strafe || Math.abs(s.turn ?? 0) > 0);
      const kind = footStep(this.stepState, {
        clip: rig.current.clip, t: rig.current.t, moving, onSteed: !!s.steps.onSteed || !!s.ride, onHorse: !!horse, model: this.figure?.model ?? 0,
        underwater: !!s.steps.underwater, wading: !!s.steps.wading, swimming: !!s.swimming,
      });
      if (kind) this.onStep(kind, this.figure?.soundSet ?? 0);
    }
  }
}
