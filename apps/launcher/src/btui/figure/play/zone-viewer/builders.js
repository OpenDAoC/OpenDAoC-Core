// Scene builders shared by the zone view and the region view (neighbouring zones).
import * as THREE from '../engine/three.js';
import { decodeTexture } from './assets.js';
import { apiUrl } from './api.js';
import { farTiles } from '../game/terrain-layers.js';

// DAoC world space is X east, Y south, Z up (left-handed). three.js is Y up, so every
// world position goes through P, which swaps Y and Z (and with it the handedness).
export const P = new THREE.Matrix4().set(1, 0, 0, 0, 0, 0, 1, 0, 0, 1, 0, 0, 0, 0, 0, 1);
export const FLIP_Y = new THREE.Matrix4().makeScale(1, -1, 1);
export const ZONE_SIZE = 65536, TILE = 8192;

// Maps zone coordinates (mob spawns, zone jumps, lights, database points: region
// coordinates less the zone's region offset) into the space the scene is built in, before
// P. Outdoor zones use zone coordinates directly. A dungeon's pieces are laid out about
// their own origin, half a turn round: dungeon.place (x, y, z) is region
// (32000 - x, 32000 + y, 16000 + z), fitted against mob spawns standing on the floors (in
// Tomb of Mithra 214 of 272 are exactly 16000 above one). The scene draws dungeon.place
// flipped in Y (FLIP_Y), which leaves Rz(pi) * T(zone offset - (32000, 32000, 16000)).
// A capital city's tiles (city.csv, drawn at the origin with FLIP_Y) are the same, 8000 lower: the city tile loader
// 0x549436 puts each tile's root at (32000, 32000, -8000) (Gamebryo, z down). Fitted 2026-10-12: with it every
// lights.csv light of Camelot, Jordheim, Tir na Nog and Avalon City (144) stands over a tile footprint, 136+ above it,
// and the zone jumps (z 8000) on the ground; with the identity frame used before they were ~30000 off the city.
// (Decompile: the city tile root gets T(32000, 32000, -8000) and the z rotation 0x675ca0(3.14159) at 0x5497e6; a
// dungeon piece's outer node T(32000, 32000, -16000) and the same rotation (0x54c039); a sky city piece's
// 'Core Room' node the same as a dungeon's (0x551b1f), so sky cities (type 4, kind 'skycity') use DUNGEON_ORIGIN.)
const DUNGEON_ORIGIN = [32000, 32000, 16000];
const CITY_ORIGIN = [32000, 32000, 8000];
export function zoneFrame(data) {
  if (data.kind !== 'dungeon' && data.kind !== 'city' && data.kind !== 'skycity') return new THREE.Matrix4();
  const { offsetX, offsetY } = data.zone;
  const o = data.kind === 'city' ? CITY_ORIGIN : DUNGEON_ORIGIN;
  return new THREE.Matrix4().makeRotationZ(Math.PI)
    .multiply(new THREE.Matrix4().makeTranslation(offsetX * TILE - o[0], offsetY * TILE - o[1], -o[2]));
}

// game1127's ground inside one heightmap cell (0x43a9d0, the height under creatures, and the patch meshes built by
// 0x57e583 with the index table 0x57b6a0): every cell is split along the SAME diagonal, from corner (1, 0) to (0, 1),
// into the triangle (0,0) (1,0) (0,1) where tx + ty < 1 and (1,1) (1,0) (0,1) beyond it. No bilinear blend, no
// smoothing. a = h(0,0), b = h(1,0), c = h(0,1), d = h(1,1); tx along zone X (scene x), ty along zone Y (scene z).
export function cellHeight(a, b, c, d, tx, ty) {
  return tx + ty < 1 ? a + (b - a) * tx + (c - a) * ty : d + (c - d) * (1 - tx) + (b - d) * (1 - ty);
}

