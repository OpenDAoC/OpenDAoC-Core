// Individually animated figures for the Game module. The zone viewer draws every spawn of a
// figure as one instanced mesh that shares a single idle pose (zone-viewer/mobs.js); a
// creature that walks, fights or dies needs its own pose, so the game swaps the ones near the
// player for a Rig: its own copy of the figure's meshes, skinned on the CPU by the same
// animator, playing clips from the figure's animation set (anims.csv / canims.csv).
//
// FigureLibrary is the shared cache (figures, animation sets, keyframe files, mesh templates,
// weapon models); a Rig is one figure standing in the scene.
import * as THREE from '../engine/three.js';
import { applyTexturePasses } from '../engine/texture-passes.js';
import { apiUrl } from '../zone-viewer/api.js';
import { decodeTexture } from '../zone-viewer/assets.js';
import { P } from '../zone-viewer/builders.js';
import { createAnimator, gpuSkinning, readTracks } from '../zone-viewer/figureanim.js';
import { IDLE, animKey, clipBlend, combatClip, idleShared, idleWrapped, indexClip, nextIdle } from './castanim.js';
import { altClip } from './mount.js';
import { hoodRaised } from './fig3.js';
import { createFigureLoader } from '../zone-viewer/mobs.js';
import { currentFigureVersions, usesCatacombs } from './gameprefs.js';
import { INVALID_REF, parseNif } from '../zone-viewer/nif.js';
import { buildParts, localMatrix, nodeWorlds } from '../zone-viewer/nifmesh.js';
import { morphVertices } from '../zone-viewer/fig3mesh.js';

// The parts of a figure each inventory slot dresses (see equipmentFor).
const ARMOUR_PARTS = { 21: ['helm'], 22: ['gloves'], 23: ['boots'], 25: ['body', 'lbody'], 26: ['cloak'], 27: ['legs'], 28: ['arms'] };
// How far a statue's idle runs before it freezes, in seconds (0x42c915: param_7 = 3000 ms; rig playIdle).
export const STATUE_STEP = 3;

const json = async (path) => {
  const res = await fetch(apiUrl(path));
  if (!res.ok) throw new Error((await res.json().catch(() => null))?.error || res.statusText);
  return res.json();
};

// Emblem patterns (game1127 0x4814e2): each a 2x4 texture whose cells take the emblem's dark (0) or light (1)
// colour, rows top first; the cloak's and shield's first UV set lays the pattern out over them.
const EMBLEM_PATTERNS = [
  [0, 1, 1, 0, 1, 0, 1, 0],
  [0, 1, 0, 1, 0, 1, 1, 0],
  [1, 1, 1, 1, 0, 0, 1, 0],
  [0, 0, 0, 0, 0, 0, 0, 0],
];

// An emblem value as the server sends it for cloaks and shields (game1127 0x47b1e5): below 256 it is a plain
// dye, otherwise the symbol (insignia.csv id) is bits 9-16, the pattern bits 7-8 and the colour pair bits 0-6
// (dark colour * 8 + light colour, patterns.csv sets 1 and 2).
export function decodeEmblem(value) {
  if (!(value >= 256)) return null;
  return { logo: (value >> 9) & 0xff, pattern: (value >> 7) & 3, dark: (value & 0x7f) >> 3, light: value & 7 };
}

// Shows the wearer's emblems: materials marked as a cloak's or a shield's (mobs.js, nifmesh.js) get the emblem's
// pattern and symbol on each mesh, so shared materials stay shared. `emblems`: { cloak, shield } values.
export async function applyEmblems(lib, object, emblems) {
  const meshes = [];
  object.traverse((o) => { const slot = o.isMesh && o.material?.userData?.emblemSlot; if (slot) meshes.push([o, slot]); });
  for (const [mesh, slot] of meshes) {
    const emblem = await lib.emblem(emblems?.[slot]);
    if (emblem) mesh.userData.engineEmblem = emblem; else delete mesh.userData.engineEmblem;
  }
}

// A Catacombs figure drawn as its classic one (the classic NIF's animation set, strides, idle, scale and ride clip;
// figures.ts `classic`), as the zone viewer's loader falls back to it.
export function classicFigure(figure) {
  if (!figure?.fig3) return figure;
  return { ...figure, ...figure.classic, fig3: undefined, classic: undefined };
}

export class FigureLibrary {
  constructor() {
    this.boneNames = [];
    this.loader = null;
    this.figures = new Map();
    this.sets = new Map();
    this.tracks = new Map();
    this.templates = new Map();
    this.weapons = new Map();
    this.itemTextures = new Map();
    this.appearances = new Map();
  }

  // Bone names come with any figure lookup; `known` are the ones a zone's mob load already fetched.
  async ensureBones(known) {
    if (known?.length) this.boneNames = known;
    if (!this.boneNames.length) this.boneNames = (await json('figure/models?ids=14')).animNodes ?? [];
    this.loader ??= createFigureLoader(this.boneNames);
  }

  // The figure of monsters.csv `model` as the figure versions say (Configure Figure Versions, gameprefs.js
  // usesCatacombs; game1127 0x434599): a Catacombs figure, or its classic one when the race / gender (or, for a
  // ridden horse, Horses) is set to Classic. `horse`: the horse a player rides (user.dat "500-0").
  figure(model, { horse = false } = {}) {
    const key = horse ? `horse:${model}` : model;
    if (!this.figures.has(key)) {
      this.figures.set(key, (async () => {
        await this.loadFigureVersions();
        const d = await json(`figure/models?ids=${model}`);
        if (d.animNodes?.length) this.boneNames = d.animNodes;
        const figure = d.models?.[model] ?? null;
        return figure?.fig3 && !usesCatacombs(this.versions, model, { horse }) ? classicFigure(figure) : figure;
      })());
    }
    return this.figures.get(key);
  }

  // The figure versions in force (gameprefs.js currentFigureVersions), loaded once.
  loadFigureVersions() {
    this.versionsReady ??= currentFigureVersions().then((v) => { this.versions ??= v; }).catch(() => {});
    return this.versionsReady;
  }

  // New figure versions (the Figure Version Config window's Done): figures and meshes are made again as they are
  // asked for (0x5a3d8c reloads the figure templates); the game then rebuilds the figures in the world.
  setFigureVersions(versions) {
    this.versions = versions;
    this.versionsReady = Promise.resolve();
    this.figures.clear();
    this.templates.clear();
  }

  // horsemap.csv: ControlledHorse horse id -> { model, body, name } (the figure a player's own horse is drawn with)
  horses() {
    this.horseKinds ??= json('figure/horses').then((d) => d.horses ?? {}).catch(() => ({}));
    return this.horseKinds;
  }

