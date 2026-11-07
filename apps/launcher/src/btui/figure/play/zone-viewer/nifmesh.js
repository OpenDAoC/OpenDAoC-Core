// Turns a parsed NIF into flat render parts: { geometry, material, matrix } in model space.
// DAoC models carry invisible helper subtrees beside the visible ones ("collidee",
// "climb001", "bounding", "attachpoints", "... (footprint)"); those are skipped by name.
// Containers such as "collisionswitch" or "dungswitch" also hold the visible model, so
// only the helper roots are matched.
// LOD nodes: `parts` holds their nearest level (collision, bounds, the zone viewer); `lodParts` (null when the model
// has no NiLODNode) holds every level, each part tagged with the LOD nodes above it (part.lod = [{ spec, level }]),
// for the client's per-frame selection in lod.js. Switch nodes show their active child.
import * as THREE from '../engine/three.js';
import { INVALID_REF } from './nif.js';
import { embeddedTexture } from './nifpixels.js';
import { lodSpec, finishScreenSpecs, selectLevel } from './lod.js';
import { shapeAnimation, trackLightColors } from '../game/nifcontrollers.js';
import { nodeMotion, PartMotion } from '../game/fixture-motion.js';

// game1127 0x482e6f / 0x482ee4: nodes whose name starts with "climb" or "sclimb" (6 characters, case-insensitive)
// are made collision surfaces (0x48a295) and culled (flags |= 1) unless collision display is on. "sclimb01" in
// the keep wall NIFs (3wall...) is the siege-ladder surface; the '!sclimb_visible_TierN_rrr' nodes are not
// matched (they start with '!').
const HELPER = /^(collide|s?climb|pickee|nopick|shadow|bounding|attachpoint|portal|bv\d|occlud)|footprint/;
const lower = (s) => (s || '').toLowerCase();
const PARTICLE_TYPES = new Set(['NiParticles', 'NiAutoNormalParticles', 'NiRotatingParticles']);

/**
 * The climb tag game1127 0x482ba7 gives a node's subtree by its name: "sclimb..." 2 (a keep wall's siege-ladder face,
 * climbed only with the Climb Walls ability), "climb..." 1 (a ladder: "climb001", "climbs", "climbable001"), else 0.
 * @param {string | undefined} name
 */
export function climbTag(name) {
  const n = lower(name);
  return n.startsWith('sclimb') ? 2 : n.startsWith('climb') ? 1 : 0;
}

/**
 * What a placed model collides with: its collidee trees, else (flagged to collide) its drawn parts; its climb surfaces
 * either way. `collide`: the fixture's collide flag. null when nothing (the caller falls back to the radius cylinder).
 */
export function collisionSource(model, collide) {
  if (model.collision.some((p) => !p.climb)) return model.collision;
  if (collide > 0) return model.collision.length ? [...model.parts, ...model.collision] : model.parts;
  return model.collision.length ? model.collision : null;
}

// DRAW_CCW_OR_BOTH = 0, DRAW_CCW = 1, DRAW_CW = 2, DRAW_BOTH = 3
const sideFor = (mode) => (mode === 3 ? THREE.DoubleSide : mode === 2 ? THREE.BackSide : THREE.FrontSide);