// Triangle indices for an nx x ny vertex grid (vertex j * nx + i at sample (i, j)), split as cellHeight: per cell
// (a, c, b) and (b, c, d), the winding the terrain always had.
export function terrainIndex(nx, ny) {
  const index = [];
  for (let j = 0; j < ny - 1; j++) {
    for (let i = 0; i < nx - 1; i++) {
      const a = j * nx + i, b = a + 1, c = a + nx, d = c + 1;
      index.push(a, c, b, b, c, d);
    }
  }
  return index;
}

// Vertex normals as 0x57d6c3 makes them: the sum of the four quarter triangles round the sample to its axis
// neighbours, which is the central difference (h(i-1) - h(i+1), 2 * spacing, h(j-1) - h(j+1)), normalised (in the
// scene frame, y up). Samples past the zone edge are clamped to it (the client reads the neighbouring zone there).
export function terrainNormals(hm, i0, j0, nx, ny, out = new Float32Array(nx * ny * 3)) {
  const { width: w, height: h, data, spacing } = hm;
  const at = (i, j) => data[Math.min(h - 1, Math.max(0, j)) * w + Math.min(w - 1, Math.max(0, i))];
  for (let j = 0; j < ny; j++) {
    for (let i = 0; i < nx; i++) {
      const I = i0 + i, J = j0 + j;
      const x = at(I - 1, J) - at(I + 1, J), y = 2 * spacing, z = at(I, J - 1) - at(I, J + 1);
      const l = Math.hypot(x, y, z), k = (j * nx + i) * 3;
      out[k] = x / l; out[k + 1] = y / l; out[k + 2] = z / l;
    }
  }
  return out;
}

export function makeHeightSampler(hm) {
  const { width: w, height: h, data, spacing } = hm;
  const at = (i, j) => data[Math.min(h - 1, Math.max(0, j)) * w + Math.min(w - 1, Math.max(0, i))];
  return (x, y) => {
    const fx = x / spacing, fy = y / spacing;
    const i = Math.floor(fx), j = Math.floor(fy);
    return cellHeight(at(i, j), at(i + 1, j), at(i, j + 1), at(i + 1, j + 1), fx - i, fy - j);
  };
}

