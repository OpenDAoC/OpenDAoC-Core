// NiLODNode level selection as game1127.dll does it (Gamebryo NetImmerse-era code linked into the client):
//
// - NiLODNode::Display (0x67e8d0, vtable 0x7b3cb8 +0x5c) runs every frame for every LOD node that passes the
//   frustum cull (NiAVObject::Cull 0x6561f0): level = lodData->GetLODLevel(camera) (+0x34); the global LOD
//   override DAT_0098b6f0 is -1 and never written, so it is unused. While the chosen child is missing the level
//   steps down (level - 1). NiSwitchNode::Display (0x682ee0) then draws that child; -1 draws nothing.
// - NiRangeLODData (vtable 0x7b3c30). UpdateWorldData (0x67e0b0): world centre = the LOD node's world transform
//   applied to the stored centre; near / far scaled by the node's world scale. GetLODLevel (0x67e210): the first
//   range with near <= |centre - camera| * camera.LODAdjust < far (compared squared), else -1.
// - NiScreenLODData (vtable 0x7b5410). UpdateWorldData (0x697a20): its bound in world space (or, radius 0, the
//   children's merged bounds, 0x697840). GetLODLevel (0x6976b0): screen size = radius / depth (depth along the view
//   direction, 0x65d4e0) times 2 / (frustum right - left) and 2 / (top - bottom) (0x65cc70), the larger of the two;
//   the first proportion <= size * LODAdjust, else the proportion count (then stepped down to the last child).
// - camera.LODAdjust (NiCamera +0x1f0) is 1.0 (constructor 0x65e420) for the world camera; only the water
//   reflection camera (0x56ac57) sets 10 and the character-select scene camera (0x574761) 0.01.
// - Every world NIF load (fixtures 0x4782e8, 0x472f23, newtowns 0x477c83, SI trees 0x4a7864, 0x57e0c0) runs
//   0x4829f3(root, _, 1e7): in each NiLODNode the range with the largest far (the last one on a tie) gets far = 1e7,
//   so the coarsest level never drops out with distance. Screen LOD data is not touched.
import * as THREE from '../engine/three.js';

export const LOD_FAR = 1e7;
export const LOD_ADJUST = 1;

// Level for a range spec at distance x, or a screen spec at screen size x (both already times LODAdjust).
export function selectLevel(spec, x) {
  let i;
  if (spec.ranges) {
    i = -1;
    for (let k = 0; k < spec.ranges.length; k++) if (spec.ranges[k][0] <= x && x < spec.ranges[k][1]) { i = k; break; }
  } else {
    i = spec.proportions.length;
    for (let k = 0; k < spec.proportions.length; k++) if (spec.proportions[k] <= x) { i = k; break; }
  }
  while (i >= 0 && !spec.present[i]) i--;
  return i;
}

// Model-space description of one NiLODNode: `world` is the node's model-space matrix, `present(ref)` whether a child exists.
// `extendFar` false: no 0x4829f3 (dungeon pieces and city tiles, loaded by 0x549436, never get it).
export function lodSpec(node, data, world, present, extendFar = true) {
  const scale = new THREE.Vector3().setFromMatrixColumn(world, 0).length();
  const spec = { id: node.index, scale, present: (node.children || []).map(present) };
  const screen = data?.type === 'NiScreenLODData';
  if (screen) {
    const b = data.bound || [0, 0, 0, 0];
    spec.proportions = data.proportions || [];
    spec.center = new THREE.Vector3(b[0], b[1], b[2]).applyMatrix4(world);
    spec.radius = b[3] * scale;
  } else {
    const c = node.lodCenter || data?.center || [0, 0, 0];
    spec.center = new THREE.Vector3(c[0], c[1], c[2]).applyMatrix4(world);
    const ranges = (node.ranges || data?.ranges || []).map((r) => [r[0], r[1]]);
    // 0x4829f3: the largest far becomes 1e7
    let top = -1, far = 0;
    ranges.forEach((r, i) => { if (far <= r[1]) { far = r[1]; top = i; } });
    if (top >= 0 && extendFar) ranges[top][1] = LOD_FAR;
    spec.ranges = ranges.map((r) => [r[0] * scale, r[1] * scale]);
  }
  // the level drawn up close (`parts`); a range set that misses 0 falls back to its smallest near
  let nearest = selectLevel(spec, screen ? Infinity : 0);
  if (nearest < 0 && spec.ranges?.length) {
    nearest = 0;
    spec.ranges.forEach((r, i) => { if (r[0] < spec.ranges[nearest][0]) nearest = i; });
  }
  spec.nearest = nearest;
  return spec;
}

// Screen LOD data with no bound of its own takes the merged bounds of its children (0x697840).
export function finishScreenSpecs(parts) {
  const done = new Set();
  for (const p of parts) {
    for (const { spec } of p.lod || []) {
      if (!spec.proportions || spec.radius > 0 || done.has(spec)) continue;
      done.add(spec);
      const box = new THREE.Box3();
      for (const q of parts) if (q.lod?.some((c) => c.spec === spec)) {
        if (!q.geometry.boundingBox) q.geometry.computeBoundingBox();
        box.union(q.geometry.boundingBox.clone().applyMatrix4(q.matrix));
      }
      if (box.isEmpty()) continue;
      const s = box.getBoundingSphere(new THREE.Sphere());
      spec.center = s.center;
      spec.radius = s.radius;
    }
  }
}