export function buildParts(nif, getTexture, options = {}) {
  // options.skip: optional RegExp matched against lower-cased node names to prune subtrees
  // (the keep builder hides the damaged and siege-climb variants this way).
  const skip = options.skip || null;
  // options.uncull: optional RegExp of lower-cased node names whose hidden flag in the file is ignored (keeps
  // switch !visible_damaged and the climb nodes on and off themselves, see game/keep-data.js nodeShown).
  const uncull = options.uncull || null;
  // options.cityLod: a dungeon piece or city tile (game1127 0x549436): no far extension, and the 'LODnn' nodes'
  // ranges come from the loader (0x549114, cityLodRanges below)
  const cityLod = !!options.cityLod;
  const blocks = nif.blocks;
  const get = (ref) => (ref === INVALID_REF || ref == null ? null : blocks[ref] || null);
  const parents = new Map();
  for (const b of blocks) for (const c of b.children || []) if (c !== INVALID_REF) parents.set(c, b.index);

  const roots = nif.roots.length ? nif.roots : blocks.filter((b) => b.children && !parents.has(b.index)).map((b) => b.index);
  const parts = [];
  const collision = [];
  // "shadowcaster" subtrees (keep pieces: shadowcaster > shadowcaster_undamaged / _damaged / _static): never drawn,
  // but the client renders them into its projected sun shadow (game1127 0x482fab hides them at load, 0x461cd3 keeps
  // them per keep piece, 0x462d88 switches the damaged / undamaged one; see game/projected-shadow.js).
  const shadow = [];
  const materialCache = new Map();

  // options.fixtureRule: the zone fixture material rule (fixtureRuleWalk below, game1127 0x477c83 -> 0x48359d) with this
  // fixexcept.csv flag for the model's path (server store.ts nifs[].fixFlags; 0 = not listed). null/undefined = off.
  // options.fixtureRuleArg: the same rule with 0x48359d's argument given directly (bit 0 keeps the NIF emissive, bit 1
  // the NiVertexColorProperty): dungeons pass their [dungeonfix] flags (0x469c0c), cities 3 (0x4691fb, this client).
  const rule = options.fixtureRule != null || options.fixtureRuleArg != null
    ? fixtureRuleWalk(blocks, nif.roots.length ? nif.roots : blocks.filter((b) => b.children && !parents.has(b.index)).map((b) => b.index), get, options.fixtureRule ?? 0, options.fixtureRuleArg)
    : null;
  const ruleMaterials = new Map();
  const ruleProp = (o, p) => {
    if (!rule) return p;
    if (p.type === 'NiVertexColorProperty' && rule.detach.has(`${o.index}:${p.index}`)) return null;
    if (p.type === 'NiMaterialProperty' && rule.rewrite.has(p.index)) {
      if (!ruleMaterials.has(p.index)) ruleMaterials.set(p.index, fixtureRuleMaterial(p, rule.arg));
      return ruleMaterials.get(p.index);
    }
    return p;
  };

  // The "collidee" trees are what the client collides against; keep them (untextured,
  // never drawn) so player mode can walk on and bump into models the way the game does.
  // `climb`: the surface tag below a "climb..." (1, a ladder) or "sclimb..." (2, a wall that needs Climb Walls) node,
  // game1127 0x482ba7 -> 0x65a340; the movement code reads it back off what it touched (0x46492a, 0x4667a9). A part
  // with a tag carries it as part.climb and geometry.userData.climb (collision.js CollisionWorld.addMesh).
  function visitCollision(ref, parentMatrix, path = [], climb = 0) {
    const o = get(ref);
    if (!o || !o.rotation) return;
    const world = parentMatrix.clone().multiply(localMatrix(o));
    const tag = climbTag(o.name) || climb;
    if (o.shape) {
      const data = get(o.data);
      const geometry = data && buildGeometry(data);
      if (!geometry) return;
      const part = { geometry, matrix: world, path, block: o.index };
      if (tag) { part.climb = tag; geometry.userData.climb = tag; }
      collision.push(part);
      return;
    }
    for (const c of o.children || []) if (c !== INVALID_REF) visitCollision(c, world, [...path, o.name], tag);
  }

  // Shadow caster geometry: every shape below a shadowcaster node, whatever its hidden flags (the client switches them).
  function visitShadow(ref, parentMatrix, path = []) {
    const o = get(ref);
    if (!o || !o.rotation) return;
    const world = parentMatrix.clone().multiply(localMatrix(o));
    if (o.shape) {
      const data = get(o.data);
      const geometry = data && buildGeometry(data);
      if (geometry) shadow.push({ geometry, matrix: world, path: [...path, o.name] });
      return;
    }
    for (const c of o.children || []) if (c !== INVALID_REF) visitShadow(c, world, [...path, o.name]);
  }

  // A dungeon piece's 'Bounding' / a city tile's 'ext00 (footprint)' shapes (cityLod only; hidden, never drawn): the
  // client picks them straight down from a zone light to find the room / tile it belongs to (0x54f3f3 / 0x54a5f6),
  // game/room-lights.js. Triangles in model space, 9 floats each.
  const hull = [];
  function visitHull(ref, parentMatrix) {
    const o = get(ref);
    if (!o || !o.rotation) return;
    const world = parentMatrix.clone().multiply(localMatrix(o));
    if (o.shape) {
      const g = get(o.data) && buildGeometry(get(o.data));
      if (g) hull.push(hullTriangles(g, world));
      return;
    }
    for (const c of o.children || []) if (c !== INVALID_REF) visitHull(c, world);
  }
  const isHull = (name) => name === 'bounding' || name === 'ext00 (footprint)';
  function findHull(ref, parentMatrix) {
    const o = get(ref);
    if (!o || !o.rotation || o.shape) return;
    const world = parentMatrix.clone().multiply(localMatrix(o));
    for (const c of o.children || []) {
      if (c === INVALID_REF) continue;
      if (isHull(lower(get(c)?.name))) visitHull(c, world); else findHull(c, world);
    }
  }

  // `chain`: the LOD levels this subtree sits under ([{ spec, level }]); only the nearest levels feed collision and shadow
  let hasLod = false;
  let lightWorld = null;
  const allParts = [];
  // `bb`: the innermost NiBillboardNode above ({ mode, world }), whose turn to the camera the renderer does per frame
  // `fx`: the NiDynamicEffect lights on the effect lists of this node and those above it (zone fixtures only, nifLights)
  // `steps`: the node transforms from the root ({ fixed, motion }: game/fixture-motion.js), for the parts under a
  // node whose keyframe or visibility controller moves (part.motion)
  let particles = false;
  function visit(ref, parentMatrix, inherited, path = [], chain = [], bb = null, fx = null, steps = [], inDoor = false) {
    const o = get(ref);
    if (!o) return;
    // a NetImmerse particle system (drawn per placement by game/fixture-particles.js from the parsed NIF)
    if (PARTICLE_TYPES.has(o.type) && !(o.flags & 1)) particles = true;
    if (!o.rotation) return;
    const name = lower(o.name);
    const nearest = chain.every((c) => c.level === c.spec.nearest);
    if (name.startsWith('collide')) return nearest ? visitCollision(ref, parentMatrix, path) : undefined;
    // climb surfaces (0x482ba7): collision, never drawn, tagged for the ladder / wall climbing (zone-viewer/player.js)
    if (climbTag(name)) return nearest ? visitCollision(ref, parentMatrix, path) : undefined;
    if (/^!?shadowcaster/.test(name)) return nearest ? visitShadow(ref, parentMatrix, path) : undefined;
    if (cityLod && isHull(name)) return visitHull(ref, parentMatrix);
    if (HELPER.test(name)) return cityLod ? findHull(ref, parentMatrix) : undefined; // a city tile's 'footprints' node holds it
    if (skip && skip.test(name)) return;
    // its keyframe / visibility controllers (Gamebryo runs them on the application clock; a constant one is applied
    // here once): game/fixture-motion.js
    const nm = options.animate === false ? null : nodeMotion(o, get);
    const hidden = nm?.vis ? false : nm?.shown != null ? !nm.shown : !!(o.flags & 1);
    if (hidden && !(uncull && uncull.test(name))) return; // culled / hidden

    const m = nm?.fixed ?? localMatrix(o);
    const world = parentMatrix.clone().multiply(m);
    // a door node's subtree (game/doors.js, 0x46408a: 'door' + a non-zero number, 7+ characters) is Updated at its
    // door's time (0x49721a), not the application clock: its controllers move only when the door does
    const door = inDoor || (name.length >= 7 && name.startsWith('door') && (parseInt(name.slice(4), 10) || 0) !== 0);
    const stepsHere = [...steps, { fixed: m, motion: !door && (nm?.kf || nm?.vis) ? nm : null }];
    const props = { ...inherited };
    for (const pr of o.properties || []) {
      const p = get(pr) && ruleProp(o, get(pr));
      if (p) props[p.type] = p;
    }
    const bbHere = o.billboard ? { mode: o.billboardMode ?? 0, world } : bb;
    const fxHere = rule && o.effects?.length ? [...(fx ?? []), ...o.effects.map(get).filter((e) => e && e.dimmer != null)] : fx;

    if (o.shape) {
      const data = get(o.data);
      const geometry = data && buildGeometry(data);
      if (!geometry) return;
      // under a NiBillboardNode: the part's transform below that node, for the renderer's NiBillboardNode::Display
      // (engine/billboard.js, game1127 0x68bda0): world = billboard(model x node) x inner
      if (bbHere) {
        const inner = bbHere.world.clone().invert().multiply(world);
        geometry.userData.billboard = { mode: bbHere.mode, inner: Float32Array.from(inner.elements), innerInv: Float32Array.from(inner.clone().invert().elements) };
      }
      // a shape whose material or texture stages Gamebryo animates (NiMaterialColor / NiAlpha / NiTextureTransform /
      // NiUVController) or transforms (a NiTextureTransform) gets its own material (game/nifcontrollers.js)
      const anim = options.animate === false ? null : shapeAnimation(o, props, get);
      const key = JSON.stringify(Object.values(props).map((p) => p.index)) + (geometry.hasColors ? (geometry.vcOpaque ? 'c' : 'ca') : '') + (anim ? `|a${o.index}` : '');
      let material = materialCache.get(key);
      if (!material) materialCache.set(key, (material = buildMaterial(props, get, getTexture, geometry.hasColors, geometry.vcOpaque, !!rule)));
      if (anim) anim.attach(material);
      // the model's own lights (zone fixtures), in the part's space for the engine renderer (nifLights below)
      if (fxHere?.length) geometry.userData.nifLights = nifLights(fxHere, world, (lightWorld ??= nodeWorlds(blocks, roots, get)), get);
      const part = { geometry, material, matrix: world, name: o.name, path: [...path, o.name], block: o.index, materialName: props.NiMaterialProperty?.name || '' };
      if (anim) part.anim = anim;
      if (stepsHere.some((st) => st.motion)) part.motion = new PartMotion(stepsHere);
      if (chain.length) part.lod = chain;
      allParts.push(part);
      if (nearest) parts.push(part);
      return;
    }
    if (o.lod) {
      // every level, in the file's child order (the level index is the child index, game1127 0x67e8d0)
      hasLod = true;
      const spec = lodSpec(o, get(o.lodData), world, (c) => c !== INVALID_REF && !!get(c), !cityLod);
      if (cityLod) spec.origin = new THREE.Vector3().setFromMatrixPosition(world);
      (o.children || []).forEach((c, i) => {
        if (c !== INVALID_REF) visit(c, world, props, [...path, o.name], [...chain, { spec, level: i }], bbHere, fxHere, stepsHere, door);
      });
      return;
    }
    let children = (o.children || []).filter((c) => c !== INVALID_REF);
    if (o.switchIndex != null) {
      children = children.slice(Math.max(0, o.switchIndex), Math.max(0, o.switchIndex) + 1);
    }
    for (const c of children) visit(c, world, props, [...path, o.name], chain, bbHere, fxHere, stepsHere, door);
  }

  for (const r of roots) visit(r, new THREE.Matrix4(), {});
  // An NiTextureEffect ENVIRONMENT_MAP on a node's effect list reaches every shape under it (Gamebryo's effect
  // state): the bind stones' CSR*.NIF carry a sphere-mapped one with an embedded palette texture over a black
  // material - the real client draws the red stone red/black facets, white without it (MEASURED 2026-10-14).
  for (const part of allParts) {
    for (let i = parents.get(part.block); i != null; i = parents.get(i)) {
      const e = (blocks[i]?.effects ?? []).map(get).find((x) => x?.type === 'NiTextureEffect' && x.textureType === 2 && !(x.flags & 1));
      if (!e) continue;
      const tex = embeddedTexture(get(e.source), blocks);
      if (tex) part.envTexture = tex;
      break;
    }
  }
  if (hasLod) finishScreenSpecs(allParts);
  if (hasLod && cityLod) applyCityLod(cityLodNodes(blocks, roots, get), allParts);
  return { parts, collision, shadow, lodParts: hasLod ? allParts : null, hull: hull.length ? hull : null, particles };
}