// Terrain as one mesh per 8192-unit tile, textured with the baked tiles. Returns the chunks
// ({ mesh, i0, j0, nx, ny }) so edits can update them.
// `options.lodTiles` (the Game module): draw the far ground as game1127 does with Atlantis terrain - lod###.mpk's
// lodXX-YY pictures where the zone has them (else tex###.mpk) - and with no mip chain (LoadLODTextures 0x57c263 loads
// them mip NO; game/terrain-layers.js farTiles). Without it (the zone viewer) the tex tiles, mipmapped as before.
export function buildTerrain(data, zoneId, group, options = {}) {
  const chunks = [];
  const hm = data.heightmap;
  const per = TILE / hm.spacing; // samples per tile edge (32)
  const { kind: route, tiles } = farTiles(data, !!options.lodTiles);
  const tilesX = Math.ceil(hm.width / per), tilesY = Math.ceil(hm.height / per);
  for (let ty = 0; ty < tilesY; ty++) {
    for (let tx = 0; tx < tilesX; tx++) {
      const i0 = tx * per, j0 = ty * per;
      const i1 = Math.min(i0 + per, hm.width - 1), j1 = Math.min(j0 + per, hm.height - 1);
      const nx = i1 - i0 + 1, ny = j1 - j0 + 1;
      const pos = new Float32Array(nx * ny * 3), uv = new Float32Array(nx * ny * 2);
      for (let j = 0; j < ny; j++) {
        for (let i = 0; i < nx; i++) {
          const k = j * nx + i, X = (i0 + i) * hm.spacing, Y = (j0 + j) * hm.spacing;
          pos.set([X, hm.data[(j0 + j) * hm.width + i0 + i], Y], k * 3);
          uv.set([i / per, j / per], k * 2);
        }
      }
      const g = new THREE.BufferGeometry();
      g.setAttribute('position', new THREE.BufferAttribute(pos, 3));
      g.setAttribute('uv', new THREE.BufferAttribute(uv, 2));
      g.setAttribute('normal', new THREE.BufferAttribute(terrainNormals(hm, i0, j0, nx, ny), 3));
      g.setIndex(terrainIndex(nx, ny));
      // the client's vertex colour: the shadow.pcx shade / 255 (mesh builder 0x57b7ae), the terrain's emissive under
      // the scene root's vertex colour property (game/terrain-light.js). Not a colour multiply (mat.vertexColors off).
      if (hm.shadow) {
        const shade = new Float32Array(nx * ny * 3);
        for (let j = 0; j < ny; j++) for (let i = 0; i < nx; i++) shade.fill(hm.shadow[(j0 + j) * hm.width + i0 + i] / 255, (j * nx + i) * 3, (j * nx + i) * 3 + 3);
        g.setAttribute('color', new THREE.BufferAttribute(shade, 3));
      }
      const mat = new THREE.MeshLambertMaterial({ color: 0x8a8f7a });
      mat.userData.terrain = true; // lit like game1127's terrain in the engine's classic mode (game/terrain-light.js)
      const mesh = new THREE.Mesh(g, mat);
      mesh.userData.ownsGeometry = mesh.userData.ownsMaterial = true;
      group.add(mesh);
      chunks.push({ mesh, i0, j0, nx, ny });
      const tile = tiles.get(`${tx},${ty}`);
      if (tile) {
        const url = apiUrl(`zone/${zoneId}/${route}/${tx}/${ty}.${tile.ext}`);
        fetch(url)
          .then((r) => (r.ok ? r.arrayBuffer() : null))
          .then((buf) => buf && decodeTexture(buf, tile.ext, () => fetch(url).then((r) => (r.ok ? r.arrayBuffer() : null))))
          .then((tex) => {
            if (!tex) return;
            tex.wrapS = tex.wrapT = THREE.ClampToEdgeWrapping;
            if (options.lodTiles) {
              // FormatPrefs mip NO: the file's own level(s) only, nothing generated; bilinear, no anisotropy
              tex.generateMipmaps = false;
              if (!tex.isCompressedTexture) tex.minFilter = THREE.LinearFilter;
              tex.anisotropy = 1;
            }
            mat.map = tex;
            mat.color.set(0xffffff);
            mat.needsUpdate = true;
          })
          .catch((e) => console.warn('terrain tile', tx, ty, e));
      }
    }
  }
  return chunks;
}

// Seconds of water animation; a page that wants moving water advances it (the game does, every
// frame). The zone viewer leaves it at 0, which shows the water still.
export const WATER_CLOCK = { value: 0 };
const whiteTexture = new THREE.DataTexture(new Uint8Array([255, 255, 255, 255]), 1, 1);
whiteTexture.needsUpdate = true;

// A sector.dat [riverNN] type as game1127 reads it (0x565517): first letter r -> 0 river; else third letter v -> 4
// lava; else l -> 1 lake, o -> 2, s -> 3 (swamp), d -> 5.
export function waterKind(type) {
  const t = String(type || 'river').trim().toLowerCase();
  if (t[0] === 'r') return 0;
  if (t[2] === 'v') return 4;
  return { l: 1, o: 2, s: 3, d: 5 }[t[0]] ?? 0;
}

// Regions whose swamps draw opaque (0x44083e: 163, 165, 233-242, 254 - the frontiers).
export const isRvrWaterRegion = (region) => region === 163 || region === 165 || region === 254 || (region >= 233 && region <= 242);

