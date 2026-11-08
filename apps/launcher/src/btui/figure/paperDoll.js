// The figure in the Character window's paper doll, drawn the way game1127 draws the one in its own inventory doll.
// The figure code is the browser client's (daoc-blackthorn/play, vendored under ./play, see ./play/README.md);
// this file is its inventory-doll.js fitted to a BTUI canvas of any size:
// - the DLL's doll camera (0x49895c / 0x498c0b mode 1): a narrow square-pixel perspective view (frustum +-0.1 at
//   near 2), framed so the figure's monsters.csv Tall fills the same share of the picture for every race
//   (play's inventory-layout.js dollCamera, measured against the real client's 112 x 192 arch);
// - its two lights: ambient 0.5 and a directional 0.5 along the camera's view;
// - the figure standing idle, dressed in the worn items, with the active weapons in hand or on the belt and the
//   guild emblem on the cloak and shield.
// The game cuts the picture with data/ppdmask.tga (the arch); the BTUI well is a plain rectangle.
import * as THREE from './play/engine/three.js';
import { PlayerAvatar } from './play/game/avatar.js';
import { FigureLibrary, activeWeaponSlots, applyEmblems, attachHelmFor } from './play/game/rig.js';
import { playerLook } from './play/game/fig3.js';
import { DOLL_FOV, DOLL_FRAME, DOLL_H, DOLL_W, dollCamera } from './play/game/inventory-layout.js';
import { parseTGA } from './play/engine/loaders.js';
import { apiUrl } from './play/zone-viewer/api.js';

const IDLE = { dead: false, sitting: false, casting: false, airborne: false, swimming: false, walking: false, speed: 0, dir: { x: 0, y: 1 }, turn: 0, inCombat: false };

// The doll is drawn only when something it shows changes (look, turn, size). A BTUI window's every paint is copied
// whole into the game's texture on the game's render thread, so a canvas redrawn every frame would cost that copy
// 120 times a second. With 0 the figure stands still, posed like a statue 3 s into its idle (rig.playIdle statue);
// above 0 it plays its idle at that many frames a second.
const IDLE_FPS = 0;

// Not all of a figure has arrived when it is dressed: some skins (gloves, boots, a helm's) are fetched and set on
// their materials after the avatar is posed, and the renderer skips frames until its WebAssembly core has loaded.
// So after every change the doll keeps drawing at SETTLE_FPS until its textures have stopped changing for
// SETTLE_QUIET_MS (never past SETTLE_MAX_MS).
const SETTLE_FPS = 10;
const SETTLE_QUIET_MS = 1500;
const SETTLE_MAX_MS = 20000;

const textureIds = new WeakMap();
let nextTextureId = 1;
const textureId = (t) => {
  let id = textureIds.get(t);
  if (!id) textureIds.set(t, (id = nextTextureId++));
  return id;
};
// What the figure's materials show: each map, its version, and whether its pixels are on hand.
function textureSignature(root) {
  let sig = '';
  root.traverse((o) => {
    if (!o.isMesh) return;
    for (const m of Array.isArray(o.material) ? o.material : [o.material]) {
      if (!m) continue;
      for (const k of ['map', 'detailMap', 'darkMap', 'emissiveMap']) {
        const t = m[k] ?? m.uniforms?.[k]?.value;
        sig += t?.isTexture ? `${textureId(t)}.${t.version}${t.userData?.released ? 'r' : ''},` : '-,';
      }
    }
  });
  return sig;
}

let sharedLib = null;
const library = () => (sharedLib ??= new FigureLibrary());

// The real arch's framing (rows of the 192-row mask) scaled to a canvas `w` x `h`, the figure kept where the arch
// keeps it: its feet 168/192 of the way down, its middle 2.7 px left of the arch's centre line.
function frameFor(w, h) {
  const s = h / DOLL_H;
  return { ...DOLL_FRAME, height: DOLL_FRAME.height * s, feet: DOLL_FRAME.feet * s, centre: w / 2 - (DOLL_W / 2 - DOLL_FRAME.centre) * s };
}

// PlayerAvatar.load without its preload of every movement and combat clip (play's game/avatar.js PRELOAD, ~35
// files a re-dress would wait for): the doll only ever stands idle.
const DOLL_CLIPS = ['Idle', '#13', '#14', '#15'];
async function standingAvatar(lib, model, equipment) {
  const figure = await lib.figure(model);
  if (!figure) return null;
  const rig = await lib.createRig(figure, { cut: 0, equipment });
  if (!rig.animated) { rig.dispose(); return null; }
  await rig.preload(DOLL_CLIPS);
  const avatar = new PlayerAvatar(lib);
  avatar.helm = await attachHelmFor(lib, rig, equipment);
  avatar.rig = rig;
  avatar.figure = rig.figure;
  rig.setMatrix(new THREE.Matrix4().makeScale(rig.figure.scale, -rig.figure.scale, rig.figure.scale));
  avatar.mode = '';
  return avatar;
}