// A geometry's triangles under `matrix` as one flat Float32Array (9 floats a triangle).
function hullTriangles(g, matrix) {
  const p = g.attributes.position, idx = g.index;
  const n = idx ? idx.count : p.count;
  const out = new Float32Array(n * 3), v = new THREE.Vector3();
  for (let i = 0; i < n; i++) {
    v.fromBufferAttribute(p, idx ? idx.getX(i) : i).applyMatrix4(matrix);
    out[i * 3] = v.x; out[i * 3 + 1] = v.y; out[i * 3 + 2] = v.z;
  }
  g.dispose();
  return out;
}

// game1127 0x549114, run by the city tile loader 0x549436 (CITY_TILE, zone type 1) on each tile's root; NOT by the
// dungeon piece loader (fixture templates 0x54bbbd / 0x54c039), which neither runs it nor the far extension 0x4829f3,
// so dungeon pieces keep their NIF ranges (no dungeon piece has an 'LODnn' node; 124 of 5689 have NiLODNodes).
// For n = 1, 2, ... it finds the
// first node (depth first from the root, the root itself first; 0x54ffda) whose name starts with 'LODnn' (5
// characters, any case) and stops at the first n with none. When that node's first child is an NiLODNode:
//   d = the number after '=' in the node's first NiStringExtraData ('distance=1024'; 2048 without one)
//       + |the NiLODNode's world bound centre - its world translation|
//   if the LOD node's first child's name contains 'near': level 0 = [0, d), level 1 = [d, 20000)
//   else: level 1 = [0, d), level 0 = [d, 20000)
// (only levels 0 and 1; NiRangeLODData::GetLODLevel then works as anywhere else, lod.js).
export const CITY_LOD_FAR = 20000, CITY_LOD_DEFAULT = 2048;
export function cityLodNodes(blocks, roots, get) {
  const out = [];
  let worlds = null;
  const find = (ref, prefix) => {
    const o = get(ref);
    if (!o) return null;
    if (lower(o.name).length >= 5 && lower(o.name).startsWith(prefix)) return o;
    for (const c of o.children || []) { const f = c !== INVALID_REF && find(c, prefix); if (f) return f; }
    return null;
  };
  for (let n = 1; n < 100; n++) {
    const prefix = `lod${String(n).padStart(2, '0')}`;
    let node = null;
    for (const r of roots) if ((node = find(r, prefix))) break;
    if (!node) break;
    const lod = get(node.children?.[0]);
    if (!lod?.lod) continue;
    let value = CITY_LOD_DEFAULT;
    for (let e = get(node.extra?.[0]); e; e = get(e.next)) {
      if (e.type !== 'NiStringExtraData') continue;
      const s = e.value ?? '', at = s.indexOf('=');
      const v = at >= 0 ? parseFloat(s.slice(at + 1)) : NaN;
      value = Number.isFinite(v) ? v : 0; // atof
      break;
    }
    const near = lower(get(lod.children?.[0])?.name).includes('near');
    // |world bound centre (+0x28) - world translation (+0x90)| of the NiLODNode after the loader's Update: Gamebryo's
    // bounds, i.e. each shape's NIF data bound (centre, radius x scale) merged up through every child (NiBound::Merge)
    worlds ??= nodeWorlds(blocks, roots, get);
    const b = nifWorldBound(lod.index, get, worlds);
    const t = worlds.get(lod.index);
    const offset = b && t ? b.center.distanceTo(new THREE.Vector3().setFromMatrixPosition(t)) : 0;
    out.push({ index: lod.index, value, near, offset });
  }
  return out;
}