// The surface game1127 builds for one body (0x5685fd; river 0x567ce6, lake and the rest 0x567e68), in zone units:
//   bank points in 256-unit sector steps; types 2 and 5 push a bank coordinate lying exactly on the zone edge
//   (0 or 256) 64 steps further out where the matching extend_* flag is set;
//   rows = (N - 1) T + 1 with T = tesselation (6 by default, always 9 for rivers); for bank pair i the width
//   w = round(|R - L|) steps, a = w >> 1 rounded up to even, at least 2; columns = (max a >> 1) + 1;
//   row r lies in segment i = r / T at t = (r mod T) / T: L = lerp(L_i, L_i+1, t), R likewise, and column c at
//   lerp(L, R, c / (columns - 1)); all at `height`;
//   uv0 = (0.5 c, 0.5 r) on rivers, (x / 512, y / 512) on the rest; rivers also get uv1 = (m, m), m = 0 on the
//   first and last row and column and 1 inside (it scales the waves);
//   vertex colour (1, 1, 1, 0.85); swamps 0.65 (1.0 in the frontier regions); type 5 none (opaque).
// Returns { kind, rows, cols, positions [x, height, y] (scene order), uv0, uv1 | null, alpha } or null.
export function riverSurface(river, { region = 0 } = {}) {
  const kind = waterKind(river.type);
  const steps = river.banks.map((b) => b.map((v) => v / 256));
  if (steps.length < 2) return null;
  if (kind === 2 || kind === 5) {
    const e = river.extend || {};
    for (const b of steps) {
      for (const k of [0, 2]) { if (e.posx && b[k] === 256) b[k] += 64; else if (e.negx && b[k] === 0) b[k] -= 64; }
      for (const k of [1, 3]) { if (e.posy && b[k] === 256) b[k] += 64; else if (e.negy && b[k] === 0) b[k] -= 64; }
    }
  }
  const T = kind === 0 ? 9 : Math.max(1, Math.trunc(river.tesselation ?? 6) || 6);
  const N = steps.length, rows = (N - 1) * T + 1;
  let maxA = 2;
  for (const [lx, ly, rx, ry] of steps) {
    let a = Math.round(Math.hypot(rx - lx, ry - ly)) >> 1;
    if (a & 1) a++;
    maxA = Math.max(maxA, a);
  }
  const cols = (maxA >> 1) + 1;
  const positions = new Float32Array(rows * cols * 3), uv0 = new Float32Array(rows * cols * 2);
  const uv1 = kind === 0 ? new Float32Array(rows * cols * 2) : null;
  for (let r = 0; r < rows; r++) {
    const i = Math.min(Math.floor(r / T), N - 2), t = (r - i * T) / T;
    const A = steps[i], B = steps[i + 1];
    const L = [A[0] + (B[0] - A[0]) * t, A[1] + (B[1] - A[1]) * t], R = [A[2] + (B[2] - A[2]) * t, A[3] + (B[3] - A[3]) * t];
    for (let c = 0; c < cols; c++) {
      const u = c / (cols - 1), v = r * cols + c;
      const x = (L[0] + (R[0] - L[0]) * u) * 256, y = (L[1] + (R[1] - L[1]) * u) * 256;
      positions[v * 3] = x; positions[v * 3 + 1] = river.height; positions[v * 3 + 2] = y;
      if (kind === 0) { uv0[v * 2] = 0.5 * c; uv0[v * 2 + 1] = 0.5 * r; } else { uv0[v * 2] = x / 512; uv0[v * 2 + 1] = y / 512; }
      if (uv1) { const m = c === 0 || c === cols - 1 || r === 0 || r === rows - 1 ? 0 : 1; uv1[v * 2] = m; uv1[v * 2 + 1] = m; }
    }
  }
  const alpha = kind === 5 ? 1 : kind === 3 ? (isRvrWaterRegion(region) ? 1 : 0.65) : 0.85;
  return { kind, rows, cols, positions, uv0, uv1, alpha };
}

// bump3.tga (the client's water/ folder), the Reflective water's bump stage; loaded once.
let bumpTexture = null;
function waterBump() {
  bumpTexture ??= fetch(apiUrl('water/texture/bump3.tga'))
    .then((r) => (r.ok ? r.arrayBuffer().then((b) => decodeTexture(b, 'tga')) : null))
    .then((t) => { if (t) t.wrapS = t.wrapT = THREE.RepeatWrapping; return t; })
    .catch(() => null);
  return bumpTexture;
}