  emotes() {
    this.emoteList ??= json('character/emotes').then((d) => d.emotes ?? []).catch(() => []);
    return this.emoteList;
  }

  // How an armour object dresses a figure; see server/zone-viewer/figures.ts appearance: `parts` for a classic
  // figure, `cata` for a Catacombs one.
  appearance(objectId, female) {
    const key = `${objectId}:${female ? 1 : 0}`;
    if (!this.appearances.has(key)) this.appearances.set(key, json(`object/${objectId}/appearance${female ? '?female=1' : ''}`).catch(() => ({})));
    return this.appearances.get(key);
  }

  // What a list of worn items ({ slot, model }: inventory slot, objects.csv id) does to a figure: the
  // skins and cuts of its armour slots, and the weapons in its hands. `key` names the outfit.
  // Armour dyes by tints.csv id (see figures.ts tints).
  tints() {
    this.tintTable ??= json('figure/tints').catch(() => ({}));
    return this.tintTable;
  }

  // `dress` is the same outfit for a Catacombs figure (game/fig3.js): each armour item with its extension byte
  // (the cut the server sends) and the object's Catacombs record.
  // `flags`: { hoodUp, cloakHidden, helmHidden } from the equipment packet (game-net parseEquipmentUpdate).
  async equipmentFor(items, female, flags = null) {
    const skins = {}, cuts = {}, weapons = [], tints = {}, tintMasks = {}, dressed = [], classic = [], classicSkins = {}, classicTintMasks = {};
    let helm = null, classicHelm = null;
    const table = await this.tints();
    for (const { slot, model, texture, extension = 0 } of [...items].sort((a, b) => a.slot - b.slot)) {
      if (!model) continue;
      if (slot >= 10 && slot <= 13) { weapons.push({ slot, model }); continue; }
      const wears = ARMOUR_PARTS[slot];
      // a classic figure takes its part values from every item of slots 21-37 (fig3.js classicPartValues, 0x424633)
      if (!wears && !(slot >= 21 && slot <= 37)) continue;
      const look = await this.appearance(model, female);
      if (look.classic) classic.push({ slot, object: look.classic });
      if (!wears) continue;
      const parts = look.parts ?? {};
      if (look.cata) dressed.push({ slot, extension, object: look.cata });
      // a Catacombs helmet that does not swap the head is a model on the 'Bip01 Helmet' bone (see helmModelFor)
      if (slot === 21 && look.cata?.helm) helm = { ...look.cata.helm, headSwap: !!look.cata.headSwap, noArmorHelm: !!look.cata.noArmorHelm };
      // the same helmet on a classic figure: a model on 'Bip01 Helmet' and a head value (helmModelFor, fig3.js classicPartValues)
      if (slot === 21 && look.classicHelm) classicHelm = look.classicHelm;
      // body armour that leaves a slot out (a robe's -1 arms and legs) does so whatever else is worn there
      if (slot === 25) for (const [name, p] of Object.entries(parts)) if (p.cut === -1) cuts[name] = -1;
      // a texture value below 256 is a dye (tints.csv); 0 leaves the skin as it is (game1127 0x47b1e5)
      const dye = texture > 0 && texture < 256 ? table[texture] : null;
      for (const name of wears) {
        if (dye) tints[name] = dye.map((v) => v / 255);
        // a classic figure wears the object's classic skins (server figures.ts classicParts: items/pskins), never the
        // Catacombs ones, whose UV layouts do not fit the classic NIFs
        const c = look.classicParts?.[name];
        if (c?.skin) { classicSkins[name] = c.skin; classicTintMasks[name] = c.tintMask; }
        const p = parts[name];
        if (!p) continue;
        // how the dye colours the item's skin: the client's tint mask selector (server fig3.ts tintSelector)
        if (p.tintMask) tintMasks[name] = p.tintMask;
        // Helmets are never a skin: on a Catacombs figure a model on the 'Bip01 Helmet' bone (`helm`, helmModelFor)
        // or a head cut (fig3.js dressCuts); on a classic one a model (`classicHelm`) and a head value (classicPartValues).
        if (name === 'helm') continue;
        if (p.skin) skins[name] = p.skin;
        if (p.cut) cuts[name] = p.cut;
      }
    }
    const dress = { items: dressed, ...(flags ?? {}) };
    return { skins, cuts, weapons, tints, tintMasks, classicSkins, classicTintMasks, dress, helm, classicHelm, classic, key: JSON.stringify([skins, cuts, tints, tintMasks, classicSkins, dressed.map((d) => [d.slot, d.extension, d.object]), classic, flags]) };
  }

  animSet(id) {
    if (!id) return Promise.resolve(null);
    if (!this.sets.has(id)) this.sets.set(id, json(`figure/animset/${id}`).catch(() => null));
    return this.sets.get(id);
  }

  // Keyframes of a .kfa by bone name; null when it cannot be read.
  clipTracks(file) {
    if (!this.tracks.has(file)) {
      this.tracks.set(file, (async () => {
        await this.ensureBones();
        try {
          const res = await fetch(apiUrl(`figure/anim/${encodeURIComponent(file)}`));
          if (!res.ok) return null;
          return readTracks(parseNif(new Uint8Array(await res.arrayBuffer())), this.boneNames);
        } catch (e) {
          console.warn('figure animation failed', file, e);
          return null;
        }
      })());
    }
    return this.tracks.get(file);
  }

  // The figure's meshes in their bind pose, never posed, for Rigs to copy. `equipment` (see equipmentFor)
  // dresses it in what a character wears.
  template(figure, cut = 0, equipment = null) {
    const key = `${figure.model}:${figure.fig3 ? 'cata' : 'classic'}:${cut}:${equipment?.key ?? ''}`;
    if (!this.templates.has(key)) {
      this.templates.set(key, (async () => {
        await this.ensureBones();
        // a classic figure picks its nodes by part value (fig3.js classicPartValues from `classic` and the dress flags)
        return this.loader.load(figure, { animate: false, cut, skins: equipment?.skins, classic: equipment?.classic, tints: equipment?.tints, tintMasks: equipment?.tintMasks, classicSkins: equipment?.classicSkins, classicTintMasks: equipment?.classicTintMasks, dress: equipment?.dress });
      })());
    }
    return this.templates.get(key);
  }

