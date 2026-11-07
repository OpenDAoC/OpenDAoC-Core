// Riding as game1127 does it, as plain functions (node tests: mount.test.ts). Three ways to sit on something:
//
// 1. A player's own horse (ControlledHorse 0x4E with their object id, or PlayerCreate's tail; DOL IsOnHorse). There is
//    no horse object on the server: 0x41da37 / 0x423816 -> 0x4353c0 build a figure under the rider ([rider+0xd8c],
//    [rider+0x1821] = 1; the horse's [+0xe08] = the rider): horsemap.csv horse id -> monsters.csv figure (0x475410),
//    its size the rider's ([+0x18d2]), barding / saddle in [+0x192c] / [+0x1848]. Each frame the horse stands where
//    the rider is, with the rider's heading (0x43560c), and the rider's figure root sits on the horse's "saddle" node
//    (0x4356c3 -> 0x47105f, saddleRider). Every clip the rider starts (0x42c2fb) the horse starts too, by the same
//    anims.csv heading in its own set (so a cast on horseback plays the horse's Cast Start / Mid / End columns);
//    0x42d398 copies the rider's pace into the horse's controller. Strides are the horse's (0x42c915). The rider's
//    clips take their animnifs.csv 'Horse Alt' (col 15), the horse's its 'Horse Sock Alt' (col 16) when the barding is
//    above 18 (0x499177, altClip). A rider's action (a cast animation) ends once it moves (|speed| > 50 or strafing)
//    unless it is jumping or landing (0x42d398 -> 0x42c414, mountedActionEnds). The camera eye is 30 higher (70 in
//    the water; 0x4ac111) and the figure's height 30 more (0x4357b2).
// 2. A creature steed (Riding 0xC8 / position state 6 with the steed's id; DOL MountSteed: taxi horses and the like):
//    [rider+0x1844] = steed, [steed+0xdf8] = rider (0x423212, 0x411e42). The rider stands on the steed's "saddle" node
//    (0x497f64; no figure -> the steed's spot, 5 up; for ourselves 16 up, 0x497e8f) with the steed's heading and plays
//    the steed's monnifs.csv 'Ride Anims' heading (0x42c8e3: 0 -> 71 'Ride Horse', 8 'Idle' when the steed is not
//    known), at the steed's speed / 1000 (controller mode 2, 0x4990c3; rideRate).
// 3. A vehicle (MovingObjectCreate flag 0x02, an objects.csv model such as 2646-2648 the boats): [rider+0x144] =
//    vehicle, [rider+0x20] = seat. The rider stands on the model's "saddleNN" node (seat, 0 -> 1; "siegepoint_NN" for
//    a siege weapon on it; 0x42f4be -> 0x471283), with the vehicle's heading, or for a 'Player Boat' the node's own
//    (0x47130b, seatHeading). Seats up to # small + # large siege + 1 stand idle, the others play 110 'Boat Ride'
//    (0x42c881). The boat's captain (seat 1) may pull the camera out to 1500 (0x4ac5c7).
import * as THREE from '../engine/three.js';

export const RIDE_HORSE = 71; // anims.csv heading 71 'Ride Horse'
export const BOAT_RIDE = 110; // 110 'Boat Ride'
export const IDLE = 8;
export const MOUNT_EYE = 30; // 0x4ac111: the eye over a rider on their own horse
export const MOUNT_EYE_SWIM = 40; // ... and this much more swimming
export const MOUNT_HEIGHT = 30; // 0x4357b2: the figure's height ([obj+0x171c]) on their own horse
export const SOCK_BARDING = 18; // 0x42d398: [horse+0x192c] > 0x12 -> controller +0x2e
export const STEED_LIFT = 5; // 0x497f64 / 0x42f4be: a rider of a steed without a figure / a seat node
export const OWN_STEED_LIFT = 16; // 0x497e8f: ourselves on such a steed
export const CAPTAIN_CAMERA = 1500; // 0x4ac5c7: the camera's far limit for a boat's seat 1 (else 500)