// A node's Gamebryo world bound from the NIF: geometry data centre / radius under the node's world transform, merged
// over the children (hidden ones too; zero-radius bounds are skipped as NiBound::Merge does). Returns THREE.Sphere.
export function nifWorldBound(ref, get, worlds) {
  const o = get(ref);
  if (!o || !o.rotation) return null;
  const w = worlds.get(o.index);
  if (!w) return null;
  if (o.shape) {
    const d = get(o.data);
    if (!d?.center) return null;
    return new THREE.Sphere(new THREE.Vector3(d.center[0], d.center[1], d.center[2]).applyMatrix4(w), (d.radius || 0) * new THREE.Vector3().setFromMatrixColumn(w, 0).length());
  }
  let s = null;
  for (const c of o.children || []) {
    const cb = c !== INVALID_REF ? nifWorldBound(c, get, worlds) : null;
    if (cb && cb.radius > 0) s = s ? mergeSphere(s, cb) : cb;
  }
  return s;
}

// Puts the 0x549114 ranges into the LOD specs of `parts` (the bound offset from cityLodNodes: the NIF's own bounds;
// without it, the drawn parts' bounds merged). Was the drawn parts' three.js spheres before 2026-10-12: up to 2.3 %
// longer (cam14 / cam21 1085 vs 1060).
function applyCityLod(nodes, parts) {
  for (const { index, value, near, offset } of nodes) {
    const under = parts.filter((p) => p.lod?.some((c) => c.spec.id === index));
    const spec = under[0]?.lod.find((c) => c.spec.id === index)?.spec;
    if (!spec?.ranges) continue;
    let off = offset;
    if (off == null) {
      let sphere = null;
      for (const p of under) {
        if (!p.geometry.boundingSphere) p.geometry.computeBoundingSphere();
        const s = p.geometry.boundingSphere.clone().applyMatrix4(p.matrix);
        sphere = sphere ? mergeSphere(sphere, s) : s;
      }
      off = sphere ? sphere.center.distanceTo(spec.origin ?? new THREE.Vector3()) : 0;
    }
    const d = value + off;
    const r = near ? [[0, d], [d, CITY_LOD_FAR]] : [[d, CITY_LOD_FAR], [0, d]];
    while (spec.ranges.length < 2) spec.ranges.push([0, 0]);
    spec.ranges[0] = [r[0][0] * spec.scale, r[0][1] * spec.scale];
    spec.ranges[1] = [r[1][0] * spec.scale, r[1][1] * spec.scale];
    while (spec.present.length < 2) spec.present.push(false);
    spec.nearest = Math.max(0, selectLevel(spec, 0));
  }
}