// The water as game1127 draws it (RiverManager, 0x564cc3; material 0x568d94): the surface above, alpha blended
// (SRCALPHA / INVSRCALPHA), z test on and z write off, both faces, no material (unlit), fogged. The engine renderer
// draws it two ways (material.userData.engineWater):
//   - Reflective (user.dat [water] item1 = 0, the real client's setting): the mirror image of the sky and terrain
//     (renderer renderReflection), wobbled by bump3.tga through the rotating bump matrix and x the sky's water
//     colour (TFACTOR), at the vertex alpha - when the scene has scene.userData.waterReflection (the game);
//   - Classic otherwise (the zone viewer): the river's texture (sector.dat `texture`, default watery.tga) x the vertex
//     colour, scrolled along v at flow x 0.001 a second, rivers rippled by the WaveShader (5 sin(0.02 x + pi t) +
//     5 sin(0.02 y + pi t), masked by uv1).
export function buildWater(rivers, group, assets, { region = 0 } = {}) {
  const textures = new Map();
  for (const river of rivers) {
    const surf = riverSurface(river, { region });
    if (!surf) continue;
    const { rows, cols, positions, uv0, uv1, alpha, kind } = surf;
    const index = [];
    for (let r = 0; r < rows - 1; r++) {
      for (let c = 0; c < cols - 1; c++) {
        const a = r * cols + c, b = a + 1, d = a + cols, e = d + 1;
        index.push(a, d, b, b, d, e);
      }
    }
    const n = rows * cols, colors = new Float32Array(n * 4), normals = new Float32Array(n * 3);
    for (let v = 0; v < n; v++) { colors[v * 4] = colors[v * 4 + 1] = colors[v * 4 + 2] = 1; colors[v * 4 + 3] = alpha; normals[v * 3 + 1] = 1; }
    const g = new THREE.BufferGeometry();
    g.setAttribute('position', new THREE.BufferAttribute(positions, 3));
    g.setAttribute('normal', new THREE.BufferAttribute(normals, 3));
    g.setAttribute('uv', new THREE.BufferAttribute(uv0, 2));
    if (uv1) g.setAttribute('uv1', new THREE.BufferAttribute(uv1, 2));
    g.setAttribute('color', new THREE.BufferAttribute(colors, 4));
    g.setIndex(index);
    const mat = new THREE.MeshBasicMaterial({ color: 0xffffff, vertexColors: true, transparent: true, side: THREE.DoubleSide, depthWrite: false });
    const uniforms = { wMap: { value: whiteTexture }, wTime: WATER_CLOCK, flow: river.flow || 0, wave: kind === 0, bump: { value: null } };
    mat.userData.engineWater = uniforms; // the WebAssembly engine's renderer draws the water from these
    const mesh = new THREE.Mesh(g, mat);
    mesh.renderOrder = 1;
    mesh.userData.ownsGeometry = mesh.userData.ownsMaterial = true;
    mesh.name = river.name;
    mesh.userData.river = river;
    group.add(mesh);
    const name = river.texture || 'watery.tga';
    if (!textures.has(name)) textures.set(name, Promise.resolve(assets?.texture(name)).catch(() => null));
    textures.get(name).then((t) => { if (t) uniforms.wMap.value = t; });
    waterBump().then((t) => { uniforms.bump.value = t; });
  }
}

// Returns [{ file, matrix (world), info }] for everything that places a model.
// Same composition as the zone editor: rotate, scale with Y mirrored, translate. Fixtures
// flagged Ground sit on the heightmap regardless of their stored Z.
export function fixtureMatrix(f, height) {
  // Deleted fixtures collapse to nothing: hidden, unpickable, and restorable by undo.
  if (f.deleted) return { matrix: new THREE.Matrix4().makeScale(0, 0, 0), z: f.z };
  const z = f.ground && height ? height(f.x, f.y) : f.z;
  const s = f.scale / 100;
  const rot = f.axisAngle
    ? new THREE.Matrix4().makeRotationAxis(new THREE.Vector3(-f.axisAngle.axis[0], f.axisAngle.axis[1], f.axisAngle.axis[2]).normalize(), f.axisAngle.angle)
    : new THREE.Matrix4().makeRotationZ(-f.angle * Math.PI / 180);
  const matrix = new THREE.Matrix4().makeTranslation(f.x, f.y, z).multiply(new THREE.Matrix4().makeScale(s, -s, s)).multiply(rot);
  return { matrix, z };
}

