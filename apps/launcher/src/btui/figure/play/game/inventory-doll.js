// The character in the inventory tab's paper doll, as game1127 draws it: a second figure of our own, standing idle,
// rendered on its own into the doll's arch (stats window object +0x94, made by 0x4d3045(1, 0): 0x49895c builds a
// 256 x 256 render target with its own camera and lights, 0x498c0b).
//
// The DLL's doll camera (0x49895c / 0x498c0b, mode 1): frustum left -0.1, right 0.1, top 0.1, bottom -0.1, near 2,
// far 2000 (a 5.7 degree view, square), turned -pi/2 to look along the figure's front, placed by 0x498b24 at
// (-9.5, -0.15, 0.1) x the figure's size from it. Two lights: an ambient one (dimmer 0.5, colour 1, 1, 1) and a
// directional one (dimmer 0.5, diffuse 1, 1, 1) along the camera's view, so the figure is lit from the front at
// ambient 0.5 + 0.5 N.L. The picture is cut by data/ppdmask.tga (112 x 192, the arch; its alpha is the shape).
//
// Here the figure is a PlayerAvatar of the same model, outfit and weapons as ours (play.js `inv.doll()`), drawn by a
// WasmRenderer of its own on a 112 x 192 canvas with a see-through background (the bitmap's black shows behind it).
// The framing follows the DLL: the view is a fixed multiple of the figure's monsters.csv Tall (h of 0x498b24), so every
// race fills the arch alike; the multiple, feet row (168 of the mask, window row 205) and column (53) come from the
// real client (Emptyfoo, 2026-10-12 capture real-82: a 68-unit Briton woman, Tall 78, 141 rows tall). Until
// 2026-10-13 it fitted the figure's geometry bounds, which are the bind pose (GPU skinning) and made a dressed
// kobold about half size.
import * as THREE from '../engine/three.js';
import { PlayerAvatar } from './avatar.js';
import { DOLL_FOV, DOLL_H, DOLL_W, dollCamera } from './inventory-layout.js';

const IDLE = { dead: false, sitting: false, casting: false, airborne: false, swimming: false, walking: false, speed: 0, dir: { x: 0, y: 1 }, turn: 0, inCombat: false };

export function createInventoryDoll({ ui, maskUrl, visible = () => true }) {
  const canvas = document.createElement('canvas');
  canvas.width = DOLL_W;
  canvas.height = DOLL_H;
  canvas.className = 'ui-inv-doll';
  canvas.style.cssText = `position:absolute;width:${DOLL_W}px;height:${DOLL_H}px;pointer-events:none;`;
  // the arch: ppdmask.tga's alpha
  if (maskUrl) maskUrl.then((url) => { if (url) { canvas.style.webkitMaskImage = `url(${url})`; canvas.style.maskImage = `url(${url})`; canvas.style.webkitMaskSize = canvas.style.maskSize = '100% 100%'; } });
  void ui;
  let renderer = null;
  const scene = new THREE.Scene();
  const camera = new THREE.PerspectiveCamera(DOLL_FOV, DOLL_W / DOLL_H, 1, 100000);
  // ambient 0.5 and a front light 0.5 (the classic fixed-function look of the figures, engine renderer `classic`)
  scene.userData.classicLight = { ambient: [0.5, 0.5, 0.5], sun: [0.5, 0.5, 0.5], sunPos: null, shadow: null };
  const front = new THREE.DirectionalLight(0xffffff, 0.5);
  scene.add(front);
  const holder = new THREE.Group();
  scene.add(holder);
  let avatar = null, key = '', loading = null, framed = false, lib = null;
  let running = false, last = 0;

  async function load(src) {
    const k = JSON.stringify([src.model, src.equipment?.key ?? '', src.weapons]);
    if (k === key) return; // loaded, loading, or failed for this look (not retried every tick)
    key = k;
    const next = new PlayerAvatar(src.lib);
    lib = src.lib;
    loading = next;
    const ok = await next.load(src.model, { equipment: src.equipment ?? null }).catch(() => false);
    if (loading !== next) { if (ok) next.unload(); return; }
    loading = null;
    if (!ok) return;
    avatar?.unload();
    avatar = next;
    avatar.mount(holder);
    if (src.weapons) await avatar.setWeapons(src.weapons.weapons ?? [], src.weapons.active ?? null).catch(() => {});
    framed = false;
  }

  function frame() {
    if (!avatar?.ready) return;
    // h = monsters.csv Tall (inventory-layout.js dollCamera); 75 x the scale for a figure without one (0x425060)
    const fig = avatar.rig.figure ?? avatar.figure;
    const c = dollCamera(fig?.tall > 0 ? fig.tall : 75 * (fig?.scale ?? 1));
    camera.position.set(...c.position);
    camera.near = c.near;
    camera.far = c.far;
    camera.updateProjectionMatrix();
    camera.lookAt(...c.target);
    camera.updateMatrixWorld();
    // the front light: from the camera towards the figure
    front.position.set(c.position[0] - c.target[0], c.position[1] - c.target[1], c.position[2] - c.target[2]);
    framed = true;
  }

  function draw(now) {
    if (!running) return;
    if (!visible()) { running = false; return; } // the tab was closed: drawn again when it shows (show(true))
    requestAnimationFrame(draw);
    const dt = Math.min(0.1, Math.max(0, (now - last) / 1000));
    last = now;
    if (!avatar?.ready) return;
    renderer ??= new THREE.WebGLRenderer(canvas, { antialias: true, alpha: true });
    avatar.update(dt, IDLE);
    if (!framed) frame();
    renderer.render(scene, camera);
  }

  return {
    canvas,
    // `src`: { lib, model, equipment, weapons: { weapons, active } } of our figure (play.js), or null
    update(src) {
      if (src?.lib && src.model) load(src);
    },
    show(on) {
      if (on === running) return;
      running = on;
      if (on) { last = performance.now(); requestAnimationFrame(draw); }
    },
    // the figure's facing (radians about the vertical), for the doll's turn
    get holder() { return holder; },
    get lib() { return lib; },
    dispose() { running = false; avatar?.unload(); renderer?.dispose?.(); },
  };
}