// NiBound::Merge: the smallest sphere round both.
function mergeSphere(a, b) {
  const d = b.center.clone().sub(a.center), l = d.length();
  if (l + b.radius <= a.radius) return a;
  if (l + a.radius <= b.radius) return b.clone();
  const r = (l + a.radius + b.radius) / 2;
  const c = a.center.clone().add(d.multiplyScalar((r - a.radius) / l));
  return new THREE.Sphere(c, r);
}

export function localMatrix(o) {
  const r = o.rotation, t = o.translation, s = o.scale || 1;
  // The stored row-major rotation applies to column vectors as-is (verified on models with
  // non-trivial node rotations, e.g. npintre1.nif, which only stands upright this way).
  return new THREE.Matrix4().set(
    r[0] * s, r[1] * s, r[2] * s, t[0],
    r[3] * s, r[4] * s, r[5] * s, t[1],
    r[6] * s, r[7] * s, r[8] * s, t[2],
    0, 0, 0, 1,
  );
}

// Every NiAVObject's model-space matrix (block index -> Matrix4), hidden ones included: Gamebryo's Update reaches every
// child, so a light hung under the root gets its world transform whatever its flags.
export function nodeWorlds(blocks, roots, get) {
  const out = new Map();
  const walk = (ref, parent) => {
    const o = get(ref);
    if (!o || !o.rotation || out.has(o.index)) return;
    const w = parent.clone().multiply(localMatrix(o));
    out.set(o.index, w);
    for (const c of o.children || []) if (c !== INVALID_REF) walk(c, w);
  };
  for (const r of roots) walk(r, new THREE.Matrix4());
  return out;
}

export const NIF_LIGHTS_MAX = 4;
/**
 * A zone fixture's own lights (the NiDynamicEffects on the effect lists of its nodes, e.g. the two white 3ds Max
 * '__MAX_Default_Light' NiDirectionalLights on Nblacksmith.nif's Scene Root) as the engine renderer draws them, in the
 * part's space (`partWorld` = the part's model-space matrix). game1127 keeps them: the fixture loader (0x477c83 ->
 * NiStream, AttachChild, Update 0x655f50 / UpdateEffects 0x656090) detaches nothing, so they sit in the effect state of
 * the model's subtree beside the sun, the ambient light and the player's light, and the fixed-function light manager
 * (0x68f0a0) makes a D3D light of every one that is on with dimmer >= 0.01 (0x68ec50: diffuse x dimmer; directional:
 * Direction = the light's world direction +0x110, which 0x6803f0 copies from its world rotation's COLUMN 0, the light
 * travelling along it; point: position and attenuation 1 / (a0 + a1 d + a2 d^2)). NiAmbientLights add their ambient x
 * dimmer to D3DRS_AMBIENT (clamped with the zone's ambient). Spot lights are not ported (none in the zone fixtures).
 * Returns { n, vec (xyz = direction or position, w = 0 directional / 1 point), col, att, amb } or null.
 */