// A dyed weapon or shield (an item value 1-255, tints.csv): game1127 hangs it with the dye colour (0x422630 ->
// 0x498107 -> 0x472ac6 -> 0x48ac47 "FigAssociation" +0xc0) and draws it with D3DRS_TEXTUREFACTOR = that colour
// in a MODULATE stage (0x45c77b), so the whole texel takes the colour: the engine's tint with an all-zero mask.
async function dyeHeldItems(lib, avatar, items) {
  const table = await lib.tints();
  for (const a of avatar.rig?.attachments ?? []) {
    const slot = a.weapon?.slot;
    if (slot == null) continue;
    const value = items.find((i) => i.slot === slot)?.color ?? 0;
    const dye = value > 0 && value < 256 ? table[value] : null;
    if (!dye) continue;
    const tint = dye.map((v) => v / 255);
    a.object.traverse((o) => {
      if (!o.isMesh) return;
      o.material = o.material.clone(); // the model's materials are shared by every wearer
      o.material.userData = { ...o.material.userData, engineTint: tint, engineTintMask: [0, 0, 0, 0] };
    });
  }
}

// data/ppdmask.tga (the game's doll arch, 112 x 192) as a PNG data URL whose alpha is the arch, for a CSS mask.
let archMask = null;
export function dollArchMask() {
  archMask ??= fetch(apiUrl('ui/ppdmask'))
    .then((r) => (r.ok ? r.arrayBuffer() : null))
    .then((buffer) => {
      if (!buffer) return null;
      const tga = parseTGA(buffer);
      const c = document.createElement('canvas');
      c.width = tga.width;
      c.height = tga.height;
      const ctx = c.getContext('2d');
      const image = ctx.createImageData(tga.width, tga.height);
      // the arch is the alpha; a file without transparency carries it as brightness instead
      const n = tga.width * tga.height;
      let hasAlpha = false;
      for (let i = 0; i < n && !hasAlpha; i++) hasAlpha = tga.data[i * 4 + 3] < 255;
      for (let i = 0; i < n; i++) {
        const o = i * 4;
        image.data[o + 3] = hasAlpha ? tga.data[o + 3] : Math.max(tga.data[o], tga.data[o + 1], tga.data[o + 2]);
      }
      ctx.putImageData(image, 0, 0);
      return c.toDataURL('image/png');
    })
    .catch(() => null);
  return archMask;
}

/**
 * @param {HTMLCanvasElement} canvas
 * @param {{ onStatus?: (status: string) => void }} options
 */