  itemTexture(name) {
    const key = name.toLowerCase();
    if (!this.itemTextures.has(key)) {
      this.itemTextures.set(key, (async () => {
        const url = apiUrl(`item/texture/${encodeURIComponent(name)}`);
        const res = await fetch(url);
        if (!res.ok) return null;
        try { return await decodeTexture(await res.arrayBuffer(), res.headers.get('X-Texture-Format'), () => fetch(url).then((r) => (r.ok ? r.arrayBuffer() : null))); } catch { return null; }
      })());
    }
    return this.itemTextures.get(key);
  }

  // The pattern and symbol textures of an emblem value, or null for none.
  emblem(value) {
    const e = decodeEmblem(value);
    if (!e) return Promise.resolve(null);
    this.emblems ??= new Map();
    if (!this.emblems.has(value)) {
      this.emblems.set(value, (async () => {
        this.emblemColours ??= json('emblem/colours').catch(() => null);
        const colours = await this.emblemColours;
        const dark = colours?.dark?.[e.dark] ?? [128, 128, 128], light = colours?.light?.[e.light] ?? [128, 128, 128];
        const data = new Uint8Array(8 * 4);
        EMBLEM_PATTERNS[e.pattern].forEach((cell, i) => { data.set(cell ? light : dark, i * 4); data[i * 4 + 3] = 255; });
        const pattern = new THREE.DataTexture(data, 2, 4);
        pattern.needsUpdate = true;
        let insignia = null;
        if (e.logo) {
          const res = await fetch(apiUrl(`emblem/insignia/${e.logo}`));
          if (res.ok) {
            insignia = await decodeTexture(await res.arrayBuffer(), res.headers.get('X-Texture-Format')).catch(() => null);
            if (insignia) { insignia.wrapS = insignia.wrapT = THREE.ClampToEdgeWrapping; insignia.colorSpace = THREE.NoColorSpace; }
          }
        }
        return { pattern, insignia };
      })());
    }
    return this.emblems.get(value);
  }

  // A weapon or shield model by objects.csv id: { parts, hand, stance, name } or null.
  weapon(objectId) {
    if (!this.weapons.has(objectId)) {
      this.weapons.set(objectId, (async () => {
        try {
          const info = await json(`object/${objectId}`);
          return await this.itemModel(info);
        } catch (e) {
          console.warn('weapon model failed', objectId, e);
          return null;
        }
      })());
    }
    return this.weapons.get(objectId);
  }

  // A world object's model (ObjectCreate / MovingObjectCreate, remote.js): as weapon(), but also a model that draws
  // nothing (2656 'Campfire' is the empty wardnode.nif: its look is its objects.csv effect set, world-objects.js), with
  // `nodes` (lower-case node name -> model-space matrix, for the effects' attach nodes) and `nodeOrder` (node names
  // depth first, for the emblem node). A 'Use Emblem' object's col 22 is its emblem's detail row, not a repaint
  // (0x417429 -> 0x481ba8 rather than 0x481c15).
  worldObject(objectId) {
    const key = `object:${objectId}`;
    if (!this.weapons.has(key)) {
      this.weapons.set(key, (async () => {
        try {
          const info = await json(`object/${objectId}`);
          return await this.itemModel(info.useEmblem && info.emblemDetail ? { ...info, texture: undefined } : info, { nodes: true });
        } catch (e) {
          console.warn('object model failed', objectId, e);
          return null;
        }
      })());
    }
    return this.weapons.get(key);
  }

  // An items/<nif> model: { ...info, parts, mounts } or null. `info.texture` (an 'Apply Texture' skin, objects.csv
  // col 22, or a helmet's skin) replaces the model's own base texture. `opts.nodes`: keep a model without shapes and
  // add its `nodes` / `nodeOrder` (worldObject).
  async itemModel(info, opts = {}) {
    const res = await fetch(apiUrl(`item/nif/${encodeURIComponent(info.nif)}`));
    if (!res.ok) return null;
    const nif = parseNif(new Uint8Array(await res.arrayBuffer()));
    const { parts } = buildParts(nif, (n) => this.itemTexture(info.texture || n));
    // objects.csv cols 49-51: gloss / bump maps and an environment map (server texture-passes.ts, engine/texture-passes.js)
    if (info.passes) await Promise.all([...new Set(parts.map((p) => p.material))].map((m) => applyTexturePasses(m, info.passes, (n) => this.itemTexture(n), { item: true })));
    // the mount nodes: where the item sits on the bone it hangs from (see weaponPlace)
    const mounts = {};
    for (const b of nif.blocks) {
      const name = (b.name || '').trim();
      if (b.rotation && /^(HELD2?|BELT|BACK)$/.test(name) && !mounts[name]) mounts[name] = localMatrix({ ...b, scale: 1 });
    }
    // a vehicle's seats: the model-space matrices of its "saddleNN" / "siegepoint_NN" nodes (game1127 0x471283; mount.js)
    const hooks = vehicleHooks(nif);
    // the swing trail's TRAILBASE / TRAILTIP nodes (game1127 0x46dae6 / 0x46df32; swingtrail.js)
    const trail = trailNodes(nif);
    if (opts.nodes) {
      const get = (ref) => (ref === INVALID_REF || ref == null ? null : nif.blocks[ref] ?? null);
      const worlds = nodeWorlds(nif.blocks, nif.roots, get);
      const nodes = new Map(), nodeOrder = [];
      const walk = (ref) => {
        const o = get(ref);
        if (!o?.rotation) return;
        nodeOrder.push(o.name ?? '');
        const name = String(o.name ?? '').toLowerCase();
        if (!nodes.has(name)) nodes.set(name, worlds.get(o.index));
        for (const c of o.children ?? []) walk(c);
      };
      for (const r of nif.roots) walk(r);
      return { ...info, parts, mounts, nodes, nodeOrder, ...(hooks ? { hooks } : {}), ...(trail ? { trail } : {}) };
    }
    return parts.length ? { ...info, parts, mounts, ...(hooks ? { hooks } : {}), ...(trail ? { trail } : {}) } : null;
  }

  // A helmet model (helmModelFor) by items NIF file and skin, or null.
  helmet(nif, skin) {
    const key = `helm:${nif}:${skin ?? ''}`;
    if (!this.weapons.has(key)) this.weapons.set(key, this.itemModel({ nif, texture: skin }).catch((e) => { console.warn('helmet model failed', nif, e); return null; }));
    return this.weapons.get(key);
  }

  async createRig(figure, { cut = 0, equipment = null, extraNodes = WEAPON_BONES } = {}) {
    const template = await this.template(figure, cut, equipment);
    // the figure drawn: a Catacombs figure that could not be built falls back to its classic NIF and clips
    figure = template.figure ?? figure;
    const set = await this.animSet(figure.animSet);
    // Idle first: it gives the animator its first tracks (and a pose to stand in).
    const idleId = set?.clips?.Idle;
    const idleTracks = idleId ? await this.clipTracks(set.anims[idleId].file) : null;
    return new Rig(this, figure, set, template, idleTracks, extraNodes);
  }
}