export function nifLights(effects, partWorld, worlds, get = null) {
  const inv = partWorld.clone().invert();
  const vec = new Float32Array(4 * NIF_LIGHTS_MAX), col = new Float32Array(3 * NIF_LIGHTS_MAX), att = new Float32Array(3 * NIF_LIGHTS_MAX);
  const amb = [0, 0, 0];
  let n = 0;
  const anims = [];
  for (const l of new Set(effects)) {
    const dim = l.dimmer ?? 1;
    if (dim < 0.01) continue;
    if (l.type === 'NiAmbientLight') {
      for (let k = 0; k < 3; k++) amb[k] += (l.lightAmbient?.[k] ?? 0) * dim;
      continue;
    }
    if ((l.type !== 'NiDirectionalLight' && l.type !== 'NiPointLight') || n >= NIF_LIGHTS_MAX) continue;
    const w = worlds.get(l.index) ?? localMatrix(l);
    const e = w.elements;
    if (l.type === 'NiDirectionalLight') {
      const d = new THREE.Vector3(e[0], e[1], e[2]).transformDirection(inv);
      vec.set([d.x, d.y, d.z, 0], n * 4);
    } else {
      const p = new THREE.Vector3(e[12], e[13], e[14]).applyMatrix4(inv);
      vec.set([p.x, p.y, p.z, 1], n * 4);
      att.set(l.attenuation ?? [1, 0, 0], n * 3);
    }
    col.set([0, 1, 2].map((k) => (l.lightDiffuse?.[k] ?? 0) * dim), n * 3);
    // its NiLightColorController (the forge lights of k_forge / k_weaponshop flicker red to orange 3 times a second),
    // ticked on the application clock (game/nifcontrollers.js trackLightColors, 0x6f2cf0)
    for (let c = get?.(l.controller), k = 0; c && k < 8; c = get(c.next), k++) {
      if (c.type === 'NiLightColorController' && get(c.data)?.keys?.times?.length) anims.push({ i: n, c, keys: get(c.data).keys, dim });
    }
    n++;
  }
  if (!n && !amb.some((v) => v > 0)) return null;
  const out = { n, vec, col, att, amb };
  if (anims.length) trackLightColors(out, anims);
  return out;
}

const srgbToLinear = (c) => (c < 0.04045 ? c * 0.0773993808 : Math.pow(c * 0.9478672986 + 0.0521327014, 2.4));

function buildGeometry(d) {
  if (!d.vertices) return null;
  let index;
  if (d.triangles) index = d.triangles;
  else if (d.strips) {
    const out = [];
    for (const s of d.strips) {
      for (let i = 0; i + 2 < s.length; i++) {
        const a = s[i], b = s[i + 1], c = s[i + 2];
        if (a === b || b === c || a === c) continue;
        if (i & 1) out.push(a, c, b); else out.push(a, b, c);
      }
    }
    index = out;
  }
  if (!index || !index.length) return null;
  const g = new THREE.BufferGeometry();
  g.setAttribute('position', new THREE.BufferAttribute(d.vertices, 3));
  if (d.normals) g.setAttribute('normal', new THREE.BufferAttribute(d.normals, 3));
  if (d.uvSets?.[0]) g.setAttribute('uv', new THREE.BufferAttribute(d.uvSets[0], 2));
  // A second set is addressed by textures with channel = 1 (figure heads map the face with it).
  if (d.uvSets?.[1]) g.setAttribute('uv1', new THREE.BufferAttribute(d.uvSets[1], 2));
  if (d.uvSets?.[2]) g.setAttribute('uv2', new THREE.BufferAttribute(d.uvSets[2], 2));
  // Some exports carry junk vertex colour floats (B_cr_BishopsMace01.nif: blue up to 259, negatives); the real
  // client draws that mace in plain texture colours (compared 2026-10-10), so out-of-range arrays are dropped.
  const junk = d.colors?.some((v) => v < -0.01 || v > 1.01);
  if (d.colors && !junk) {
    const c = new Float32Array(d.colors);
    for (let i = 0; i < c.length; i++) if ((i & 3) !== 3) c[i] = srgbToLinear(c[i]);
    g.setAttribute('color', new THREE.BufferAttribute(c, 4));
  }
  g.setIndex(Array.from(index));
  if (!d.normals) g.computeVertexNormals();
  g.computeBoundingSphere();
  g.computeBoundingBox();
  g.hasColors = !!d.colors && !junk;
  // every vertex alpha opaque (the alpha source of an AMB_DIFF mesh, buildMaterial)
  g.vcOpaque = g.hasColors && d.colors.every((v, i) => (i & 3) !== 3 || v >= 0.99);
  return g;
}

// A NiTexturingProperty dark map as the engine renderer's engineDark (texel x dark map on its own UV set and clamp mode),
// one texture object per name / UV set / clamp (getTexture is the caller's cache, so this is keyed by it too).
const darkClones = new WeakMap();
function darkTexture(getTexture, slot, name) {
  if (!darkClones.has(getTexture)) darkClones.set(getTexture, new Map());
  const cache = darkClones.get(getTexture);
  const key = `${name.toLowerCase()}|${slot.uvSet ?? 0}|${slot.clamp ?? 3}`;
  if (!cache.has(key)) cache.set(key, Promise.resolve(getTexture(name)).then((t) => {
    if (!t) return null;
    const c = t.clone();
    c.channel = slot.uvSet ?? 0;
    c.wrapS = slot.clamp === 0 || slot.clamp === 1 ? THREE.ClampToEdgeWrapping : THREE.RepeatWrapping;
    c.wrapT = slot.clamp === 0 || slot.clamp === 2 ? THREE.ClampToEdgeWrapping : THREE.RepeatWrapping;
    c.needsUpdate = true;
    return c;
  }));
  return cache.get(key);
}