// 0x42c8e3: the anims.csv heading a rider of `steedFigure` plays (its monnifs.csv 'Ride Anims'); `known` false when
// the steed is not there ([rider+0x1844] = -1 from a position update naming a steed we do not have).
export function riderAnim(steedFigure, { known = true } = {}) {
  if (!known) return IDLE;
  return steedFigure?.rideAnim > 0 ? steedFigure.rideAnim : RIDE_HORSE;
}

// 0x42c881: a vehicle seat's heading index; `siege` the objects.csv record's { small, large } (cols 62 / 63).
export function seatAnim(siege, seat) {
  const small = siege?.small | 0, large = siege?.large | 0;
  return (small || large) && seat <= small + large + 1 ? IDLE : BOAT_RIDE;
}

// 0x471283: the node of a vehicle a seat's rider stands on.
export function seatNode(seat, siegeWeapon = false) {
  const n = String(seat > 0 ? seat : 1).padStart(2, '0');
  return siegeWeapon ? `siegepoint_${n}` : `saddle${n}`;
}

// 0x47130b: a player boat's rider faces the way the seat node does: -0xc00 - the node's world z angle (Gamebryo
// ToEulerAnglesXYZ: atan2(-r01, r00) of its world rotation) in heading units. `m` a THREE.Matrix4 (column vectors,
// rows as Gamebryo stores them).
export function seatHeading(m) {
  const e = m.elements; // column-major: r00 = e[0], r01 = e[4]
  const z = Math.atan2(-e[4], e[0]);
  return (((-0xc00 - Math.round((z * 4096) / (2 * Math.PI))) % 4096) + 4096) % 4096;
}

// 0x4990c3 mode 2: a creature steed's rider plays its ride clip at the steed's speed / 1000, raised to 1/3 between
// 0.05 and 1/3 (0 standing still: the pose holds).
export function rideRate(steedSpeed) {
  const r = Math.abs(steedSpeed || 0) * 0.001;
  return r > 0.05 && r < 0.33 ? 0.33 : r;
}

// 0x42d398: a rider on their own horse whose action (cast animation) runs ends it once it moves: |speed| > 50 or a
// strafe, unless the clip it last started is the Jump (5) or Land (6) column.
export function mountedActionEnds({ onHorse, acting, speed = 0, strafing = false, jumping = false }) {
  return !!onHorse && !!acting && (Math.abs(speed) > 50 || !!strafing) && !jumping;
}

// 0x499177: the clip a figure plays for `clipId` of `set` (the server's animSet answer): its swimming alternate
// (col 14) while swimming, then its 'Horse Alt' (col 15) for a rider on their own horse, then its 'Horse Sock Alt'
// (col 16) for such a horse with barding above 18. Returns the clip id.
export function altClip(set, clipId, { swimming = false, mounted = false, sock = false } = {}) {
  let id = clipId;
  const clip = () => set?.anims?.[id];
  if (swimming && clip()?.swim && set.anims[clip().swim]) id = clip().swim;
  if (mounted && clip()?.horse && set.anims[clip().horse]) id = clip().horse;
  if (sock && clip()?.sock && set.anims[clip().sock]) id = clip().sock;
  return id;
}

// 0x4357b2: the height a figure's name plate hangs at ([obj+0x171c] -> 0x47282c) from its height `tall`: on their own
// horse 30 more; on a steed two thirds, but the whole of it on a steed without a figure or on 575 'Mine Cart'; on a
// vehicle seat that stands the whole, one that sits (Boat Ride) two thirds. `ride`: { vehicle, anim, steedNif } or null.
export const MINE_CART = 575;
/** @param {number} tall @param {{ onHorse?: boolean, ride?: { vehicle?: boolean, anim?: number, steedNif?: number } | null }} [o] */
export function riderHeight(tall, { onHorse = false, ride = null } = {}) {
  if (ride) {
    if (ride.vehicle) return ride.anim === BOAT_RIDE ? Math.trunc((tall * 2) / 3) : tall;
    if (!ride.steedNif || ride.steedNif === MINE_CART) return tall;
    return Math.trunc((tall * 2) / 3);
  }
  return onHorse ? tall + MOUNT_HEIGHT : tall;
}