export class Rig {
  constructor(lib, figure, set, template, idleTracks, extraNodes) {
    this.lib = lib;
    this.figure = figure;
    this.set = set;
    this.group = new THREE.Group();
    this.group.matrixAutoUpdate = false;
    this.meshes = [];
    this.attachments = [];
    this._swimming = false;
    this._mounted = false; // a rider on their own horse: clips take their 'Horse Alt' (mount.js altClip)
    this.sock = false; // a horse under a rider with barding above 18: clips take their 'Horse Sock Alt'
    this.resetBlend = false; // game1127 [anim+0x31]: the next clip starts without a crossfade
    this.current = null;
    this.clock = 0;
    this.want = null; // clip being loaded
    this.disposed = false;

    // Each unique source part gets its own copy of the geometry (an overlay such as a face
    // shares its head's vertices, as in the viewer). Skinned on the GPU (figureanim.js `gpu`) the vertices stay in
    // the bind pose, so every Rig of a template shares one copy (GPU_GEOMETRY) and only its bone palette is its own.
    this.gpu = gpuSkinning.on && !!idleTracks;
    this.sharedGeometry = this.gpu;
    const copies = new Map();
    const copyOf = (part) => {
      if (!copies.has(part)) {
        let g = this.gpu ? GPU_GEOMETRY.get(part) : null;
        if (!g) {
          g = part.geometry.clone();
          g.computeBoundingBox();
          g.computeBoundingSphere();
          if (this.gpu) GPU_GEOMETRY.set(part, g);
        }
        copies.set(part, { block: part.block, geometry: g, name: part.name });
      }
      return copies.get(part);
    };
    this.parts = [...template.selected].map((p) => copyOf(p));
    const idleClip = set?.anims?.[set?.clips?.Idle];
    this.animator = idleTracks
      ? createAnimator(template.nif, [...copies.values()], idleTracks, { extraNodes, loop: idleClip?.loop ?? true, noStrip: !!idleClip?.noStrip, gpu: this.gpu })
      : null;
    if (!this.animator) this.gpu = false;
    template.parts.forEach((entry, i) => {
      const copy = copyOf(template.selected[i]);
      const mesh = new THREE.Mesh(copy.geometry, entry.material);
      mesh.name = entry.name;
      mesh.frustumCulled = false;
      if (entry.material.transparent && entry.material.depthWrite === false) mesh.renderOrder = 1; // face overlays
      if (!this.animator) { mesh.matrixAutoUpdate = false; mesh.matrix.copy(entry.matrix); }
      // the renderer skins it with the figure's palette (engine/renderer.js)
      else if (this.gpu) mesh.userData.gpuSkin = this.animator.gpu;
      this.group.add(mesh);
      this.meshes.push(mesh);
    });
    this.copies = [...copies.values()];
    this.template = template;
    if (this.animator) this.animator.update(0);
  }

  // An emote's facial expression (game1127 EmoteAnimation 0x413949: emote 0x2f Smile -> [obj+0x11c] = 0, 0x30 Angry -> 8, back
  // to 4 after 4 s, 0x430c..): the head and hair morph targets are laid again with the expression pair (channels
  // 10 / 9) and without the mood (game/fig3.js faceMorphChannels; 0x426d6a -> 0x473244). Only parts with morph
  // targets (mobs.js `morphOf`) change; the template's (shared, instanced) geometry is left alone and a GPU-skinned Rig
  // draws its own copy of the position buffer until the expression is 4 again. A CPU-skinned Rig (?cpuskin, or
  // no animator) owns its geometry copies: their bind-pose vertices are swapped in (figureanim.js setBasePositions;
  // the template's baked vertices put back at 4).
  setExpression(x = 4) {
    if ((this._expression ?? 4) === x || this.disposed) return;
    this._expression = x;
    if (!this.gpu) { this._setExpressionCpu(x); return; }
    const own = (this._ownGeometry ??= new Map());
    const swapped = new Map();
    this.template.parts.forEach((entry, i) => {
      const part = this.template.selected[i];
      const m = part?.morphOf;
      if (!m) return;
      const shared = GPU_GEOMETRY.get(part);
      if (!shared) return;
      let g = swapped.get(part);
      if (g === undefined) {
        own.get(part)?.dispose();
        own.delete(part);
        g = shared;
        if (x !== 4) {
          g = new THREE.BufferGeometry();
          for (const [name, attr] of Object.entries(shared.attributes)) g.setAttribute(name, attr);
          g.setIndex(shared.index);
          g.userData = { ...shared.userData };
          g.boundingBox = shared.boundingBox;
          g.boundingSphere = shared.boundingSphere;
          g.setAttribute('position', new THREE.BufferAttribute(morphVertices(m.base, m.morphs, m.weights(m.channelsFor(x))), 3));
          own.set(part, g);
        }
        swapped.set(part, g);
      }
      this.meshes[i].geometry = g;
    });
  }

  _setExpressionCpu(x) {
    const done = new Set();
    this.template.parts.forEach((entry, i) => {
      const part = this.template.selected[i];
      const m = part?.morphOf;
      if (!m || done.has(part)) return;
      done.add(part);
      const copy = this.parts[this.template.selected.indexOf(part)];
      if (!copy) return;
      const v = x === 4 ? part.geometry.attributes.position.array : morphVertices(m.base, m.morphs, m.weights(m.channelsFor(x)));
      if (this.animator?.setBasePositions(copy, v)) return;
      const pos = copy.geometry.attributes.position;
      pos.array.set(v);
      pos.needsUpdate = true;
    });
  }

  get animated() { return !!this.animator; }

  // In the water: clips play in their swimming form (clipOf). Going in or out restarts the clip playing without a
  // crossfade (0x42d398: the state changed -> [anim+0x31] = 1 and 0x42c2fb plays the creature's clip again).
  get swimming() { return this._swimming; }
  set swimming(v) {
    v = !!v;
    if (v === this._swimming) return;
    this._swimming = v;
    const cur = this.current;
    this.resetBlend = true;
    if (cur) this.play(cur.key, { loop: cur.loopOpt, speed: cur.speed, restart: true });
  }