function buildMaterial(props, get, getTexture, hasColors, vcOpaque = true, fixture = false) {
  const mat = props.NiMaterialProperty;
  const tex = props.NiTexturingProperty;
  const alpha = props.NiAlphaProperty;
  const vc = props.NiVertexColorProperty;
  const stencil = props.NiStencilProperty;
  const params = { side: stencil ? sideFor(stencil.drawMode) : THREE.FrontSide };
  if (mat) {
    // NIF colours are authored in display (sRGB) space.
    params.color = new THREE.Color().setRGB(...mat.diffuse, THREE.SRGBColorSpace);
    params.emissive = new THREE.Color().setRGB(...mat.emissive, THREE.SRGBColorSpace);
    params.opacity = mat.alpha;
  }
  // Vertex colours are on unless a vertex colour property says to ignore them.
  params.vertexColors = hasColors && (!vc || vc.vertexMode !== 0);
  if (alpha) {
    const blend = alpha.alphaFlags & 1, test = alpha.alphaFlags & 0x200;
    if (test) params.alphaTest = Math.max(alpha.threshold / 255, 0.05);
    else if (blend) { params.transparent = true; params.alphaTest = 0.02; params.depthWrite = false; }
  }
  // The diffuse alpha: with the vertex colours as the diffuse source (SOURCE_AMB_DIFF + LIGHTING_E_A_D, or no
  // NiVertexColorProperty = the scene root's, 0x491b13) D3D takes it from them (D3DMCS_COLOR1, game1127 0x68f380) and
  // the material alpha is unused (house banner cloth: material alpha 0, vertex alpha 1; engine renderer opacity).
  const vcDiffuse = params.vertexColors && (!vc || (vc.vertexMode === 2 && vc.lightingMode === 1));
  const diffuseAlpha = vcDiffuse ? (vcOpaque ? 1 : 0) : (mat ? mat.alpha : 1);
  if (diffuseAlpha < 0.99) { params.transparent = true; params.depthWrite = false; }
  const material = new THREE.MeshLambertMaterial(params);
  // What the classic (D3D fixed-function) light needs beyond diffuse / emissive (engine renderer classicVertexLight):
  // the material's AMBIENT colour (sRGB), the mesh's own NiVertexColorProperty (vertex mode 0 ignore / 1 emissive /
  // 2 ambient+diffuse, lighting mode 0 emissive only / 1 E_A_D), or null = inherit the scene root's (game1127 sets
  // AMB_DIFF / E_A_D on it, 0x491b13), and whether the mesh inherits the root's material (no NiMaterialProperty:
  // emissive 0.0625, ambient = diffuse = 1, 0x45213f).
  if (alpha) material.userData.alphaProperty = true;
  material.userData.classicMat = {
    ambient: mat ? [...mat.ambient] : [1, 1, 1],
    vcMode: vc ? vc.vertexMode : null,
    lightMode: vc ? vc.lightingMode : null,
    rootMaterial: !mat,
  };
  let source = tex?.base && get(tex.base.source);
  let uvSet = 0;
  // Emblem items (shields, guild cloaks): the base "cloakpattern" texture is a stand-in the client replaces
  // (game1127 0x4817dd). Without an emblem symbol it uses a neutral grey 2x4 texture, so what shows is the
  // detail map (the shield's wood) on its own UV set, tinted by the item's colour. No NPC carries an emblem
  // symbol, so the pattern colours and insignia (dark map) are not drawn here.
  if (/^cloakpattern/i.test(source?.fileName ?? '')) {
    const detail = tex.detail && get(tex.detail.source);
    material.name = source.fileName;
    material.userData.emblemSlot = 'shield';
    source = detail;
    uvSet = tex.detail?.uvSet ?? 0;
  }
  // The detail map: the fixed-function stage after the base, MODULATE2X on its own UV set (engine renderer passOn bit
  // 16, engine/texture-passes.js). Classic trees carry their bark this way: elm1 / elm2 'near' map the trunk to a
  // near-black corner of tree2.dds / Tree1.dds (~28/255) and the bark (elmdetail.tga, grey ~0.49, UV set 1, tiled ~6x
  // round the trunk) times 2 on top; without it the trunk was a flat dark band (real-51.png: bark texture).
  const detailSrc = tex?.detail && get(tex.detail.source);
  if (detailSrc?.fileName && !material.userData.emblemSlot) {
    const uv0 = (tex.detail.uvSet ?? 0) === 0;
    getTexture(detailSrc.fileName).then((t) => {
      if (!t) return;
      material.userData.enginePasses = { ...(material.userData.enginePasses ?? {}), detail: t, ...(uv0 ? { uv0: true } : {}) };
      material.needsUpdate = true;
    });
  }
  // The dark map: the fixed-function stage after the base, MODULATE on its own UV set. Zone fixtures only (the
  // `fixture` flag: buildParts options.fixtureRule): houses carry grime.tga / Nspaltters.tga on UV set 1 and the
  // Midgard bind stone its carved rune disc (N_bindst1.nif: Nhenge.dds x bindstn_mark.dds, clamped). MEASURED
  // 2026-10-12 (Mularn real-90): the disc showed only with it, the stone face real / ours 0.94 -> 1.02. Figures and
  // items set their dark maps themselves (mobs.js, texture-passes.js).
  const darkSrc = fixture && tex?.dark && get(tex.dark.source);
  if (darkSrc?.fileName) {
    darkTexture(getTexture, tex.dark, darkSrc.fileName).then((t) => {
      if (!t) return;
      material.userData = { ...material.userData, engineDark: t };
      material.needsUpdate = true;
    });
  }
  // an internal source (NiPixelData in the NIF): its texels are the map (alb_redsorcery_sum.nif's glow cards were
  // drawn flat pink without them)
  const embedded = source && !source.fileName ? embeddedTexture(source, get) : null;
  if (embedded) {
    const t = uvSet ? Object.assign(embedded.clone(), { channel: uvSet, needsUpdate: true }) : embedded;
    material.map = t;
    material.emissiveMap = t;
    material.needsUpdate = true;
  }
  if (source?.fileName) {
    material.name ||= source.fileName;
    // The client draws hair with its own hair shader, which reads the vertex colours as data, not colour
    // (game1127 MaterialHairShader); drawn as colour they paint the strands in rainbow bands.
    if (/hair/i.test(source.fileName) && material.vertexColors) { material.vertexColors = false; material.needsUpdate = true; }
    getTexture(source.fileName).then((t) => {
      if (!t) return;
      if (uvSet) { t = t.clone(); t.channel = uvSet; t.needsUpdate = true; }
      material.map = t;
      // Fixed-function NetImmerse modulates the whole lit colour, emissive included, by the
      // base texture; without this, emissive materials wash out to flat grey.
      material.emissiveMap = t;
      material.needsUpdate = true;
    });
  }
  return material;
}