// Whether the horse under a rider plays its sock alternates (barding above 18).
export const sockBarding = (mount) => (mount?.barding | 0) > SOCK_BARDING;

// 0x47105f: where the rider's figure goes, in the horse's figure space: the saddle node's position, turned by its
// rotation x Y(pi/2) x X(pi/2) (Gamebryo MakeYRotation / MakeXRotation, 0x675ca0 / 0x675c60; the angle is
// [0x9a16b0] x 0.5, pi set at start-up). The client puts this on the rider's root under its own placement; the rest
// "saddle" of classic_body01_mount_horse.nif / Horse01.NIF turns into the identity, so the rider sits upright facing
// forward and follows the saddle as the horse moves. `saddle` is the node's matrix in the horse figure (rig
// nodeWorld), `scale` the rider's figure scale over the horse's.
const HALF_PI = Math.PI / 2;
const Y_TURN = new THREE.Matrix4().set(Math.cos(HALF_PI), 0, -Math.sin(HALF_PI), 0, 0, 1, 0, 0, Math.sin(HALF_PI), 0, Math.cos(HALF_PI), 0, 0, 0, 0, 1);
const X_TURN = new THREE.Matrix4().set(1, 0, 0, 0, 0, Math.cos(HALF_PI), Math.sin(HALF_PI), 0, 0, -Math.sin(HALF_PI), Math.cos(HALF_PI), 0, 0, 0, 0, 1);
export function saddleRider(saddle, scale = 1, out = new THREE.Matrix4()) {
  const p = new THREE.Vector3().setFromMatrixPosition(saddle);
  out.extractRotation(saddle).multiply(Y_TURN).multiply(X_TURN);
  out.setPosition(p.x, p.y, p.z);
  if (scale !== 1) out.multiply(new THREE.Matrix4().makeScale(scale, scale, scale));
  return out;
}

// A point of a figure's node in the creature's own frame (x right, y forward, z up, as zone coordinates go): the
// node's position through the figure's heading and scale (figureMatrix without the zone frame). For 0x497f64 /
// 0x42f4be, which put a rider on the node's world position. Returns { x, y, z } offsets from the creature's spot.
export function nodeOffset(node, heading, scale = 1) {
  const p = new THREE.Vector3().setFromMatrixPosition(node);
  const turn = (heading / 4096) * Math.PI * 2, c = Math.cos(turn), s = Math.sin(turn);
  const x = p.x * scale, y = -p.y * scale, z = p.z * scale; // figureMatrix's scale(s, -s, s)
  return { x: x * c - y * s, y: x * s + y * c, z };
}

// ---- how a horse looks (0x4353c0 -> 0x416cbd / 0x417841 / 0x473ef3). game1127 keeps horse id ([horse+0x118]), saddle
// ([+0x1848], a horsearmorthememap.csv row), barding ([+0x192c]), saddle colour ([+0x17b4]) and barding colour /
// emblem ([+0x14]; 0x4E byte 3 bit 0x80 is its bit 16) and horsemap col 3 as the body texture ([+0x1782]), but uses
// most of them only for a Catacombs horse figure (0x43465a: monnifs col 12 = 3, the Horse_Medium rows 737-861 / fig3
// 48-59): there the saddle theme's Selection, the barding and body 0 pick horsematerialmap.csv mesh lists
// (meshmateriallist.csv, 0x473d6b shows / drops meshes), the saddle skin is the theme's Skin (0x4177c3), the body its
// fig3haircolormap colour and the saddle its tints.csv dye (0x498107). Every horsemap.csv row's monster (2033 / 2035 /
// 2037 / 2034 ... all monsters.csv NIF 784 'Classic_Body01_Mount_Horse', no Catacombs NIF in col 67) is a CLASSIC
// figure, so none of that applies: every horse is drawn with its monster's own skin (col 3, 6726). What does apply:
//   - the barding colour / emblem goes on node 'Cloak1' (0x416cbd -> 0x481d63, detail = monsters col 75 'CatSkin
//     Cloak'); classic_body01_mount_horse.nif has one mesh 'Body' and no Cloak1, so nothing shows;
//   - the monster's 'Mon Effect' set (col 40) when the Catacombs-models option for creatures is on ([0xf8dbcc], as this
//     port assumes for every creature): 2034 Nightmare 115, 2036 Undead 117, 2159 Earth 118, 2161 Frost 121, 2164
//     Rainbow 122, 2160 Flame 123, 2044 Storm 124, 2184 White Unicorn 125 (0x416cbd -> 0x433beb; remote.js / play.js
//     horse effects);
//   - barding above 18 plays the 'Horse Sock Alt' clips (sockBarding).