  // On their own horse (game1127 [rider+0x1821] -> controller +0x2c): clips play in their 'Horse Alt' form; getting on
  // or off restarts the clip without a crossfade as the swimming change does (0x42d398).
  get mounted() { return this._mounted; }
  set mounted(v) {
    v = !!v;
    if (v === this._mounted) return;
    this._mounted = v;
    const cur = this.current;
    this.resetBlend = true;
    if (cur) this.play(cur.key, { loop: cur.loopOpt, speed: cur.speed, restart: true });
  }

  hasClip(key) { return !!this.clipId(key); }

  // "#n" is anims.csv heading index n, as a spell names its cast animations (castanim.js indexClip, game1127 0x42c507);
  // "c#n" canims.csv heading index n, as CombatAnimation 0xBC names swings, parries and flinches (combatClip).
  clipId(key) {
    if (!this.set) return 0;
    if (key[0] === '#') return indexClip(this.set, Number(key.slice(1)));
    if (key.startsWith('c#')) return combatClip(this.set, Number(key.slice(2)));
    return key.startsWith('c/') ? this.set.combat[key.slice(2)] ?? 0 : this.set.clips[key] ?? 0;
  }

  // The clip for `key` ("Walk", "Idle", "c/Att Med"...), in its swimming form while swimming, its 'Horse Alt' on a
  // horse and its 'Horse Sock Alt' for a barded horse (0x499177, mount.js altClip).
  clipOf(key) {
    const id = this.clipId(key);
    if (!id) return null;
    return this.set.anims[altClip(this.set, id, { swimming: this._swimming, mounted: this._mounted, sock: this.sock })] ?? this.set.anims[id];
  }

  // Whether `key` plays its swimming alternate now (0x499177 bVar3).
  swimAlt(key) {
    const clip = this.set?.anims[this.clipId(key)];
    return !!(this._swimming && clip?.swim && this.set.anims[clip.swim]);
  }

  // Fetches the clips so playing them later does not wait.
  preload(keys) {
    return Promise.all(keys.map((k) => { const c = this.clipOf(k); return c ? this.lib.clipTracks(c.file) : null; }));
  }

  // Starts a clip. `loop` overrides the clip's own; `speed` scales playback (walking pace);
  // `from` seeks in seconds (already-dead creatures). Playing the running clip again keeps its
  // phase, so a caller can call this every frame. Returns false when the figure lacks the clip.
  play(key, { loop, speed = 1, from = 0, restart = false } = {}) {
    if (!this.animator) return false;
    const clip = this.clipOf(key);
    if (!clip) return false;
    const cur = this.current;
    if (cur && cur.file === clip.file && !restart) {
      cur.speed = speed;
      return true;
    }
    const next = { key, file: clip.file, clip, loop: loop ?? clip.loop, loopOpt: loop, speed, t: from, tracks: null, done: false, idle: false };
    this.current = next;
    // game1127 crossfades into every clip it starts (0x499177): over the new clip's Blend Time, unless the clip it
    // leaves is No Blend Out (but not into a swimming alternate), nothing played before or the swimming state just
    // changed (castanim.js clipBlend)
    const fade = clipBlend(cur?.tracks ? cur.clip : null, clip, { swimAlt: this.swimAlt(key), reset: this.resetBlend });
    this.resetBlend = false;
    const cached = this.lib.tracks.get(clip.file);
    const apply = (tracks) => {
      if (!tracks || this.disposed || this.current !== next) return;
      next.tracks = tracks;
      this.animator.setTracks(tracks, { rate: 1, loop: next.loop, noStrip: !!clip.noStrip, blend: fade });
    };
    // Cached and settled promises still resolve on a microtask, so the pose changes next frame.
    (cached ?? this.lib.clipTracks(clip.file)).then(apply);
    return true;
  }

  // Stands the figure in its idle (`key`, 'Idle' unless another stance), cycling through the idle variants as
  // game1127 does (0x42c915, castanim.js nextIdle): coming from another clip plays `key` from its start; each time
  // the idle clip finishes a cycle the next one (the plain idle again or Idle1-3) starts through the crossfade.
  // Callers call it every frame in place of play(key). Returns false when the figure lacks the clip.
  // `statue` (NPCCreate level byte 0x80 -> [obj+0x1752], DOL eFlags.STATUE): 0x42c915 with movement kind 9 plays the
  // idle from another kind and then advances it 3000 ms at once (param_7 = 3000 -> 0x42c289 -> 0x4990c3(3.0) /
  // 0x499983), and in idle after that advances it 0 ms each frame (param_7 = 0): the figure stands frozen 3 s into
  // its idle, crossfade done, with no variants.
  playIdle(key = 'Idle', { variants = true, statue = false } = {}) {
    const cur = this.current;
    // already idle: the flag changing by ObjectUpdate (byte 0x15 & 3, 0x415c4e) only changes the step per frame - set
    // freezes the pose where it is (param_7 = 0, no 3 s step), cleared runs the idle on from there
    if (cur?.idle && cur.idleKey === key && statue) { if (!cur.statue) { cur.statue = true; cur.statueStep = 0; } return true; }
    if (cur?.idle && cur.idleKey === key && cur.statue) cur.statue = false;
    if (cur?.idle && cur.idleKey === key) {
      if (!cur.wrapped) return true;
      const anim = nextIdle(idleShared, undefined, { variants });
      if (!this.play(anim === IDLE ? key : animKey(anim), { restart: true })) this.play(key, { restart: true });
    } else {
      idleShared.playing = 0; // 0x42c915: into idle from another movement kind
      if (!this.play(key)) return false;
    }
    const now = this.current;
    if (now) { now.idle = true; now.idleKey = key; if (statue) { now.statue = true; now.statueStep = STATUE_STEP; } }
    return true;
  }

  // Whether the current one-shot clip has reached its end.
  get finished() { return !!this.current?.done; }

  // The current clip's length in seconds of play (at speed 1).
  get duration() { return this.animator?.duration ?? 0; }

  update(dt) {
    const cur = this.current;
    if (this.animator && cur?.tracks && cur.statue) {
      // a statue's idle: one 3 s step (clip time and crossfade), then frozen (playIdle)
      const step = cur.statueStep;
      cur.statueStep = 0;
      cur.t += step * cur.clip.rate * cur.speed;
      this.animator.update(cur.t, undefined, step);
    } else if (this.animator && cur?.tracks) {
      const before = cur.t;
      cur.t += dt * cur.clip.rate * cur.speed;
      if (cur.idle && idleWrapped(before, cur.t, cur.clip)) cur.wrapped = true;
      const duration = this.animator.duration;
      // a negative pace (walking backwards on land, castanim.js movementRate) runs the clip backwards: 0x4990c3 adds
      // the clip's length to a time below 0
      if (cur.t < 0 && duration > 0) cur.t += duration;
      if (!cur.loop && duration > 0 && cur.t >= duration) { cur.t = duration; cur.done = true; }
      this.animator.update(cur.t, undefined, dt);
    }
    for (const a of this.attachments) {
      const node = this.animator?.nodeWorld(a.node);
      if (node && !a.hidden) { a.object.matrix.copy(node); a.object.visible = true; } else a.object.visible = false;
    }
  }