/**
 * game1127 0x48359d, run on every zone fixture model once per NIF (0x477c83, before 0x4782e8 places the instances;
 * also SI trees 0x4a7864 and keep pieces 0x580ded) with fixexcept.csv's flag for the NIF path (gamedata.mpk, 'Obey
 * Nif Emissiveness and Dismount Restriction'; bit 0 -> argument 3): for each NiAVObject (a subtree whose node is named
 * anim* or door???s* is skipped) its own NiVertexColorProperty is detached unless argument bit 1 (0x452b07), and its
 * own NiMaterialProperty (type 3) is rewritten by 0x482973: ambient = diffuse = 1, specular = 0, and emissive =
 * 0.0625 ([0x967620]) unless argument bit 0. 0x477c83 then hangs a NiVertexColorProperty SOURCE_AMB_DIFF /
 * LIGHTING_E_A_D (0x4529ea, +0x24 = 2, +0x28 = 1) on the model's root, so the vertex colours become the ambient and
 * diffuse colour. Applied to `material` in place (the renderer's classicMat: rootMaterial = emissive 0.0625).
 * @param {any} material @param {boolean} hasColors whether the mesh has vertex colours
 */
/**
 * The same rule on the NIF itself (game1127 0x48359d), before materials are built: walks every NiAVObject from the
 * roots (hidden ones too; a subtree whose node name is 'anim' + 3 or more characters, or 'door' + 4 or more with 's' at
 * index 7, is skipped whole) and returns
 * - detach: the objects' own NiVertexColorProperty attachments ('object:property') that are dropped unless arg bit 1,
 *   so the mesh inherits the root's SOURCE_AMB_DIFF / LIGHTING_E_A_D (0x4529ea; the renderer's null = inherit)
 * - rewrite: the NiMaterialProperty blocks 0x482973 rewrites (a property object, so every user sees it)
 * `flags` is fixexcept.csv's value for the model's path: bit 0 -> argument 3 (0x477c83), else 0. `argOverride`: the
 * argument itself (dungeon [dungeonfix] flags, city 3), when the rule comes from the world creation.
 * @param {any[]} blocks @param {number[]} roots @param {(r: number) => any} get @param {number} flags
 * @param {number | null} [argOverride]
 */
export function fixtureRuleWalk(blocks, roots, get, flags, argOverride = null) {
  const arg = argOverride != null ? argOverride & 3 : flags & 1 ? 3 : 0;
  const detach = new Set(), rewrite = new Set(), seen = new Set();
  const walk = (ref) => {
    const o = get(ref);
    if (!o || !o.rotation || seen.has(o.index)) return;
    seen.add(o.index);
    const name = lower(o.name);
    if (name.length > 6 && name.startsWith('anim')) return;
    if (name.length > 7 && name.startsWith('door') && name[7] === 's') return;
    for (const pr of o.properties || []) {
      const p = get(pr);
      if (p?.type === 'NiVertexColorProperty' && !(arg & 2)) detach.add(`${o.index}:${p.index}`);
      if (p?.type === 'NiMaterialProperty') rewrite.add(p.index);
    }
    for (const c of o.children || []) if (c !== INVALID_REF) walk(c);
  };
  for (const r of roots) walk(r);
  return { arg, detach, rewrite };
}

/** 0x482973 on a parsed NiMaterialProperty: ambient = diffuse = 1, specular 0, emissive 0.0625 unless arg bit 0. */
export function fixtureRuleMaterial(mat, arg) {
  return { ...mat, ambient: [1, 1, 1], diffuse: [1, 1, 1], specular: [0, 0, 0], emissive: arg & 1 ? mat.emissive : [0.0625, 0.0625, 0.0625], fixtureRule: true };
}

export function fixtureMaterialReset(material, hasColors) {
  material.userData.classicMat = { ambient: [1, 1, 1], vcMode: null, lightMode: null, rootMaterial: true };
  material.color?.setRGB?.(1, 1, 1);
  material.emissive?.setRGB?.(0, 0, 0);
  material.vertexColors = !!hasColors;
  material.needsUpdate = true;
  return material;
}