const inv = new THREE.Matrix4();
const camLocal = new THREE.Vector3();
const dirLocal = new THREE.Vector3();
const v = new THREE.Vector3();

// The LOD-bearing models placed as instanced meshes. add() once per model and parent group; update() every frame.
export class LodInstances {
  constructor() {
    this.sets = [];
  }

  // parts: model.lodParts; roots: per instance the model root's matrix in `parent` space; meshes: the InstancedMesh
  // of each part (same order), made with every instance in place (their bounds stay the full set). Plain meshes
  // (one root; keep pieces) are shown or hidden instead, and dropped here once they leave the scene. A part may
  // be null (not drawn).
  add(parts, roots, meshes, parent) {
    const specs = [...new Set(parts.flatMap((p) => (p?.lod || []).map((c) => c.spec)))];
    if (!specs.length) return;
    const n = roots.length, ns = specs.length;
    const center = new Float32Array(n * ns * 3), size = new Float32Array(n * ns);
    roots.forEach((m, i) => {
      const s = new THREE.Vector3().setFromMatrixColumn(m, 0).length();
      specs.forEach((spec, j) => {
        v.copy(spec.center).applyMatrix4(m);
        center.set([v.x, v.y, v.z], (i * ns + j) * 3);
        size[i * ns + j] = s; // world scale of the model root
      });
    });
    const lodMeshes = [];
    parts.forEach((p, k) => {
      const mesh = meshes[k];
      if (!p?.lod || !mesh) return;
      const full = mesh.isInstancedMesh ? mesh.instanceMatrix.array.slice() : null;
      lodMeshes.push({ mesh, full, chain: p.lod.map((c) => [specs.indexOf(c.spec), c.level]) });
    });
    this.sets.push({ parent, specs, n, center, size, level: new Int16Array(n * ns).fill(-2), meshes: lodMeshes });
  }

  remove(parent) {
    this.sets = this.sets.filter((s) => s.parent !== parent);
  }

  update(camera, lodAdjust = LOD_ADJUST) {
    if (!this.sets.length) return;
    camera.updateMatrixWorld();
    const ce = camera.matrixWorld.elements;
    // NiCamera's view direction (+0x104) is the camera's -Z here; its frustum gives 2 / (right - left) and
    // 2 / (top - bottom); the larger is the vertical one on a wide view: 1 / tan(fov / 2)
    const tanV = Math.tan(((camera.fov ?? 50) * Math.PI) / 360);
    const screenK = 1 / Math.min(tanV, tanV * (camera.aspect ?? 1));
    this.sets = this.sets.filter((set) => set.meshes.some((m) => m.mesh.parent)); // pieces rebuilt or dropped
    for (const set of this.sets) {
      if (!set.parent.parent || !set.parent.visible) continue; // detached, or a hidden streaming cell (game/cells.js)
      inv.copy(set.parent.matrixWorld).invert();
      camLocal.set(ce[12], ce[13], ce[14]).applyMatrix4(inv);
      dirLocal.set(-ce[8], -ce[9], -ce[10]).transformDirection(inv);
      const { specs, n, center, size, level } = set;
      const ns = specs.length;
      let changed = false;
      for (let i = 0; i < n; i++) {
        for (let j = 0; j < ns; j++) {
          const spec = specs[j], o = (i * ns + j) * 3;
          const dx = center[o] - camLocal.x, dy = center[o + 1] - camLocal.y, dz = center[o + 2] - camLocal.z;
          let x;
          if (spec.ranges) {
            x = (Math.sqrt(dx * dx + dy * dy + dz * dz) / size[i * ns + j]) * lodAdjust; // ranges are in model units
          } else {
            let depth = dx * dirLocal.x + dy * dirLocal.y + dz * dirLocal.z;
            if (Math.abs(depth) < 1e-5) x = Infinity;
            else x = ((spec.radius * size[i * ns + j]) / Math.abs(depth)) * screenK * lodAdjust;
          }
          const l = selectLevel(spec, x);
          if (level[i * ns + j] !== l) { level[i * ns + j] = l; changed = true; }
        }
      }
      if (changed) this.apply(set);
    }
  }

  apply(set) {
    const { n, level, specs } = set;
    const ns = specs.length;
    for (const { mesh, full, chain } of set.meshes) {
      if (!full) { mesh.visible = chain.every(([j, l]) => level[j] === l); continue; }
      const arr = mesh.instanceMatrix.array;
      const sel = [];
      let k = 0;
      for (let i = 0; i < n; i++) {
        let on = true;
        for (const [j, l] of chain) if (level[i * ns + j] !== l) { on = false; break; }
        if (!on) continue;
        sel.push(i);
        arr.set(full.subarray(i * 16, i * 16 + 16), k++ * 16);
      }
      // the instances shown, in their slots' order (a part with motion places them again: game/fixture-motion.js)
      mesh.userData.lodSel = Int32Array.from(sel);
      mesh.count = k;
      mesh.visible = k > 0;
      mesh.instanceMatrix.needsUpdate = true;
    }
  }
}