  // Draws `object` on a bone (a hand's "Bip01 R Held"), following it as the figure moves.
  attach(object, node) {
    object.matrixAutoUpdate = false;
    this.group.add(object);
    this.attachments.push({ object, node });
  }

  // Hangs an equipped weapon (lib.weapon) of inventory `slot` (10 right hand, 11 left, 12 two-handed, 13 ranged) where
  // the client draws it: in hand, on the belt or back, or not at all (weaponPlace). setDrawn and setActiveWeapons
  // move it. `active` is { right, left }, the creature's active weapon slots (activeWeaponSlots).
  attachWeapon(weapon, slot, active = this.activeWeapons) {
    const object = weaponObject(weapon);
    this.attach(object, null);
    const a = this.attachments[this.attachments.length - 1];
    a.weapon = { weapon, slot };
    if (active) this.activeWeapons = active;
    placeWeapon(a, !!this.drawn, this.activeWeapons, this.figure);
    return object;
  }

  // Hangs a helmet model (lib.helmet) on 'Bip01 Helmet' through its HELD node at `scale` (game1127 0x4222b8 ->
  // 0x472ac6(rig, 4, model, ..., "Bip01 Helmet", ..., scale, "HELD")), dyed with `tint` ([r, g, b] 0..1, the item's
  // colour, 0x422371 -> 0x481c31) through the skin's `tintMask` selector. Returns the object (for detach).
  attachHelm(model, scale = 1, tint = null, tintMask = null) {
    const object = weaponObject(model);
    if (tint) {
      object.traverse((o) => {
        if (!o.isMesh) return;
        o.material = o.material.clone(); // the model's materials are shared by every wearer
        o.material.userData = { ...o.material.userData, engineTint: tint, engineTintMask: tintMask };
      });
    }
    this.attach(object, 'Bip01 Helmet');
    const m = object.children[0].matrix;
    m.copy(model.mounts?.HELD ?? new THREE.Matrix4());
    if (scale !== 1) m.multiply(new THREE.Matrix4().makeScale(scale, scale, scale));
    return object;
  }

  // Weapons drawn (fighting) or put away; game1127 keeps this per creature (+0x1790): for an NPC a non-zero target
  // in ObjectUpdate 0xA1, for another player bit 0x80 of the health byte in 0xA9 / 0xBA, for ourselves the
  // AttackMode packet 0x74 (0x411b81, 0x422d58). Each change places the weapons again (0x4224e5).
  setDrawn(drawn) {
    drawn = !!drawn;
    if (drawn === !!this.drawn) return;
    this.drawn = drawn;
    for (const a of this.attachments) if (a.weapon) placeWeapon(a, drawn, this.activeWeapons, this.figure);
  }

  // The active right- and left-hand weapon slots ([obj+0x187e] / [obj+0x1788]), see activeWeaponSlots.
  setActiveWeapons(active) {
    this.activeWeapons = active;
    for (const a of this.attachments) if (a.weapon) placeWeapon(a, !!this.drawn, active, this.figure);
  }

  // The scene positions of the swing trail nodes of the weapon in the right hand (game1127 0x46df32 looks under
  // 'Bip01 R Hand': the weapon hung on 'Bip01 R Held' through its mount), or null when it has none. The rig's
  // matrixWorld must be current.
  trailPoints() {
    for (const a of this.attachments) {
      const trail = a.weapon?.weapon?.trail;
      if (!trail || a.hidden || a.node !== 'Bip01 R Held' || !a.object.visible) continue;
      const m = new THREE.Matrix4().copy(this.group.matrixWorld).multiply(a.object.matrix).multiply(a.object.children[0].matrix);
      return { base: trail.base.clone().applyMatrix4(m), tip: trail.tip.clone().applyMatrix4(m) };
    }
    return null;
  }

  detach(object) {
    this.group.remove(object);
    this.attachments = this.attachments.filter((a) => a.object !== object);
  }

  // Places the figure: `matrix` is a DAoC-space matrix (see figureMatrix), drawn with P.
  setMatrix(matrix) {
    this.group.matrix.copy(P).multiply(matrix);
    this.group.matrixWorldNeedsUpdate = true;
  }

  dispose() {
    this.disposed = true;
    this.group.parent?.remove(this.group);
    // (GPU-skinned Rigs share their template's geometry)
    if (!this.sharedGeometry) for (const c of this.copies) c.geometry.dispose();
    for (const g of this._ownGeometry?.values() ?? []) g.dispose();
  }
}

// A template part -> the bind-pose geometry its GPU-skinned Rigs share (Rig constructor)
const GPU_GEOMETRY = new WeakMap();

// A weapon model as an Object3D ready to attach; parts keep their own matrices. The bone's transform goes on the
// returned group, the mount (weaponPlace) on its one child, which holds the parts.
export function weaponObject(weapon) {
  const g = new THREE.Group();
  const mount = new THREE.Group();
  mount.matrixAutoUpdate = false;
  g.add(mount);
  for (const part of weapon.parts) {
    const mesh = new THREE.Mesh(part.geometry, part.material);
    mesh.matrixAutoUpdate = false;
    mesh.matrix.copy(part.matrix);
    mesh.frustumCulled = false;
    mount.add(mesh);
  }
  return g;
}

// The bones held and worn items hang from, posed by every Rig.
// "saddle" is where a rider sits on a horse or creature steed (game1127 0x47105f / 0x497f64, mount.js).
const WEAPON_BONES = ['Bip01 R Held', 'Bip01 L Held', 'Bip01 R Shield', 'Bip01 L Shield', 'Bip01 R Back', 'Bip01 L Back', 'Bip01 R Belt', 'Bip01 L Belt', 'Bip01 Helmet', 'saddle'];