export function createPaperDoll(canvas, { onStatus } = {}) {
  const lib = library();
  const scene = new THREE.Scene();
  const camera = new THREE.PerspectiveCamera(DOLL_FOV, canvas.width / canvas.height, 1, 100000);
  scene.userData.classicLight = { ambient: [0.5, 0.5, 0.5], sun: [0.5, 0.5, 0.5], sunPos: null, shadow: null };
  const front = new THREE.DirectionalLight(0xffffff, 0.5);
  scene.add(front);
  const holder = new THREE.Group();
  scene.add(holder);
  let yaw = 0; // turned by dragging across the doll (radians about the figure's up axis)
  let renderer = null;
  let avatar = null;
  let key = '';
  let ticket = 0;
  let framed = false;
  let running = false;
  let last = 0;
  let disposed = false;
  let dirty = true; // something the picture shows changed since it was last drawn
  let scheduled = false; // a frame is already requested
  let settleStart = 0; // when the doll last changed (performance.now)
  let settleQuietSince = 0; // when its textures last changed
  let settleSig = '';
  let lastSettleDraw = 0;
  let coreReady = false; // the renderer's WebAssembly core has loaded (frames before that are skipped)

  const status = (s) => onStatus?.(s);

  async function load(look) {
    const k = JSON.stringify(look);
    if (k === key) return;
    key = k;
    const mine = ++ticket;
    const started = performance.now();
    status('loading');
    try {
      const fig = await lib.figure(look.model);
      if (!fig) throw new Error(`no figure for model ${look.model}`);
      const female = !!fig.female;
      const face = fig.fig3 && look.face?.length ? playerLook(look.face, look.vampiir ? 0x40 : 0) : null;
      const flags = { hoodUp: !!look.hoodUp, cloakHidden: !!look.cloakHidden, helmHidden: !!look.helmHidden, ...(face ? { look: face } : {}) };
      const worn = (look.items ?? []).filter((i) => i.model && i.slot >= 21).map((i) => ({ slot: i.slot, model: i.model, texture: i.color || 0, extension: i.extension || 0 }));
      let equipment = await lib.equipmentFor(worn, female, flags);
      // A classic player's hair is hair.csv's skin for its hair colour, not the monsters.csv head skin (game1127
      // 0x417841; figure-assets/figures.ts hairSkins). The colour is the look's raw hair colour byte.
      const hair = !fig.fig3 ? fig.hairSkins?.[(look.face?.[4] ?? 0) & 0xff] : null;
      if (hair) equipment = { ...equipment, classicSkins: { ...equipment.classicSkins, head: hair }, key: `${equipment.key}|hair:${hair}` };
      const next = await standingAvatar(lib, look.model, equipment);
      if (mine !== ticket || disposed) { next?.unload(); return; }
      if (!next) throw new Error(`could not pose model ${look.model}`);
      avatar?.unload();
      avatar = next;
      avatar.mount(holder);
      const weapons = (look.items ?? []).filter((i) => i.slot >= 10 && i.slot <= 13 && i.model).map((i) => ({ slot: i.slot, model: i.model }));
      await avatar.setWeapons(weapons, activeWeaponSlots(look.visibleWeapons ?? 0xff, [], false)).catch(() => {});
      await dyeHeldItems(lib, avatar, look.items ?? []);
      const emblemOf = (slot) => (look.items ?? []).find((i) => i.slot === slot)?.emblem || 0;
      await applyEmblems(lib, holder, { cloak: emblemOf(26), shield: emblemOf(11) }).catch(() => {});
      if (mine !== ticket || disposed) return;
      pose();
      framed = false;
      redraw();
      status('ready');
      console.info(`[PaperDoll] dressed in ${Math.round(performance.now() - started)} ms`);
    } catch (error) {
      if (mine === ticket) status(`error: ${error?.message ?? error}`);
    }
  }

  function frame() {
    const fig = avatar.rig.figure ?? avatar.figure;
    const tall = fig?.tall > 0 ? fig.tall : 75 * (fig?.scale ?? 1);
    const c = dollCamera(tall, frameFor(canvas.width, canvas.height), canvas.width, canvas.height);
    camera.aspect = canvas.width / canvas.height;
    camera.position.set(...c.position);
    camera.near = c.near;
    camera.far = c.far;
    camera.updateProjectionMatrix();
    camera.lookAt(...c.target);
    camera.updateMatrixWorld();
    front.position.set(c.position[0] - c.target[0], c.position[1] - c.target[1], c.position[2] - c.target[2]);
    framed = true;
  }

  // Stands the freshly dressed figure in its idle. Still (IDLE_FPS 0): the rig's statue idle, one 3 s step so the
  // crossfade into the clip is over, then frozen (the same update hangs the weapons and helm on that pose).
  function pose() {
    const rig = avatar?.rig;
    if (!rig) return;
    if (IDLE_FPS > 0) {
      avatar.update(0, IDLE);
      return;
    }
    if (!rig.playIdle('Idle', { variants: false, statue: true })) rig.play('Idle');
    rig.update(0);
  }

  function schedule() {
    if (scheduled || !running || disposed) return;
    scheduled = true;
    requestAnimationFrame(draw);
  }

  function redraw() {
    dirty = true;
    const now = performance.now();
    settleStart = settleQuietSince = now;
    settleSig = '';
    schedule();
  }

  // While settling, a frame every 1 / SETTLE_FPS s, and the settle stretched while the textures keep changing.
  function settling(now) {
    if (!settleStart) return false;
    if (now - settleStart > SETTLE_MAX_MS) { settleStart = 0; return false; }
    const sig = textureSignature(holder);
    if (sig !== settleSig) { settleSig = sig; settleQuietSince = now; dirty = true; }
    if (coreReady && now - settleQuietSince > SETTLE_QUIET_MS) { settleStart = 0; return false; }
    if (now - lastSettleDraw >= 1000 / SETTLE_FPS) dirty = true;
    return true;
  }

  function draw(now) {
    scheduled = false;
    if (!running || disposed || !avatar?.ready) return;
    if (IDLE_FPS > 0) {
      const dt = (now - last) / 1000;
      if (dt >= 1 / IDLE_FPS) {
        last = now;
        avatar.update(Math.min(0.25, dt), IDLE);
        dirty = true;
      }
      schedule();
    }
    if (settling(now)) schedule();
    if (!dirty) return;
    try {
      if (!renderer) {
        renderer = new THREE.WebGLRenderer(canvas, { antialias: true, alpha: true });
        Promise.resolve(renderer.ready).then(() => { coreReady = true; if (!disposed) redraw(); }, () => {});
        canvas.addEventListener('webglcontextrestored', () => redraw());
      }
    } catch (error) {
      running = false;
      status(`error: ${error?.message ?? error}`);
      return;
    }
    dirty = false;
    lastSettleDraw = now;
    holder.rotation.y = yaw;
    if (!framed) frame();
    renderer.render(scene, camera);
  }

  return {
    /** `look`: { model, face, vampiir, hoodUp, cloakHidden, helmHidden, visibleWeapons, items: [{ slot, model, color, extension, emblem }] } */
    update(look) {
      if (look?.model) void load(look);
    },
    /** Turns the figure to `radians` about its up axis (0 faces the viewer). */
    setYaw(radians) {
      if (radians === yaw) return;
      yaw = radians;
      redraw();
    },
    resize(w, h) {
      if (canvas.width === w && canvas.height === h) return;
      canvas.width = w;
      canvas.height = h;
      renderer?.setSize?.(w, h, false);
      framed = false;
      redraw(); // resizing a canvas clears it
    },
    show(on) {
      if (on === running) return;
      running = on;
      if (on) {
        last = performance.now();
        redraw();
      }
    },
    dispose() {
      disposed = true;
      running = false;
      avatar?.unload();
      renderer?.dispose?.();
    },
  };
}