// Dungeon pieces (dungeon.place rows) as edit records. They use the fixture fields the
// editor works with: x, y (three.js z, i.e. -Y of dungeon.place), z (height) and a heading
// in degrees, turned the same way as a fixture's. Pieces tilted about any other axis keep
// that rotation in `axisAngle` and cannot be turned. `axisSign` remembers whether the row
// turns about +Z or -Z so saving writes it back the same way.
//
// dungeon.place angles turn the other way from a right-handed rotation about their axis:
// a piece is placed with R(axis, -angle). Only then do the pieces' portals (the openings
// marked in each NIF) meet their neighbours': 378 of 406 in Spindelhalla, all of them in
// Keltoi Fogou and Tepok's Mine, against 162, 76 and 61 the other way round.
export function pieceRecords(data) {
  return data.places.map((p) => {
    const [ax, ay, az] = p.axis;
    const len = Math.hypot(ax, ay, az);
    const flat = Math.abs(p.angle) < 1e-6 || len < 1e-8;
    const vertical = flat || Math.abs(az) / len > 0.9999;
    const sign = flat ? 1 : Math.sign(az);
    const heading = vertical ? (((THREE.MathUtils.radToDeg(p.angle) * sign) % 360) + 360) % 360 : 0;
    const r = {
      piece: true, id: p.line, line: p.line, file: data.chunks[p.chunk], name: data.chunks[p.chunk],
      x: p.x, y: -p.y, z: p.z, angle: heading, axisAngle: vertical ? null : { axis: p.axis, angle: p.angle }, axisSign: sign || 1,
      ground: false, scale: 100, collide: 1, radius: 0,
    };
    if (p.sun) r.sun = true; // dungeon.place column 8: a sun room (game/room-lights.js)
    r.original = { x: r.x, y: r.y, z: r.z, angle: r.angle };
    return r;
  });
}

// dungeon.place composes FLIP_Y, the translation and the rotation (see pieceRecords).
export function pieceMatrix(r) {
  if (r.deleted) return new THREE.Matrix4().makeScale(0, 0, 0);
  const rot = r.axisAngle
    ? new THREE.Matrix4().makeRotationAxis(new THREE.Vector3(...r.axisAngle.axis).normalize(), -r.axisAngle.angle)
    : new THREE.Matrix4().makeRotationZ(-THREE.MathUtils.degToRad(r.angle));
  return FLIP_Y.clone().multiply(new THREE.Matrix4().makeTranslation(r.x, -r.y, r.z)).multiply(rot);
}

// A skycity.prop row ({ x, y, z, angle, axis }) on its room's piece record: game1127 0x5524de attaches the prop's own
// node (translation x, y, z; rotation 0x463698(angle, axis)) to the room's placed node (+0xf4, the node carrying the
// skycity.place translation and rotation), so it composes after the piece's matrix, turned the same way.
export function skyPropMatrix(room, prop) {
  const len = Math.hypot(...prop.axis);
  const rot = len > 1e-8 && Math.abs(prop.angle) > 1e-9
    ? new THREE.Matrix4().makeRotationAxis(new THREE.Vector3(...prop.axis).normalize(), -prop.angle)
    : new THREE.Matrix4();
  return pieceMatrix(room).multiply(new THREE.Matrix4().makeTranslation(prop.x, prop.y, prop.z)).multiply(rot);
}

// The dungeon.place values of a piece record: position, then angle and axis.
export function pieceRow(r) {
  if (r.axisAngle) return { x: r.x, y: -r.y, z: r.z, angle: r.axisAngle.angle, axis: r.axisAngle.axis };
  return { x: r.x, y: -r.y, z: r.z, angle: THREE.MathUtils.degToRad(r.angle) * r.axisSign, axis: [0, 0, r.axisSign] };
}
