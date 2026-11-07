// game1127's extra texture passes on items and classic figure parts (server zone-viewer/texture-passes.ts says where
// they come from): gloss, bump, glow, detail and decal maps in the part's NiTexturingProperty, and an environment
// map (an NiTextureEffect, sphere-mapped). The engine renderer (renderer.js FRAG, `passOn`) does this arithmetic in
// GLSL, in the client's gamma space; these functions are its reference.
//
// An env-mapped item is drawn by Gamebryo's fixed-function pipeline (the client sets "Fig_NoShade", 0x48100a, so no
// figure shader is attached, 0x48127d): material ambient = diffuse = white, emissive 0.12 (0x48130c..0x481371).
// The stage order is the Gamebryo default shader's (NOT located in the DLL; inferred from the NiTexturingProperty
// map semantics and the real client's look: the water mace's metal head is near-white with sky-blue streaks, its
// green grip, where the gloss map is black, shows no reflection):
//   c  = base x dark x 2 detail, decal blended over by its alpha
//   c *= light (clamped; emissive 0.12 for an env-mapped item)
//   c += glow
//   c += env(sphere map of the reflected view, uv moved by the bump map's slope x [0.5 0; 0 0.5]) x gloss
export const ENV_ITEM_EMISSIVE = 0.12;
export const BUMP_MATRIX = [0.5, 0, 0, 0.5];

const sat = (v) => Math.min(1, Math.max(0, v));

// One pixel: every colour [r, g, b] 0..1 in gamma space; missing maps are left out. `light` is the clamped light.
/** @param {{ base: number[], light: number[], dark?: number[], detail?: number[], decal?: number[], glow?: number[], env?: number[], gloss?: number[] }} p */
export function passColour({ base, dark, detail, decal, light, glow, env, gloss }) {
  let c = base.slice(0, 3);
  if (dark) c = c.map((v, i) => v * dark[i]);
  if (detail) c = c.map((v, i) => v * 2 * detail[i]);
  if (decal) c = c.map((v, i) => v + (decal[i] - v) * (decal[3] ?? 1));
  c = c.map((v, i) => v * sat(light[i]));
  if (glow) c = c.map((v, i) => v + glow[i]);
  if (env) c = c.map((v, i) => v + env[i] * (gloss ? gloss[0] : 1));
  return c.map(sat);
}

// Sphere-map texture coordinates (Direct3D D3DTSS_TCI_SPHEREMAP / OpenGL GL_SPHERE_MAP) of a view-space normal
// `n` and view-space position `p` (camera looking down -z). v grows downwards in the image (row 0 at the top).
export function sphereMapUv(n, p) {
  const len = Math.hypot(...p) || 1;
  const u = p.map((x) => x / len);
  const d = u[0] * n[0] + u[1] * n[1] + u[2] * n[2];
  const r = u.map((x, i) => x - 2 * d * n[i]);
  const m = 2 * Math.sqrt(r[0] * r[0] + r[1] * r[1] + (r[2] + 1) * (r[2] + 1)) || 1;
  return [r[0] / m + 0.5, 0.5 - r[1] / m];
}

// The env-map offset from a height (bump) map: its slope (central differences, height 0..1 per texel) times the
// bump matrix, as D3DTOP_BUMPENVMAP perturbs the next stage's coordinates.
export function bumpOffset(left, right, up, down, matrix = BUMP_MATRIX) {
  const du = (right - left) * 0.5, dv = (down - up) * 0.5;
  return [matrix[0] * du + matrix[2] * dv, matrix[1] * du + matrix[3] * dv];
}

// Puts the passes on a material for the engine renderer: material.userData.enginePasses = { gloss, bump, glow,
// detail, decal, env, emissive }. `passes` = { maps: [{ skin, map }], env } (server objectPasses / figure passes);
// `load(name)` resolves a texture or null. Resolves once the textures are in. A dark map is left to engineDark.
export async function applyTexturePasses(material, passes, load, { item = false } = {}) {
  if (!passes) return;
  const want = (passes.maps ?? []).filter((m) => m.map !== 'dark');
  const loaded = await Promise.all([...want.map((m) => load(m.skin)), passes.env ? load(passes.env) : null]);
  const out = {};
  want.forEach((m, i) => { if (loaded[i] && !out[m.map]) out[m.map] = loaded[i]; });
  const env = passes.env ? loaded[want.length] : null;
  if (env) out.env = env;
  if (!Object.keys(out).length) return;
  // the fixed-function look of an env-mapped item: lit like a figure part plus the material's 0.12 emissive
  if (env && item) out.emissive = ENV_ITEM_EMISSIVE;
  material.userData = { ...material.userData, enginePasses: out, ...(env && item ? { figure: true } : {}) };
}