// The seat nodes of a vehicle model (Boat_*_F.nif: saddle01.., siegepoint_01..) by lower-case name, in model space;
// null when it has none.
// A weapon's swing trail nodes: the model-space positions of its 'TRAILBASE' and 'TRAILTIP' nodes (game1127 0x46dae6
// finds both under the figure's 'Bip01 R Hand'; a weapon without them draws no trail), or null.
function trailNodes(nif) {
  const find = (name) => nif.blocks.find((b) => (b.name || '').trim().toUpperCase() === name);
  const base = find('TRAILBASE'), tip = find('TRAILTIP');
  if (!base || !tip) return null;
  const get = (ref) => (ref == null || ref === INVALID_REF ? null : nif.blocks[ref] || null);
  const parents = new Set();
  for (const b of nif.blocks) for (const c of b.children || []) if (c !== INVALID_REF) parents.add(c);
  const roots = nif.roots?.length ? nif.roots : nif.blocks.filter((b) => b.children && !parents.has(b.index)).map((b) => b.index);
  const worlds = nodeWorlds(nif.blocks, roots, get);
  const at = (b) => { const w = worlds.get(b.index); return w ? new THREE.Vector3().setFromMatrixPosition(w) : null; };
  const b = at(base), t = at(tip);
  return b && t ? { base: b, tip: t } : null;
}

function vehicleHooks(nif) {
  const named = nif.blocks.filter((b) => /^(saddle\d\d|siegepoint_\d\d)$/i.test((b.name || '').trim()));
  if (!named.length) return null;
  const get = (ref) => (ref == null || ref === INVALID_REF ? null : nif.blocks[ref] || null);
  const parents = new Set();
  for (const b of nif.blocks) for (const c of b.children || []) if (c !== INVALID_REF) parents.add(c);
  const roots = nif.roots?.length ? nif.roots : nif.blocks.filter((b) => b.children && !parents.has(b.index)).map((b) => b.index);
  const worlds = nodeWorlds(nif.blocks, roots, get);
  const out = {};
  for (const b of named) { const w = worlds.get(b.index); if (w) out[b.name.trim().toLowerCase()] = w; }
  return out;
}

// The helmet model a Catacombs figure wears (game1127 0x422232-0x422353, after the cloak in the object equip routine
// 0x421f51): none while the helmet is hidden (+0xdb4), for a "Cat No Helm" figure unless the object ignores it
// (monsters col 87 / objects col 97), or when the helmet swaps the head (objects col 96: a fig3 head cut instead,
// fig3.js dressCuts; a figure that keeps its head under one shows nothing). Otherwise the object's Catacombs helm
// model of the figure's "Cata Helm Choice" (monsters col 77; 0 = the object's own NIF), scaled by monsters col 95 %
// (0 = 1), painted with the object's helm skin and dyed with the item's colour (0x422371 passes the colour argument
// to 0x481c31 on the 'Bip01 Helmet' subtree as for a cloak: equipmentFor's tints.helm, through the skin's tint mask
// selector). items.csv col 23 'Cata Helm Hair' (+0x8c, getter 0x45da19) / col 24 (+0x90, x 0.01) are not the helm:
// they pick a hair morph target (2-5) and its weight for the hair under it (0x4735bd..0x47365e); morphs are not drawn.
// `equipment` from equipmentFor. Returns { nif, skin, scale, tint, tintMask } or null.
export function helmModelFor(figure, equipment) {
  const helm = equipment?.helm, f3 = figure?.fig3;
  // a raised hood: the equip loops (0x422cb0, doll 0x450c60) skip the helmet slot altogether (fig3.js hoodRaised)
  if (hoodUnder(equipment)) return null;
  if (!f3) return classicHelmModel(figure, equipment);
  if (!helm || equipment.dress?.helmHidden) return null;
  if (f3.noHelm && !helm.noArmorHelm) return null;
  if (helm.headSwap) return null;
  const nif = helm.nifs?.[f3.helmChoice | 0];
  if (!nif) return null;
  return { nif, skin: helm.skin, scale: f3.helmScale > 0 ? f3.helmScale * 0.01 : 1, tint: equipment.tints?.helm ?? null, tintMask: helm.tintMask ?? null };
}

// The helmet model a classic (non-Catacombs) figure wears (game1127 0x421f51 classic branch, 0x422232-0x422353; the
// object side is server fig3.ts classicHelm): only for an object with a classic helm skin (col 12), none while the
// helmet is hidden (+0xdb4), for a figure that wears no equipment (monsters col 28 = 0, 0x421f8c) or a 'No Armor'
// one (col 61 = 1, 0x4222ab), or for a head-swap helmet (objects col 96, 0x42226b). The model is the object's NIF #
// unless the figure's 'Alt Helm' (col 26) is 1-5 and that alternate NIF is set (0x42231d), scaled by 'Helm Scale'
// (col 25 %, 0 = 1; 0x422305), painted with the col 12 skin and dyed like the Catacombs one.
const hoodUnder = (equipment) => !!equipment?.dress
  && (hoodRaised(equipment.dress.items, equipment.dress) || hoodRaised(equipment.classic, equipment.dress));

function classicHelmModel(figure, equipment) {
  const helm = equipment?.classicHelm, wear = figure?.helmWear;
  if (!helm || !wear || equipment.dress?.helmHidden || helm.headSwap) return null;
  if (wear.armour === 0 || wear.noArmor === 1) return null;
  const alt = wear.alt >= 1 && wear.alt <= 5 ? helm.nifs?.[wear.alt] : '';
  const nif = alt || helm.nifs?.[0];
  if (!nif) return null;
  return { nif, skin: helm.skin, scale: wear.scale ? wear.scale * 0.01 : 1, tint: equipment.tints?.helm ?? null, tintMask: helm.tintMask ?? null };
}

// Hangs the helmet `equipment` gives `rig`'s figure (helmModelFor) and returns it, or null.
export async function attachHelmFor(lib, rig, equipment) {
  const helm = helmModelFor(rig.figure, equipment);
  const model = helm && (await lib.helmet(helm.nif, helm.skin));
  return model && !rig.disposed ? rig.attachHelm(model, helm.scale, helm.tint, helm.tintMask) : null;
}
const SHEATHED = [['Bip01 L Belt', 'BELT'], ['Bip01 R Belt', 'BELT'], ['Bip01 L Back', 'BACK'], ['Bip01 R Back', 'BACK']];
const SHIELD_BONES = ['Bip01 R Shield', 'Bip01 L Shield', 'Bip01 R Shield', 'Bip01 L Shield'];