// ---- horse sounds (creatures.csv sets, server spell-sounds.ts; spellsounds.js plays them)
// 0x41da37: ourselves only, while our horse's figure exists ([ours+0xd8c], built by the own-details 0x4E (object id 0)
// or the first mount): the riding flag [+0x1821] going on plays row 0x29 misc09 (kind 23, g_Horse_Growl), going off
// misc10 (kind 24, g_Horse_Blow), at our position (0x45476c, 3D). Row 41 whatever the horse is. Others' mounts are
// silent.
export const HORSE_SOUND_SET = 41;
export const MOUNT_SOUND = 23;
export const DISMOUNT_SOUND = 24;
export function mountSound({ figure = false, was = false, on = false }) {
  if (!figure || !!was === !!on) return 0;
  return on ? MOUNT_SOUND : DISMOUNT_SOUND;
}

// 0x42d398 (per creature each frame): hoof falls of the creature steed we ride (0x43f2e0) or of our own horse while
// we sit on it, and only a creature's (type 2). The steed's movement kind (0x42cff0) must be walk 0, run 8, back 0xc,
// turn left / right 0xd / 0xe, 0x19 (fast, +0x1756) or 0x1c (hidden walk), so it moves or turns. Then with
// f = trunc(base fps x clip time) mod frames of its clip and one flag for every steed (DAT_0245bda8): flag 0 and
// f >= frames / 2 -> flag 1 and its creatures.csv kind 7 'move on dirt' (monsters col 15 set; 41 g_Gallop_OnDirt,
// "the animation contains all four steps, so the sounds do too") plays, flat (0x42e8c8 -> 0x454718 -> 0x554a26, not
// placed), but only for monnifs 262 'Horse' (horse01) or our own horse when its rider is on the ground or swimming
// (controller +0x30, 0x42de17); flag 1 and 0 <= f < frames / 2 -> flag 0. One sound per stride, at its half.
export const HOOF_SOUND = 7;
export const HORSE_NIF = 262;
export const hoofShared = { on: false };
export function hoofStep(state, { clip, t = 0, moving = false, sounds = false }) {
  if (!moving || !clip) return false;
  const frames = clip.frames || 1, base = clip.base || 15;
  const f = Math.trunc(base * t) % frames, half = Math.trunc(frames / 2);
  if (!state.on) {
    if (f < half) return false;
    state.on = true;
    return !!sounds;
  }
  if (f >= 0 && f < half) state.on = false;
  return false;
}
// Which steeds sound their hooves: a creature (not a vehicle) whose drawn NIF is 262, or our own horse.
export const hoofSounds = ({ nifId = 0, ownHorse = false, grounded = true }) => nifId === HORSE_NIF || (ownHorse && grounded);

// 0x42d398, ourselves on a steed drawn with monnifs 575 'Mine Cart' ([steed+0x50] = 0x23f): while the steed's speed
// is not 0 its kind 7 (set 180 s_MineCartTemp) starts once, flat, and is kept in [ours+0x18cc]; it stops (0x4545af)
// when the cart stands or we are off it.
export const mineCartRolls = ({ nifId = 0, speed = 0 }) => nifId === MINE_CART && speed !== 0;