// The active weapon slots of a creature from the visible-slots byte of EquipmentUpdate 0x15 (game1127 0x41b6c5):
// low nibble the right hand ([obj+0x187e]), high nibble the left ([obj+0x1788]), 0-3 = inventory 10-13, 0xF none.
// With `npc`, a hand left empty takes the DLL's NPC default from `slots`: the right hand slot 10, the left 11, else
// both the two-handed slot 12, else both the ranged slot 13. The DLL looks at the weapons the NPC held before the
// packet (game-net activeWeaponByte applies that for a server); the offline game, which has no packets, uses what
// it carries, as DOL's SwitchWeapon would. Returns inventory slots, or null for none.
export function activeWeaponSlots(visibleSlots, slots, npc) {
  let right = visibleSlots & 0x0f, left = (visibleSlots >> 4) & 0x0f;
  if (right === 0x0f) right = 0xff;
  if (left === 0x0f) left = 0xff;
  if (npc) {
    const has = (s) => slots.includes(10 + s);
    if (right === 0xff && has(0)) right = 0;
    if (left === 0xff && has(1)) left = 1;
    if (right === 0xff && left === 0xff && has(2)) right = left = 2;
    if (right === 0xff && left === 0xff && has(3)) right = left = 3;
  }
  return { right: right <= 3 ? 10 + right : null, left: left <= 3 ? 10 + left : null };
}

// The combat stance (objects.csv col 19, [0x106a7f0 + 0x20 + id x 0xc4]) of a creature's active weapon as 0x42cff0
// reads it for the attack-mode idle: the item in the active right slot ([obj+0x187e]), or the active left one
// ([obj+0x1788]) when there is no active right slot; 0 without an item there.
/** @param {{ activeWeapons?: { right?: number | null, left?: number | null }, attachments?: { weapon?: { slot: number, weapon: { stance?: number } } }[] } | null} rig */
export function weaponStance(rig) {
  const active = rig?.activeWeapons;
  const slot = active?.right ?? active?.left;
  if (slot == null) return 0;
  return rig?.attachments?.find((a) => a.weapon?.slot === slot)?.weapon.weapon.stance ?? 0;
}

// What game1127 calls 0x422630 with for each weapon slot of a creature (0x4224e5): the slot's item model, or the
// figure's monsters.csv override. Col 66 'No Held' draws no weapons at all; col 62 / 63 'ForceHeld' LeftObj /
// RightObj replace the model of the active left / right slot (even an empty one); col 65 'Shape Change Flag' = 1
// leaves the inactive slots empty. `weapons` are { slot, model }; returns the { slot, model } to attach.
export function heldModels(figure, weapons, active) {
  if (figure?.noHeld) return [];
  const out = [];
  for (let slot = 10; slot <= 13; slot++) {
    let model = weapons.find((w) => w.slot === slot)?.model ?? 0;
    if (active?.left === slot && figure?.forceLeft) model = figure.forceLeft;
    if (active?.right === slot && figure?.forceRight) model = figure.forceRight;
    if (active && active.left !== slot && active.right !== slot && figure?.shapeFlag === 1) continue;
    if (model > 0 && model < 5000) out.push({ slot, model });
  }
  return out;
}

// Where game1127 hangs an equipped item (0x422630, per weapon slot 0-3 = inventory 10-13; the attach is 0x472ac6):
//  - an inactive slot (neither the active right nor left one): an 'On Belt' item (objects.csv col 17) goes on the
//    belt or back; any other is attached but culled (0x472e09 -> 0x452aa2 sets the hidden flag): not seen.
//  - an active slot's 'On Belt' item goes on the belt or back too while the creature is not fighting.
//    Belt or back is by slot, on the opposite side: "Bip01 L Belt" for the right hand, "R Belt" for the left,
//    "L Back"/"R Back" for two-handed and ranged, through the item's BELT or BACK node, at 0.9 scale. Brother
//    Lawrence's bishop's mace (slot 10, active by the NPC default) hangs head up at his left hip.
//  - otherwise it is in hand through its HELD node (HELD2, when it has one, in the left hand): a shield on
//    "Bip01 R/L Shield" by slot, an item made for the left hand (col 20 = 1) in "Bip01 L Held", the active right
//    slot in "R Held" except a two-handed item (col 20 = 2) carried while not fighting, which rests in "L Held",
//    and the active left slot in "L Held".
// Scale: on a bone whose name has "Shield", the figure's monsters.csv col 46 'Shield Scale' % when set; on any other
// the figure's col 23 'Obj Scale' % when set, then the item's objects.csv col 94 'Post Scale' % when set.
// The bone takes a node as child whose local rotation and translation are copied from that mount node, then the
// item's "item" subtree under it: world = bone x mount x scale x item.
// `active` defaults to the slot being the active one of its hand (both hands for two-handed and ranged).
/** @param {{ right?: number | null, left?: number | null } | null} [active] @param {{ weaponScale?: number, shieldScale?: number } | null} [figure] */
export function weaponPlace(weapon, slot, drawn = false, active = null, figure = null) {
  const s = Math.min(Math.max(slot - 10, 0), 3);
  slot = 10 + s;
  active ??= { right: s === 1 ? null : slot, left: s === 0 ? null : slot };
  const isRight = active.right === slot, isLeft = active.left === slot;
  if (!isRight && !isLeft && !weapon.belt) return { node: SHEATHED[s][0], mount: SHEATHED[s][1], scale: 0.9, hidden: true };
  let node, mount = 'HELD', base = 1;
  if (weapon.belt && (!(isRight || isLeft) || !drawn)) [node, mount, base] = [...SHEATHED[s], 0.9];
  else if (weapon.shield) node = SHIELD_BONES[s];
  else if (weapon.hand === 1) node = 'Bip01 L Held';
  else if (isRight) node = weapon.hand === 2 && !drawn ? 'Bip01 L Held' : 'Bip01 R Held';
  else node = 'Bip01 L Held';
  const left = node === 'Bip01 L Held' || node === 'Bip01 L Shield';
  if (mount === 'HELD' && left && weapon.mounts?.HELD2) mount = 'HELD2';
  let scale = base;
  if (node.includes('Shield')) { if (figure?.shieldScale > 0) scale *= figure.shieldScale / 100; }
  else {
    if (figure?.weaponScale > 0) scale *= figure.weaponScale / 100;
    if (weapon.postScale > 0) scale *= weapon.postScale / 100;
  }
  return { node, mount, scale: Math.round(scale * 1e6) / 1e6 };
}

function placeWeapon(a, drawn, active, figure) {
  const { weapon, slot } = a.weapon;
  const place = weaponPlace(weapon, slot, drawn, active, figure);
  a.node = place.node;
  a.hidden = !!place.hidden;
  const m = a.object.children[0].matrix;
  m.copy(weapon.mounts?.[place.mount] ?? new THREE.Matrix4());
  if (place.scale !== 1) m.multiply(new THREE.Matrix4().makeScale(place.scale, place.scale, place.scale));
  a.object.children[0].matrixWorldNeedsUpdate = true;
}
