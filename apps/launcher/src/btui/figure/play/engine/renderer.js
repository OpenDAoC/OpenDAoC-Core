// The engine's renderer: raw WebGL2 driven by the WebAssembly core (wasm.js). It draws the scene
// the game already builds, with the same render(scene, camera) / setSize / setPixelRatio calls
// as three.js's renderer, so the game can switch to it (`?engine=wasm`, see game/play.js) while
// the rest of the port happens.
//   per frame: the scene's visible meshes, instanced meshes, sprites and points are gathered;
//   the view-projection is multiplied and every bounding sphere culled in WebAssembly; the
//   opaque things are drawn first by render order, then the transparent ones back to front.
// Materials: lit (Lambert: hemisphere, sun and one point light) or unlit, with colour, texture,
// vertex colours, alpha test, opacity, additive blending, both sides, and linear fog. Depth is
// logarithmic so the whole view distance (to 600000 units) shares one depth buffer.
// The game's two three.js shader patches are ported here: the client's river water (builders.js, via
// material.userData.engineWater) and the near-ground terrain blend (terrain-detail.js, engineDetail).
// Not drawn: other ShaderMaterials and onBeforeCompile patches, and line widths other than 1.
// GPU skinning (figures, zone-viewer/figureanim.js `gpu`): a mesh with userData.gpuSkin = { palette, count } draws its
// bind-pose geometry (static skinIndex / skinWeight attributes) skinned in the vertex shader. Each render the palettes
// of the figures drawn are packed into one RGBA32F texture (3 texels an entry, 1024 texels a row; `ibone` = the
// figure's first texel), uploaded once, and opaque skinned meshes that share geometry content, material state and
// per-draw state are drawn as one instanced call (per instance: world matrix, bone base and, for figures, a block of
// their zone lights in the same texture; batchSkinned).
import { loadEngineWasm } from './wasm.js';
import { installGlStateCache } from './gl-cache.js';
import { wireframeEdges } from './wireframe.js';
import { FX_EMIT_GLSL, FX_ENTRY, FX_PARTICLE_GLSL, REC as FX_REC } from './fx-particles.js';

const VERT = `#version 300 es
precision highp float;
precision highp int;
in vec3 position;
in vec3 normal;
in vec2 uv;
in vec2 uv1;
in vec2 uv2;
in vec4 color;
in vec4 imat0; in vec4 imat1; in vec4 imat2; in vec4 imat3;
in vec3 icolor;
// GPU skinning (header): 4 palette entries and weights a vertex; ibone = the figure's first texel in boneTex (an
// instance attribute in a batch, a constant otherwise)
in vec4 skinIndex;
in vec4 skinWeight;
in float ibone;
// a batched figure's zone lights: 1 + the first texel of its block in boneTex (renderer lightBlock), 0 = the uniforms
in float ilight;
uniform bool skinned;
uniform highp sampler2D boneTex;
uniform mat4 model;
uniform mat4 view;
uniform mat4 proj;
uniform bool instanced;
uniform bool hasInstanceColor;
uniform int kind; // 0 mesh, 1 sprite, 2 points
uniform vec2 spriteScale;
uniform vec2 spriteCenter;
uniform float pointSize;
uniform mat3 uvTransform;
uniform int mapChannel; // which UV set the map reads (three.js's texture.channel)
uniform float logDepthFC;
// conservative depth (VERT_CD): the longest edge of the triangles round each vertex (object units), for a draw with
// spanOn (renderer spanAttr)
in float spanE;
uniform bool spanOn;
// game1127's WaveShader (0x5721b6, vs at 0x934600) on Classic river water: height - mask x (5 sin(0.02 x + pi t) +
// 5 sin(0.02 y + pi t)), mask = uv1.x (0 on the banks and ends); wWave 1 = on (zone-viewer/builders.js buildWater)
uniform float wWave;
uniform float wTime;
out vec3 vNormal;
out vec2 vUv;
out vec4 vColor;
out vec3 vView;
out float vFragDepth;
out vec3 vInstanceColor;
out vec3 vWorld;
out vec2 vUv0;
out vec2 vUv1;
out vec2 vUv2;
// Classic (game1127) world and figure lighting, computed PER VERTEX as game1127 does: the world (terrain, fixtures,
// keeps) is drawn by Direct3D's fixed-function vertex pipeline (D3DRS_LIGHTING on, no vertex shader: the terrain's
// splat pixel shader multiplies by v0, its FFP vertex colour) and figures by vs_1_1 programs (vs_SkinBody etc.) that
// write oD0. Both clamp the colour to [0, 1] per vertex; the rasteriser interpolates it (Gouraud) and the texture is
// modulated per pixel. vLitF is the light for the front face, vLitB for the back (normal flipped; the per-pixel rule
// flipped it with gl_FrontFacing). The uniforms are shared with the fragment shader (same names, same precision).
out vec3 vLitF;
out vec3 vLitB;
uniform bool classic;
uniform bool lit;
uniform bool figure;
uniform bool terrainLit;
uniform bool terrainShade; // the terrain carries its shadow.pcx shade as vertex colours (zone-viewer/builders.js)
uniform bool vcLight;
uniform int vertexColorSize;
uniform vec3 classicAmbient;
uniform vec3 classicSun;
uniform vec3 sunDir;
uniform vec3 figureSunDir;
uniform vec3 pointColor;
uniform vec3 pointPos;
uniform float pointRange;
uniform bool playerLightOn;
uniform vec3 playerLightPos;
// the zone's point lights for this draw (game/zone-lights.js; renderer zoneLightList): view-space position, colour x
// dimmer (gamma), attenuation (constant, linear, quadratic). Figures: the player light is in their 3 nearest unless
// zlNoPlayer.
uniform int zlN;
uniform vec3 zlPos[6];
uniform vec3 zlCol[6];
uniform vec3 zlAtt[6];
uniform bool zlNoPlayer;
// a zone fixture's own lights (nifmesh nifLights, geometry.userData.nifLights: the NIF's NiDirectionalLights /
// NiPointLights on its effect lists, game1127 0x68f0a0): in the mesh's space, xyz = direction (w 0, the light travels
// along it) or position (w 1); colour = diffuse x dimmer (gamma); nlAmb = its NiAmbientLights (into D3DRS_AMBIENT)
uniform int nlN;
uniform vec4 nlVec[4];
uniform vec3 nlCol[4];
uniform vec3 nlAtt[4];
uniform vec3 nlAmb;
vec3 nlView[4]; // nlVec in view space (main)
uniform float passEmissive;
uniform vec3 emissive;
uniform vec3 diffuse;
uniform vec3 ambientMat; // the material's ambient colour (sRGB; nifmesh userData.classicMat), D3DMATERIAL9.Ambient
uniform int vcSource; // vertex colour source: 0 ignore, 1 emissive, 2 ambient + diffuse (D3DMCS_COLOR1)
uniform int vcLighting; // 0 emissive only (LIGHTING_E), 1 emissive + ambient + diffuse (E_A_D)
// a classic tree's light normal (material.userData.classicNormal, scene space): the real client lights a classic tree
// trunk flat across its width, as world up does (measured, Cotswold real-80); game/world.js classicTreeMaterial,
// docs/game-parity.md 'Classic tree light'
uniform bool fixedNormalOn;
uniform vec3 fixedNormal;
// NiBillboardNode::Display (game1127 0x68bda0; engine/billboard.js has the same in JS, with the notes): a mesh under a
// billboard node turns that node's world matrix to the camera. bbInner = the mesh's transform below the node, so the
// node's world matrix is m x bbInnerInv; -1 = no billboard.
uniform int bbMode;
uniform mat4 bbInner;
uniform mat4 bbInnerInv;
// classic fog: D3D vertex fog (game1127 0x47d36a sets the world NiFogProperty to FOG_RANGE_SQ, which 0x6aaa50 turns
// into FOGVERTEXMODE LINEAR + RANGEFOGENABLE: per vertex, by the distance from the eye, interpolated)
uniform float fogNear;
uniform float fogFar;
out float vFog;
// Effect batches (game/effectbatch.js; draw() fxInst): every live instance of one effect shape (1) or particle system
// (2) in one instanced draw. Each instance's entry is 8 texels of the RGBA32F entry texture fxData (fxEntryTexture):
// its world matrix (0-3; the batch's model matrix is only its sort place), [opacity | the particle clock] (4) and the
// dark / detail / glow stages' UV transforms (5-7: tu, tv, ou, ov, the NiUVControllers'). A shape's opacity and fx
// UVs go to the fragment shader as vFxOp / vFxUv*; a particle is drawn from its record (imat0..3, icolor = entry,
// flags; engine/fx-particles.js) on the camera-facing quad of the CPU path (game/nifeffect.js updateParticles). Mode 3
// (analytic emission, fx-particles.js FX_EMIT_GLSL): instance i is slot i % fxeSlots of entry fxBase + i / fxeSlots,
// its particle's record made from the entry's clock, seed, births so far and its ring of birth steps (texels after the
// entries); a slot without a live particle is a zero-size quad.
uniform int fxInst;
uniform int fxBase;
uniform int fxSet[3];
uniform highp sampler2D fxData;
flat out float vFxOp;
// an effect shape's NiMaterialColorController emissive (linear; w 1 when it has one, else the material's): texel 4 yzw
// of its entry, each + 1 (0 = none)
flat out vec4 vFxEm;
vec4 fxEm = vec4(0.0);
// and its ambient (sRGB, texel 13) / diffuse (linear, texel 14) colour controllers (w 1 when animated): the material's
// colours the vertex light reads (matAmb / matDif, set from the uniforms at the top of main)
flat out vec4 vFxDif;
vec3 matAmb, matDif;
out vec2 vFxUv0;
out vec2 vFxUv1;
out vec2 vFxUv2;
vec4 fxTexelAt(int i) { return texelFetch(fxData, ivec2(i % 1024, i / 1024), 0); }
vec4 fxTexel(int ent, int k) { return fxTexelAt(ent * 16 + k); } // 16 texels an entry (effectbatch.js ENTRY)
mat4 fxEntryWorld(int ent) { return mat4(fxTexel(ent, 0), fxTexel(ent, 1), fxTexel(ent, 2), fxTexel(ent, 3)); }
// a stage's affine (two rows: u' = a u + b v + c, v' = d u + e v + f; game/nifcontrollers.js stageAffine) of its set
vec2 fxStageUv(vec4 r0, vec4 r1, int set) { vec2 u = set == 1 ? uv1 : set == 2 ? uv2 : uv; return vec2(dot(r0.xyz, vec3(u, 1.0)), dot(r1.xyz, vec3(u, 1.0))); }
float fxSrgbToLinear(float c) { return c < 0.04045 ? c * 0.0773993808 : pow(c * 0.9478672986 + 0.0521327014, 2.4); }
${FX_PARTICLE_GLSL}
${FX_EMIT_GLSL}
mat4 billboardWorld(mat4 W) {
  vec3 a = W[0].xyz, b = W[1].xyz, c = W[2].xyz;
  float s = length(a);
  a /= s; b /= s; c /= s;
  vec3 p = W[3].xyz;
  mat3 Rv = transpose(mat3(view)); // the camera's world rotation: right, up, back
  vec3 C = -(Rv * view[3].xyz), D = -Rv[2], U = Rv[1];
  int mode = bbMode;
  if (mode == 3 || mode == 4) {
    // 0x68bbf0: the camera frame turned the shortest way so that -D points from the node to the eye
    vec3 f = C - p;
    if (dot(f, f) < 0.001) return W;
    f = normalize(f);
    float dt = dot(f, -D);
    if (dt < 0.999999) {
      vec3 ax = cross(-D, f);
      float l = length(ax);
      if (l > 1e-6) {
        ax /= l;
        float an = acos(clamp(dt, -1.0, 1.0));
        U = U * cos(an) + cross(ax, U) * sin(an) + ax * dot(ax, U) * (1.0 - cos(an));
      }
      D = -f;
    }
  }
  mat3 Wt = transpose(mat3(a, b, c));
  vec3 d = Wt * D, u = Wt * U, r = cross(d, u);
  vec3 c0, c1, c2;
  if (mode == 0 || mode == 3) {
    float l = length(vec2(r.y, u.y));
    if (l <= 1e-6) { c0 = -r; c1 = -u; c2 = -d; }
    else { float k = u.y / l, n = -r.y / l; c0 = r * k + u * n; c1 = u * k - r * n; c2 = -d; }
  } else if (mode == 1) {
    vec3 e = Wt * (C - p) / s;
    float l = length(e.xz);
    if (l < 1e-12) return W;
    c0 = vec3(e.z, 0.0, -e.x) / l; c1 = vec3(0.0, 1.0, 0.0); c2 = vec3(e.x, 0.0, e.z) / l;
  } else if (mode == 2 || mode == 4) {
    c0 = r; c1 = u; c2 = -d;
    if (mode == 2) s = clamp(distance(p, C) / 320.0, 1.0, 2.0); // game1127: the rigid mode's scale
  } else return W;
  mat3 R = mat3(a, b, c) * mat3(c0, c1, c2);
  return mat4(vec4(R[0] * s, 0.0), vec4(R[1] * s, 0.0), vec4(R[2] * s, 0.0), vec4(p, 1.0));
}
vec3 vLinearToSrgb(vec3 c) { return mix(c * 12.92, 1.055 * pow(c, vec3(1.0 / 2.4)) - 0.055, step(0.0031308, c)); }
vec4 boneRow(int i) { return texelFetch(boneTex, ivec2(i & 1023, i >> 10), 0); }
// sum of weight x palette entry (3 rows) x vertex; the normal by the rows' 3x3 (figureanim.js skinVertices)
void skinVertex(inout vec3 p, inout vec3 n) {
  int base = int(ibone + 0.5);
  vec4 P = vec4(p, 1.0);
  vec3 sp = vec3(0.0), sn = vec3(0.0);
  for (int k = 0; k < 4; k++) {
    float w = skinWeight[k];
    if (w == 0.0) continue;
    int r = base + int(skinIndex[k] + 0.5) * 3;
    vec4 r0 = boneRow(r), r1 = boneRow(r + 1), r2 = boneRow(r + 2);
    sp += w * vec3(dot(r0, P), dot(r1, P), dot(r2, P));
    sn += w * vec3(dot(r0.xyz, n), dot(r1.xyz, n), dot(r2.xyz, n));
  }
  p = sp;
  n = sn;
}
vec3 classicVertexLight(vec3 n, vec3 p, vec4 vc) {
  vec3 light = classicAmbient + classicSun * max(dot(n, sunDir), 0.0);
  vec3 pointLit = vec3(0.0);
  if (pointRange > 0.0) {
    vec3 toP = pointPos - p;
    float d = length(toP);
    pointLit = vLinearToSrgb(pointColor) * max(dot(n, toP / max(d, 1e-4)), 0.0) * clamp(1.0 - d / pointRange, 0.0, 1.0);
  }
  // figures: oD0 = clamp01(ambient + sun N.L + each point light clamped), no emissive, no x2
  // (game1127 vs_MaterialEnvShader1x / vs_SkinBody, constants 0x4a9906)
  if (figure) {
    // its zone lights, ambient and sun: the draw's uniforms, or in a batch the instance's block (ilight; the same
    // values: lightBlock writes what zoneLightList would set)
    int zb = int(ilight + 0.5) - 1;
    int zN = zlN;
    bool zNoPlayer = zlNoPlayer;
    vec3 zAmb = classicAmbient, zSun = classicSun;
    if (zb >= 0) {
      vec4 zh = boneRow(zb);
      zN = int(zh.x + 0.5);
      zNoPlayer = zh.y > 0.5;
      zAmb = boneRow(zb + 1).xyz;
      zSun = boneRow(zb + 2).xyz;
    }
    // the player's light is one of the figure shader's point lights (each clamped): ((0.5 N.L + 0.5)^2 * 0.9 + 0.1)
    // * colour / attenuation (vs_SkinBody point term)
    vec3 fpl = vec3(0.0);
    if (playerLightOn && !zNoPlayer) {
      vec3 toL = playerLightPos - p;
      float d = max(length(toL), 1e-3);
      float lam = 0.5 * dot(n, toL / d) + 0.5;
      // attenuation as the figure programs get it: factors (0, 0.006, 0), linear only (live constants, docs
      // game-parity 'Figure lighting'). MEASURED 2026-10-12 (Mularn real-90, hour 10.81): with the world light's
      // 6.78e-6 d^2 term the troll 1200 from the player was 0.85-0.89 of the real one (R lowest: the white light
      // missing on a blue ambient); linear only predicts the gap (+0.1 light at d 1200).
      fpl = min(vec3(2.0 * (lam * lam * 0.9 + 0.1) / (0.006 * d)), vec3(1.0));
    }
    // the zone's lights among the figure's 3 nearest (0x4a9906): the same term, each clamped
    for (int i = 0; i < 6; i++) {
      if (i >= zN) break;
      vec3 lPos = zlPos[i], lCol = zlCol[i], lAtt = zlAtt[i];
      if (zb >= 0) { int r = zb + 3 + i * 3; lPos = boneRow(r).xyz; lCol = boneRow(r + 1).xyz; lAtt = boneRow(r + 2).xyz; }
      vec3 toL = lPos - p;
      float d = max(length(toL), 1e-3);
      float lam = 0.5 * dot(n, toL / d) + 0.5;
      fpl += min(lCol * (lam * lam * 0.9 + 0.1) / max(lAtt.x + lAtt.y * d + lAtt.z * d * d, 1e-6), vec3(1.0));
    }
    vec3 flight = vec3(passEmissive) + zAmb + zSun * max(dot(n, figureSunDir), 0.0);
    return clamp(flight + min(pointLit, vec3(1.0)) + fpl, 0.0, 1.0);
  }
  // The world (gspWorld, terrain and fixtures) under the scene root's material: ambient = diffuse = 1, emissive
  // 0.0625 (game1127 0x45213f..0x4521be), no x2, plus the player's light 0x20892d4 (white, dimmer 2, 128 above the
  // player, attenuation 1 / (0.006 d + 6.78e-6 d^2); 0x47d455 / 0x43e849 / 0x47cfb9).
  // MEASURED 2026-10-10: night grass far from the player = (0.62, 0.61, 0.84) of its texture, exactly
  // 0.0625 + night ambient (0.42, 0.42, 0.67) + sun 0.2 N.L; the baked shadow.pcx value (255 there) does NOT reach
  // the light (it would saturate), so terrain takes the root's 0.0625. Fixtures with their own NIF material
  // use its emissive instead.
  vec3 pl = vec3(0.0);
  if (playerLightOn) {
    vec3 toL = playerLightPos - p;
    float d = max(length(toL), 1e-3);
    pl = vec3(2.0 * max(dot(n, toL / d), 0.0) / (0.006 * d + 6.78e-6 * d * d));
  }
  // the zone's point lights (lights.csv) of the draw's cell: D3D point lights, colour x N.L / (a0 + a1 d + a2 d^2),
  // attenuation not clamped, range 1.8e19 (0x68ec50); added to the diffuse sum like the player's light
  for (int i = 0; i < 6; i++) {
    if (i >= zlN) break;
    vec3 toL = zlPos[i] - p;
    float d = max(length(toL), 1e-3);
    pl += zlCol[i] * max(dot(n, toL / d), 0.0) / max(zlAtt[i].x + zlAtt[i].y * d + zlAtt[i].z * d * d, 1e-6);
  }
  // the fixture's own lights (nlVec): D3D directional (N.-Direction) and point lights, in the same diffuse sum
  for (int i = 0; i < 4; i++) {
    if (i >= nlN || terrainLit) break;
    if (nlVec[i].w < 0.5) { pl += nlCol[i] * max(dot(n, -nlView[i]), 0.0); continue; }
    vec3 toL = nlView[i] - p;
    float d = max(length(toL), 1e-3);
    pl += nlCol[i] * max(dot(n, toL / d), 0.0) / max(nlAtt[i].x + nlAtt[i].y * d + nlAtt[i].z * d * d, 1e-6);
  }
  if (terrainLit) {
    // vcl: the vertex colour is the material's ambient/diffuse (grass tufts), it scales the light. The ground's own
    // vertex colour (s, s, s), s = shadow.pcx / 255 (terrainShade), does the same: the scene root's
    // NiVertexColorProperty is SOURCE_AMB_DIFF once a zone is lit (0x491b13), so v0 = min(1, 0.0625 + s (ambient +
    // sun N.L + player light)). MEASURED 2026-10-11 (Cotswold, real-51.png 14:56): the hill below the ridge east of
    // the farmhouse (s 197-245) and the far hill beside it (s 189) were 0.84 / 0.76 of ours with s left out, 0.99 /
    // 1.00 with it; at s = 255 (the night measurement above, most open ground) nothing changes.
    bool vcl = vcLight && vertexColorSize >= 3;
    vec3 mat = vcl ? vc.rgb : (terrainShade ? vc.rgb : vec3(1.0));
    return min(vec3(1.0), vec3(0.0625) + (light + pl + pointLit) * mat);
  }
  // Fixtures and keeps: Direct3D fixed function (game1127's Gamebryo renderer 0x68f380 / 0x68f0a0):
  //   colour = clamp(Emissive + Ambient x D3DRS_AMBIENT + Diffuse x sum(light diffuse x N.L x attenuation))
  // - D3DRS_AMBIENT is the sum of the ambient lights in the mesh's effect list, clamped to 1 per channel (0x68f251);
  //   every other light gets ONE D3D slot (0x68f1a0: the light's own index, so a light listed twice is lit once).
  //   Outdoors (mode 1) the sun 0x20892c8, the ambient light 0x20892cc and the player light 0x20892d4 hang on
  //   gspObjects, the root of the object quadtree (0x47cd84 / 0x47cf81 / 0x47d22e; castles and fixtures sit under
  //   its nodes, 0x57ffbe -> 0x580019 tables 0x2457418 / 0x2457738), and on nothing below it: each counts once.
  //   (0x54f681 / 0x54f6a5 attach them to the nodes of the [0xc939dc] map, mode 3, not to outdoor zones.)
  // - The material: the scene root carries a NiVertexColorProperty that 0x491b13 sets to SOURCE_AMB_DIFF /
  //   LIGHTING_E_A_D, which every mesh without its own inherits: a mesh WITH vertex colours takes them as its
  //   ambient and diffuse colour (D3DMCS_COLOR1, 0x68f44d) and its NIF ambient / diffuse are unused; without vertex
  //   colours D3D falls back to the material. SOURCE_EMISSIVE takes them as the emissive colour (0x68f475);
  //   LIGHTING_E with SOURCE_EMISSIVE switches the light off (the vertex colour is drawn as is, 0x68f51c), otherwise
  //   LIGHTING_E enables no lights and no ambient (0x68f3e6: +0x3c = 0 skips both in 0x68f0a0).
  // MEASURED 2026-10-11 (Caer Renaris, real-35 vs web-35, 10:00, keep walls white vertex colours, NIF ambient =
  // diffuse 0.588): this rule (= A + sun N.L + player light) gives real / ours 1.01/1.01/1.03 on the gate wall,
  // 1.00/1.00/1.01 on the long wall's upper half and 0.99/0.99/1.00 on the buttress; the old fit 0.588 x (2 (A +
  // sun N.L) + player light) gave 1.00, 0.90 and 0.90 (the player light was 0.588 of the real one, the ambient 1.18x).
  vec3 em = vLinearToSrgb(max(fxEm.w > 0.5 ? fxEm.xyz : emissive, 0.0));
  vec3 dif = vLinearToSrgb(max(matDif, vec3(1e-4)));
  vec3 aMat = matAmb;
  bool hasVc = vertexColorSize >= 3;
  vec3 vcs = hasVc ? vLinearToSrgb(clamp(vc.rgb, 0.0, 1.0)) : vec3(1.0);
  if (hasVc && vcSource == 1) {
    if (vcLighting == 0) return vcs;
    em = vcs;
  }
  if (hasVc && vcSource == 2) { aMat = vcs; dif = vcs; }
  if (vcLighting == 0) return min(vec3(1.0), em);
  return min(vec3(1.0), em + aMat * min(classicAmbient + nlAmb, vec3(1.0)) + dif * (classicSun * max(dot(n, sunDir), 0.0) + pl + pointLit));
}
#ifdef CONSERVATIVE_DEPTH
// Early depth test with the logarithmic depth (VERT_CD / FRAG_CD). The fragment shader still writes the exact
// log2(1 + w) depth, declared depth_greater (EXT_conservative_depth), so the rasterised depth only has to be a LOWER
// bound of it for the hardware to reject hidden fragments before shading them (a plain gl_FragDepth write turns that
// test off for every fragment it draws). The depth buffer gets the same values as before, so the picture is the same.
// log2(1 + w) is convex in 1 / w, which the rasteriser interpolates linearly, so the plane through the vertices' exact
// values lies ABOVE it. Each vertex knows E, the longest edge round it (spanE, object units, times the length of w's
// gradient in object space): every triangle it is in has its w within [w - E, w + E]. Three cases:
//  1. w > 2E: the exact value less the largest gap of a chord of log2 over the ratio r = (w + E) / (w - E),
//     log2(t) - (t - 1) log2(r) / (r - 1) with t = (r - 1) / ln r (r < 3: under 0.22 of a binary order);
//  2. E < w <= 2E: the value at w - E, below every point of its triangles;
//  3. otherwise (or not a plain mesh: skinned, effect batch, billboard, sprite, waves): ~0, which never rejects.
// A triangle with a case-1 vertex has all its w above E >= 1, so its other vertices sit at least 0.4 of an order
// below their exact values, more than the chord's gap; one without lies below its nearest point; only all-case-3
// triangles can reach behind the camera, and their constant depth is right whatever the clipping. The old
// projection's near / far planes clip as before through gl_ClipDistance (this z no longer does).
void conservativeDepth(mat4 m) {
  vec4 p = gl_Position;
  gl_ClipDistance[0] = p.z + p.w;
  gl_ClipDistance[1] = p.w - p.z;
  float w = p.w, d = 1e-6;
  if (spanOn && kind == 0 && !skinned && fxInst == 0 && bbMode < 0 && wWave <= 0.0) {
    mat4 pm = proj * view * m;
    float E = max(spanE * length(vec3(pm[0][3], pm[1][3], pm[2][3])) * 1.001, 1.0);
    float lf = logDepthFC * 0.5;
    if (w > 2.0 * E) {
      float r = (w + E) / (w - E), G;
      if (r < 1.05) G = (r - 1.0) * (r - 1.0) * 0.18034; // (r - 1)^2 / (8 ln 2), the second-derivative bound
      else { float lr = log2(r), t = (r - 1.0) / (lr * 0.69314718); G = log2(t) - (t - 1.0) * lr / (r - 1.0); }
      d = (log2(1.0 + w) - G) * lf - 4e-6;
    } else if (w > E) d = log2(1.0 + w - E) * lf - 4e-6;
    d = max(d, 1e-6);
  }
  gl_Position.z = (2.0 * d - 1.0) * w;
}
#endif
void main() {
  mat4 m = model;
  if (instanced) m = model * mat4(imat0, imat1, imat2, imat3);
  vec3 fxPos = position;
  vec3 fxNrm = normal;
  vec4 fxCol = color;
  vFxOp = 1.0;
  vFxUv0 = uv; vFxUv1 = uv; vFxUv2 = uv;
  matAmb = ambientMat; matDif = diffuse;
  vFxDif = vec4(0.0);
  vec2 fxBaseUv = vec2(0.0);
  bool fxBaseOn = false;
  if (fxInst == 1) {
    int ent = fxBase + gl_InstanceID;
    m = fxEntryWorld(ent);
    vec4 t4 = fxTexel(ent, 4);
    vFxOp = t4.x;
    if (t4.y >= 1.0) fxEm = vec4(t4.yzw - 1.0, 1.0);
    // the stages (texels 5-12, two each): base (its set is the map's channel), dark, detail, glow
    fxBaseUv = fxStageUv(fxTexel(ent, 5), fxTexel(ent, 6), mapChannel);
    fxBaseOn = true;
    vFxUv0 = fxStageUv(fxTexel(ent, 7), fxTexel(ent, 8), fxSet[0]);
    vFxUv1 = fxStageUv(fxTexel(ent, 9), fxTexel(ent, 10), fxSet[1]);
    vFxUv2 = fxStageUv(fxTexel(ent, 11), fxTexel(ent, 12), fxSet[2]);
    vec4 ta = fxTexel(ent, 13), td = fxTexel(ent, 14);
    if (ta.w > 0.5) matAmb = ta.xyz;
    if (td.w > 0.5) { matDif = td.xyz; vFxDif = vec4(td.xyz, 1.0); }
  } else if (fxInst >= 2) {
    int ent;
    vec4 r0, r1, r2, r3;
    float pflags, pclock;
    bool alive = true;
    if (fxInst == 2) {
      ent = fxBase + int(icolor.x + 0.5);
      r0 = imat0; r1 = imat1; r2 = imat2; r3 = imat3; pflags = icolor.y; pclock = fxTexel(ent, 4).x;
    } else {
      int e = gl_InstanceID / fxeSlots;
      ent = fxBase + e;
      alive = fxEmit(ent, gl_InstanceID - e * fxeSlots, r0, r1, r2, r3, pflags, pclock);
    }
    m = fxEntryWorld(ent);
    vec3 pp; float h; float ang; vec4 pc;
    fxParticle(r0, r1, r2, r3, pflags, pclock, pp, h, ang, pc);
    if (!alive) h = 0.0;
    // the camera's right, up and view axes in the particles' frame; the quad's half axes turned by the angle
    mat3 inv = inverse(mat3(m));
    mat3 Rv = transpose(mat3(view));
    vec3 R = normalize(inv * Rv[0]), U = normalize(inv * Rv[1]);
    fxNrm = normalize(inv * Rv[2]);
    float ca = cos(ang) * h, sa = sin(ang) * h;
    vec3 rx = R * ca + U * sa, ux = U * ca - R * sa;
    fxPos = pp + (uv.x * 2.0 - 1.0) * rx + (1.0 - 2.0 * uv.y) * ux;
    fxCol = vec4(fxSrgbToLinear(pc.r), fxSrgbToLinear(pc.g), fxSrgbToLinear(pc.b), pc.a);
  }
  if (bbMode >= 0) m = billboardWorld(m * bbInnerInv) * bbInner;
  vec4 mv;
  vec3 pos = fxPos;
  vec3 nrm = fxNrm;
  if (skinned) skinVertex(pos, nrm);
  if (wWave > 0.0) {
    vec4 wp = m * vec4(position, 1.0);
    pos.y -= wWave * uv1.x * (5.0 * sin(0.02 * wp.x + 3.14159265 * wTime) + 5.0 * sin(0.02 * wp.z + 3.14159265 * wTime));
  }
  if (kind == 1) {
    mv = view * m * vec4(0.0, 0.0, 0.0, 1.0);
    mv.xy += (position.xy - (spriteCenter - vec2(0.5))) * spriteScale;
  } else {
    mv = view * m * vec4(pos, 1.0);
  }
  vView = mv.xyz;
  vWorld = (m * vec4(pos, 1.0)).xyz;
  vUv0 = uv;
  vUv1 = uv1;
  vUv2 = uv2;
  vNormal = normalize(mat3(view) * (fixedNormalOn ? fixedNormal : mat3(m) * nrm));
  vUv = fxBaseOn ? fxBaseUv : (uvTransform * vec3(mapChannel == 1 ? uv1 : mapChannel == 2 ? uv2 : uv, 1.0)).xy;
  vColor = fxCol;
  vFxEm = fxEm;
  vInstanceColor = hasInstanceColor ? icolor : vec3(1.0);
  vLitF = vec3(1.0);
  vLitB = vec3(1.0);
  if (classic && lit) {
    for (int i = 0; i < 4; i++) {
      if (i >= nlN) break;
      nlView[i] = nlVec[i].w < 0.5 ? normalize(mat3(view) * (mat3(m) * nlVec[i].xyz)) : (view * m * vec4(nlVec[i].xyz, 1.0)).xyz;
    }
    // Direct3D's fixed-function light (and the figure vertex programs) is one colour per vertex for both faces: no
    // two-sided lighting, a back face shows its front normal's light. MEASURED 2026-10-11 (Caer Renaris, real-56) with
    // the NIF normals and range fog: trees / moss 0.95-1.07 (row 'Classic tree light').
    vLitF = classicVertexLight(vNormal, vView, fxCol);
    vLitB = vLitF;
  }
  gl_Position = proj * mv;
  vFog = clamp((length(mv.xyz) - fogNear) / max(fogFar - fogNear, 1.0), 0.0, 1.0);
  // A figure's vertex program writes its own oFog, which D3D uses in place of the fixed-function fog: exponential in
  // the eye distance, oFog = exp(-d x fogParams.w), fogParams.w = depth / (far - near) = (far - start) / (far - 10)^2
  // (0x48a79b; every vs_Material* / vs_Skin* program; figure-shading.js figureFog). So figures haze at any distance:
  // Mularn (amount 60) ~7 % at 2000. MEASURED 2026-10-12 (live3): without it every dyed part read too saturated.
  if (classic && figure) vFog = 1.0 - exp(-length(mv.xyz) * max(fogFar - fogNear, 0.0) / max((fogFar - 10.0) * (fogFar - 10.0), 1.0));
  if (kind == 2) gl_PointSize = pointSize;
#ifdef CONSERVATIVE_DEPTH
  conservativeDepth(m);
#endif
  vFragDepth = 1.0 + gl_Position.w;
}`;

const FRAG = `#version 300 es
precision highp float;
precision highp int;
in vec3 vNormal;
in vec2 vUv;
in vec4 vColor;
in vec3 vView;
in float vFragDepth;
in vec3 vInstanceColor;
in vec3 vWorld;
in vec2 vUv0;
in vec2 vUv1;
in vec2 vUv2;
in vec3 vLitF; // classic light per vertex (vertex shader classicVertexLight)
in vec3 vLitB;
in float vFog; // classic: the D3D vertex fog factor (vertex shader)
uniform vec3 cameraPos;
// an item colour (armour dye, tints.csv; hair tint): game1127's tint material (figure-shading.js figureTint). The
// texel keeps its own colour by mask = sat(dot(texel, tintMask)) and takes texel x tint for the rest, in gamma space.
uniform bool tintOn;
uniform vec3 tint;
uniform vec4 tintMask;
uniform float tintBias; // added to the mask: 0.5 on a fig3 head (ps_HeadMaterialShader1x tints by sat(0.5 - t.a))
// a vampiir's 'Pale' part (ps_MaterialPaleShader1x 0x9307a8 / ps_HeadMaterial[Decal]PaleShader1x 0x92f798 / 0x92eee0):
// the texel's colour becomes t.g x tint + sat(1.5 t.g), no mask (figure-shading.js paleShade)
uniform bool tintPale;
// a figure part: lit as game1127's figure vertex programs light it (figure-shading.js figureLight)
uniform bool figure;
// game1127 terrain lighting (game/terrain-light.js): the ground's own fixed-function light with the player's light
uniform bool terrainLit;
// the vertex colour is the material's ambient/diffuse (NiVertexColorProperty AMB_DIF): it scales the light, not the
// texture (game/grass.js tufts; classic terrainLit path only)
uniform bool vcLight;
// fades out from fadeRange.x to fadeRange.y units from fadeCenter (view space; game/grass.js, game1127 0x5987fd)
uniform bool fadeOn;
uniform vec3 fadeCenter;
uniform vec2 fadeRange;
uniform bool playerLightOn;
uniform vec3 playerLightPos; // view space
uniform bool emblem;
uniform bool hasInsignia;
uniform bool insigniaUv2; // the symbol on UV set 2 (Catacombs cloaks, mobs.js loadFig3) instead of 1
uniform bool emblemStage; // fixed-function stages (an effect's 'emblem' node, moneffects applyEffectEmblem): the pattern not doubled
// a NiTexturingProperty dark map (material.userData.engineDark: a monster part's 'Multi' skin, server figures.ts
// multi): the texel is multiplied by it, read on UV set 0 or 1 (darkChannel)
uniform bool darkOn;
uniform int darkChannel;
uniform bool darkSrgb;
uniform sampler2D darkMap;
// an effect NIF's maps (game/moneffects.js, material.userData.engineFx): the dark, detail and glow maps each read their
// own UV set (fxSet) through their own transform (fxXf: the NiUVControllers' scrolling and tiling)
uniform bool fxOn; // an effect NIF's stages (the stage alpha rules below; material.userData.engineFx)
uniform bool fxUvOn; // its stage transforms (also a zone fixture's animated / transformed stages: engineFx.uvOnly)
uniform int fxSet[3];
uniform mat3 fxXf[4]; // base (also the uvTransform when fxOn), dark, detail, glow
flat in vec4 vFxDif; // an effect batch instance's animated diffuse (linear), w 1
// an item's or figure part's extra texture passes (material.userData.enginePasses, engine/texture-passes.js): bit 0
// gloss, 1 bump, 2 env, 3 glow, 4 detail, 5 decal. A part with them draws no terrain layers, so the maps borrow the
// terrain layer samplers (texture units 2-7): WebGL2 promises only 16 fragment samplers and all 16 are declared.
uniform int passOn;
uniform int passUv; // the maps' UV set (game1127 builds them on set 1; a mesh with one set reads set 0; 2: uv2)
uniform bool envFlip; // the env map was uploaded bottom row first
uniform bool figureMatColour; // an untextured, env-mapped figure part keeps its NIF material colour (mobs.js)
uniform float passEmissive; // an env-mapped item's material emissive (0.12), added to the figure light
#define glossMap dLayer[0]
#define bumpMap dLayer[1]
#define envMap dLayer[2]
#define glowMap dLayer[3]
#define detailMap dLayer[4]
#define decalMap dLayer[5]
uniform sampler2D emblemPattern;
uniform sampler2D emblemInsignia;
// game1127's projected sun shadows over the terrain (game/projected-shadow.js): world -> shadow texture uv per map
// (shadowMat: the 640 map round the player; shadowMat2: the 2500 static map, when shadowMaps is 2), the maps side by
// side in one texture, white with the casters in (1 - darkness) grey; the darker of the two multiplies the lit,
// textured ground (before the fog). The terrain draws no emblem, so the texture borrows the emblem symbol's unit.
uniform bool shadowOn;
uniform mat4 shadowMat;
uniform mat4 shadowMat2;
uniform int shadowMaps;
#define shadowMap emblemInsignia
// A figure near the player takes the STATIC (2500) map: 0x43075e lists the figures within 1500, 0x57385a hangs the
// static map's texture effect (0x5746e0 = [0xf841a0]) on them, and their programs switch to the shadow variants
// (0x4a9cba): ps_BodyShaderShadow (0x929be8) = tex t0 x tex t1 x v0, the texel times the projected map times the
// light; vs_SkinShadowBody (0x92c0e8) projects the world position into oT1 (rows c8 / c9 + c10). Figures draw no
// terrain layers, and the emblem symbol holds the unit shadowMap borrows, so the map is bound on dLayer[6] (unit 8).
uniform bool figureShadow;
#define figureShadowMap dLayer[6]
// the client's water (zone-viewer/builders.js buildWater)
uniform bool water;
uniform sampler2D wMap;
uniform float wTime;
uniform float wScroll; // the texture's v scroll: flow x 0.001 per second, wrapped (0x56a772 / WaveShader oT0)
uniform bool wReflect; // Reflective water (user.dat [water] item1 = 0, mode 2: 0x5612de, 0x561760)
uniform vec4 wBumpM; // the rotating bump matrix (0x56159d): m00, m01, m10, m11
uniform vec3 wTint; // TFACTOR: the sky's water colour (gamma)
uniform vec2 wViewport;
uniform float clipBelow; // the reflection pass: drop what lies under the mirror plane
#define wBump dLayer[0]
#define wRefl dLayer[1]
// the near-ground terrain blend (game/terrain-detail.js)
uniform int dLayers;
uniform int dClamp; // bit i: layer i is not tileable (CLAMP addressing)
uniform sampler2D dLayer[8];
uniform sampler2D dWeights[3];
uniform vec4 dXform[8]; // layer uv = vUv0 * [x y; z w] + dOffset (game/terrain-layers.js layerUvAffine)
uniform vec2 dOffset[8];
uniform float dGain;
uniform vec3 diffuse;
uniform vec3 emissive;
uniform float opacity;
uniform bool hasMap;
uniform bool mapSrgb;
uniform bool vcGamma; // vertex colours stored as gamma (sRGB) values, interpolated as such (game/sky.js: D3D gamma-space Gouraud)
uniform sampler2D map;
uniform int vertexColorSize; // 0 none, 3 rgb, 4 rgba
uniform int vcSource; // see the vertex shader (classic fixtures)
uniform int vcLighting; // see the vertex shader
uniform bool vcAlpha; // an effect particle's vertex alpha (material.userData.vertexAlpha, game/nifeffect.js)
uniform float alphaTest;
uniform bool lit;
uniform int kind;
uniform vec3 hemiSky;
uniform vec3 hemiGround;
uniform vec3 hemiUp; // view space
uniform vec3 sunColor;
uniform vec3 sunDir; // view space, towards the light
// the figure shaders' sun (game1127 lighting block 0xf50b88, 0x48a79b): towards sky sun position + camera - player
uniform vec3 figureSunDir; // view space
uniform vec3 pointColor;
uniform vec3 pointPos; // view space
uniform float pointRange;
uniform bool fogOn;
uniform bool matFog; // material.fog !== false (name plates and the sky draw unfogged)
uniform vec3 fogColor;
// Classic (game1127 / Direct3D fixed-function) lighting: everything in gamma space, the light clamped before it
// multiplies the texture, linear fog. classicAmbient/classicSun are the client's own colours x dimmers.
uniform bool classic;
uniform vec3 classicAmbient;
uniform vec3 classicSun;
uniform float fogNear;
uniform float fogFar;
uniform float logDepthFC;
out vec4 outColor;
vec3 srgbToLinear(vec3 c) { return mix(c / 12.92, pow((c + 0.055) / 1.055, vec3(2.4)), step(0.04045, c)); }
vec3 linearToSrgb(vec3 c) { return mix(c * 12.92, 1.055 * pow(c, vec3(1.0 / 2.4)) - 0.055, step(0.0031308, c)); }
// D3DSAMP_MIPMAPLODBIAS -0.5, inherited: game1127's figure shaders put it on sampler stages 0-6 (0x4aa242 (0, 7) from
// 0x4a948a, 0x49c75b from 0x49c584, 0x45c6a2) and nothing ever sets it back (the cached state manager 0x6a06c0 only
// sets; its restore 0x6a0740 has no callers; only device init 0x6aae30 writes the defaults). The player is a figure, so
// every mipmapped texture the client samples on stages 0-6 picks its mip half a level sharper: fixtures' and trees'
// base / dark / detail / gloss / bump / env / glow / decal stages (fixed-function builder 0x673820, base on s0, the
// others after it, at most 8 a pass), figures (their own stages), sky, effects and particles (s0), water (s0: the river
// texture or the reflective bump map). Not biased here: the terrain masks (no mips), the reflection and projected
// shadow render targets (no mips). The terrain layers take it in dLayerSample (textureGrad ignores a bias argument).
const float LOD_BIAS = -0.5;
// an effect batch's shape (fxInst 1, vertex shader): its instance's opacity and stage UVs
uniform int fxInst;
uniform bool fxOpInst; // the opacity is the instance's (not for a vertex-colour-alpha material, draw() vcDiffuseAlpha)
flat in float vFxOp;
flat in vec4 vFxEm;
in vec2 vFxUv0;
in vec2 vFxUv1;
in vec2 vFxUv2;
vec2 fxUv(int i) {
  if (fxInst == 1) return i == 0 ? vFxUv0 : i == 1 ? vFxUv1 : vFxUv2;
  int set = fxSet[i];
  mat3 x = i == 0 ? fxXf[1] : i == 1 ? fxXf[2] : fxXf[3];
  return (x * vec3(set == 1 ? vUv1 : set == 2 ? vUv2 : vUv0, 1.0)).xy;
}
// One terrain layer's texel: its uv from the patch uv (vUv0) by the layer's texture transform; a non-tileable layer
// is clamped (D3DTADDRESS_CLAMP, game1127 0x5855a4) half a texel in from the edge, so REPEAT sampling cannot wrap.
vec2 dLayerUv(int i, vec2 size) {
  vec4 m = dXform[i];
  vec2 uv = vec2(vUv0.x * m.x + vUv0.y * m.z, vUv0.x * m.y + vUv0.y * m.w) + dOffset[i];
  if ((dClamp & (1 << i)) != 0) uv = clamp(uv, 0.5 / size, 1.0 - 0.5 / size);
  return uv;
}
// game1127 samples every terrain stage with MIN / MAG / MIP filter LINEAR and no MAXANISOTROPY (0x585cdb, 0x585304:
// NiD3D sampler states 4/5/6 = 2), i.e. plain trilinear: the mip is picked from the LONGER screen axis of the texel
// footprint, so ground seen at a grazing angle goes soft. WebGL (and drivers that force anisotropy) would keep it
// sharp; textureGrad with an isotropic footprint of that length gives D3D9's choice whatever the sampler state says.
// The footprint is taken once at the top of main(): derivatives inside this helper (called from non-uniform branches)
// came back ~0 on the browser's WebGL path, so textureGrad picked full-resolution mips (MEASURED 2026-10-12, high-pass
// energy real/ours 0.16-0.26 at 1200-1900 units before, ~1.05-1.5 after).
vec2 gDu, gDv;
vec3 dLayerSample(sampler2D s, int i) {
  vec2 size = vec2(textureSize(s, 0));
  vec2 uv = dLayerUv(i, size);
  vec4 m = dXform[i];
  vec2 du = gDu, dv = gDv;
  vec2 gx = vec2(du.x * m.x + du.y * m.z, du.x * m.y + du.y * m.w) * size;
  vec2 gy = vec2(dv.x * m.x + dv.y * m.z, dv.x * m.y + dv.y * m.w) * size;
  float rho = max(length(gx), length(gy));
  // D3DSAMP_MIPMAPLODBIAS -0.5 left on stages 0-6 by the figure shaders (game/terrain-layers.js layerLodBias): every
  // layer but the sixth of a pass (sampler s7) picks its mip half a level sharper. textureGrad ignores sampler bias,
  // so it goes into the footprint: 2^-0.5.
  if (i - (i / 6) * 6 != 5) rho *= 0.70710678;
  return textureGrad(s, uv, vec2(rho / size.x, 0.0), vec2(0.0, rho / size.y)).rgb;
}
vec3 dLayerTexel(int i) {
  // sampler arrays need constant indices in GLSL ES 3.0
  if (i == 0) return dLayerSample(dLayer[0], 0);
  if (i == 1) return dLayerSample(dLayer[1], 1);
  if (i == 2) return dLayerSample(dLayer[2], 2);
  if (i == 3) return dLayerSample(dLayer[3], 3);
  if (i == 4) return dLayerSample(dLayer[4], 4);
  if (i == 5) return dLayerSample(dLayer[5], 5);
  if (i == 6) return dLayerSample(dLayer[6], 6);
  return dLayerSample(dLayer[7], 7);
}
void main() {
  gDu = dFdx(vUv0); gDv = dFdy(vUv0);
  // A classic figure part ignores its NIF material colour: game1127's figure programs (vs_MaterialEnvShader1x,
  // vs_SkinBody, ps_MaterialShader1x) take texel x tint x oD0 with no material term (the fig3 parts' NIFs carry
  // diffuse 0.588, which darkened every robe to ~0.5 of the real client; MEASURED 2026-10-11, docs/game-parity.md
  // 'Figure base colour (gamma space)').
  vec3 fDiffuse = vFxDif.w > 0.5 ? vFxDif.xyz : diffuse;
  vec4 c = vec4((classic && figure && !figureMatColour ? vec3(1.0) : fDiffuse) * vInstanceColor, opacity);
  if (fxOpInst) c.a = vFxOp; // an effect batch instance's opacity (its NiAlphaController)
  vec4 texel = vec4(1.0);
  vec4 stored = vec4(1.0); // the texel as the client's shaders see it (gamma space)
  bool pale = tintOn && tintPale;
  if (hasMap) {
    texel = texture(map, kind == 2 ? gl_PointCoord : vUv, LOD_BIAS);
    stored = texel;
    if (mapSrgb) texel.rgb = srgbToLinear(texel.rgb);
    // Pale: dp3 with (0, 1, 0) takes green; mad_sat(g, 0.5, g); mad(g, tint, that) - not clamped before the light
    if (pale) texel.rgb = srgbToLinear(stored.g * tint + vec3(clamp(1.5 * stored.g, 0.0, 1.0)));
    c *= texel;
  }
  // an effect's dark map multiplies the stored (gamma space) colour, as the fixed-function stage does; applied to g
  // in the classic path below (a linear-space multiply darkened 0.73 where the stage gives 0.5)
  // A classic figure's dark map (a monster's 'Multi' skin, a fig3 head's eye map) and tint are likewise multiplies of
  // the stored colour in the client's pixel shaders; done in linear space they crushed the dark channels (Visur's blue
  // robe (1, 1, 22) where the real one is (11, 11, 49): sRGB's linear toe). figureMul carries them to g.
  vec3 fxDark = vec3(1.0);
  vec3 figureMul = vec3(1.0);
  bool gammaFigure = classic && figure;
  if (darkOn) {
    vec4 dk4 = texture(darkMap, fxUvOn ? fxUv(0) : darkChannel == 1 ? vUv1 : vUv0, LOD_BIAS);
    vec3 dk = dk4.rgb;
    if (fxOn && classic) {
      fxDark = dk; // the stored texel
      // game1127's texture-stage builder (0x673820) with its alpha flag [0x98b682] (1, static default): the dark stage
      // takes the dark map's alpha (0x673cdb ALPHAOP SELECTARG1) and the base stage multiplies it by its own
      // (0x673e4d MODULATE) - so the blended alpha is base.a x dark.a (x 2 detail.a below)
      c.a *= dk4.a;
    }
    else if (gammaFigure) figureMul *= dk;
    else c.rgb *= darkSrgb ? srgbToLinear(dk) : dk;
  }
  // ... and the detail stage modulates the alpha as it does the colour (0x673f4d ALPHAOP MODULATE2X), clamped as D3D's
  // stage output is. MEASURED 2026-10-11 (Cotswold, the marker's teleporter_ground under Visur, real-48 vs web-48):
  // the blue the ring adds over the grass was 1.31 (B) / 1.39 (G) x the real one with alpha = base.a alone; an
  // offline model of the three stages gives added (1, 33, 83), p95 B 210 against the real (-8, 27, 81), 200.
  if (fxOn && classic && (passOn & 16) != 0) c.a = min(c.a * 2.0 * texture(detailMap, fxUv(1), LOD_BIAS).a, 1.0);
  if (tintOn && !pale) {
    // ps_MaterialShader1x: lerp(t * tint, t, mask) = t * lerp(tint, 1, mask)
    float tintKeep = clamp(dot(stored, tintMask) + tintBias, 0.0, 1.0);
    if (gammaFigure) figureMul *= mix(tint, vec3(1.0), tintKeep);
    else c.rgb *= srgbToLinear(mix(tint, vec3(1.0), tintKeep));
  }
  if (emblem) {
    // a guild/keep emblem (game1127 cloak and shield shaders): the pattern's colours on UV set 0, scaled so its
    // neutral grey (128) leaves the cloth as it is, times the symbol mask's red on UV set 1
    vec3 pat = srgbToLinear(min(texture(emblemPattern, vUv0, LOD_BIAS).rgb * (emblemStage ? 1.0 : 2.0), vec3(1.0)));
    float ins = hasInsignia ? texture(emblemInsignia, insigniaUv2 ? vUv2 : vUv1, LOD_BIAS).r : 1.0;
    c.rgb *= pat * ins;
  }
  if (dLayers > 0) {
    // game1127's splat program (ps 6fc1ddb66acdb164 and its later one-layer passes): layer 0 covers everything,
    // layer i lerps in by channel i % 3 of mask i / 3. Blended as stored (gamma space), converted once.
    vec3 dc = dLayerTexel(0);
    for (int i = 1; i < 8; i++) {
      if (i >= dLayers) break;
      vec3 w = i < 3 ? texture(dWeights[0], vUv0).rgb : i < 6 ? texture(dWeights[1], vUv0).rgb : texture(dWeights[2], vUv0).rgb;
      int ch = i - (i / 3) * 3;
      float wt = ch == 0 ? w.r : ch == 1 ? w.g : w.b;
      dc = mix(dc, dLayerTexel(i), wt);
    }
    // over the whole cell, no distance fade: the client splats the cells round the player's and draws the others with
    // their lod picture (0x57deb4 / 0x57c263; game/terrain-detail.js switches the material per cell)
    c.rgb = srgbToLinear(dc) * dGain;
  }
  if (water) {
    if (wReflect) {
      // stage 0 BUMPENVMAP (bump3.tga as signed du, dv; texture matrix u x 0.4, v x 0.4 + scroll), stage 1 the mirror
      // render target sampled at the screen position, stage 2 x TFACTOR; no light
      vec2 b = texture(wBump, vUv0 * 0.4 + vec2(0.0, wScroll), LOD_BIAS).rg * 255.0;
      b = vec2(b.x >= 128.0 ? b.x - 256.0 : b.x, b.y >= 128.0 ? b.y - 256.0 : b.y) / 128.0;
      vec2 off = vec2(b.x * wBumpM.x + b.y * wBumpM.z, b.x * wBumpM.y + b.y * wBumpM.w);
      vec3 refl = texture(wRefl, clamp(gl_FragCoord.xy / wViewport + off, 0.0, 1.0)).rgb;
      c = vec4(srgbToLinear(refl * wTint), 1.0);
    } else {
      // Classic: the river's texture (MODULATE) scrolled along v
      vec4 wt = texture(wMap, vUv0 + vec2(0.0, wScroll), LOD_BIAS);
      c = vec4(srgbToLinear(wt.rgb), wt.a);
    }
  }
  if (vWorld.y < clipBelow) discard;
  bool vcl = vcLight && classic && terrainLit && vertexColorSize >= 3;
  // classic fixtures: the vertex colour is a material colour in the fixed-function light (vertex shader), it does not
  // modulate the texture again; with SOURCE_AMB_DIFF the lit alpha is the diffuse (vertex) alpha
  bool vcInLight = classic && lit && !figure && !terrainLit;
  // SRC_EMISSIVE with LIGHTING_E turns D3D lighting off (Gamebryo 0x68f380 -> 0x68f53b: D3DRS_LIGHTING 0), so the
  // vertex colour is the diffuse colour, its alpha with it; only flagged materials (effect particles) take it
  // D3D fixed function: the lit diffuse ALPHA is the diffuse material's alpha, and with D3DMCS_COLOR1 as the diffuse
  // source (SOURCE_AMB_DIFF + LIGHTING_E_A_D, 0x68f380: D3DRS 0x91 = 1) that is the vertex colour's alpha; the NIF
  // material alpha is then never read (draw(): opacity 1). With LIGHTING_E the source is the material (0x91 = 0).
  if (vcInLight) { if (vertexColorSize == 4 && ((vcSource == 2 && vcLighting == 1) || vcAlpha)) c.a *= vColor.a; }
  else if (vertexColorSize == 3 && !vcl) c.rgb *= vcGamma ? srgbToLinear(vColor.rgb) : vColor.rgb;
  else if (vertexColorSize == 4 && !vcl) c *= vcGamma ? vec4(srgbToLinear(vColor.rgb), vColor.a) : vColor;
  if (fadeOn) c.a *= 1.0 - clamp((length(vView - fadeCenter) - fadeRange.x) / max(fadeRange.y - fadeRange.x, 1.0), 0.0, 1.0);
  if (c.a < alphaTest) discard;
  vec3 rgb = c.rgb;
  if (classic) {
    // base colour in gamma space; light = min(1, emissive + 2 (ambient + sun N.L)) (fitted to the real client:
    // its road at 21:00 is ~0.91 of noon, the clamp holding noon at the texture), then linear fog
    // D3D fixed function: the material's diffuse colour scales the LIGHT, not the texture; with a saturating
    // emissive the texture shows untinted (real bindstone (69,77,67) at noon and at night, ours was tinted beige by
    // its NIF diffuse). So undo the diffuse on the base (the vertex light applies it) - before the detail and decal
    // stages (it used to replace g after them, dropping an effect's detail map).
    bool undoDiffuse = lit && !figure && !terrainLit;
    vec3 g = linearToSrgb(max(undoDiffuse ? rgb / max(fDiffuse, vec3(1e-4)) : rgb, 0.0)) * fxDark * figureMul;
    vec2 pUv = passUv == 2 ? vUv2 : passUv == 1 ? vUv1 : vUv0;
    if ((passOn & 16) != 0) g *= 2.0 * texture(detailMap, fxUvOn ? fxUv(1) : pUv, LOD_BIAS).rgb;
    if ((passOn & 32) != 0) { vec4 dc = texture(decalMap, pUv, LOD_BIAS); g = mix(g, dc.rgb, dc.a); }
    if (lit) {
      // the light was computed per vertex and clamped there (vertex shader classicVertexLight: D3D fixed function for
      // the world, the vs_1_1 figure programs' oD0), interpolated, and modulates the texture here.
      // MEASURED 2026-10-11 Caer Renaris (real-35 framing, 09:59): per-pixel, the player's light peaked mid-wall
      // (keep walls are a few big triangles), the long wall's lower half 0.81-0.85 of the real one.
      // (the diffuse colour was taken off the base above: undoDiffuse)
      g *= gl_FrontFacing ? vLitF : vLitB;
    }
    if (shadowOn && terrainLit && !vcLight) {
      float nm = float(max(shadowMaps, 1));
      vec3 sh = vec3(1.0);
      vec2 su = (shadowMat * vec4(vWorld, 1.0)).xy;
      if (all(greaterThan(su, vec2(0.01))) && all(lessThan(su, vec2(0.99)))) sh = texture(shadowMap, vec2(su.x / nm, su.y)).rgb;
      if (shadowMaps > 1) {
        su = (shadowMat2 * vec4(vWorld, 1.0)).xy;
        if (all(greaterThan(su, vec2(0.01))) && all(lessThan(su, vec2(0.99)))) sh = min(sh, texture(shadowMap, vec2((1.0 + su.x) / nm, su.y)).rgb);
      }
      g *= sh;
    }
    if (figureShadow) {
      vec2 su = (shadowMat2 * vec4(vWorld, 1.0)).xy;
      if (all(greaterThan(su, vec2(0.01))) && all(lessThan(su, vec2(0.99)))) g *= texture(figureShadowMap, vec2((1.0 + su.x) * 0.5, su.y)).rgb;
    }
    if ((passOn & 8) != 0) g += texture(glowMap, fxUvOn ? fxUv(2) : pUv, LOD_BIAS).rgb;
    if ((passOn & 4) != 0) {
      // sphere map of the reflected view (NiTextureEffect SPHERE_MAP), moved by the bump map's slope (BUMPENVMAP,
      // matrix [0.5 0; 0 0.5]), times the gloss map (engine/texture-passes.js passColour)
      vec3 n = normalize(vNormal);
      if (!gl_FrontFacing) n = -n;
      vec3 r = reflect(normalize(vView), n);
      float m = 2.0 * sqrt(r.x * r.x + r.y * r.y + (r.z + 1.0) * (r.z + 1.0));
      vec2 eUv = vec2(r.x / m + 0.5, 0.5 - r.y / m);
      if ((passOn & 2) != 0) {
        vec2 px = 1.0 / vec2(textureSize(bumpMap, 0));
        float hl = texture(bumpMap, pUv - vec2(px.x, 0.0), LOD_BIAS).r, hr = texture(bumpMap, pUv + vec2(px.x, 0.0), LOD_BIAS).r;
        float hu = texture(bumpMap, pUv - vec2(0.0, px.y), LOD_BIAS).r, hd = texture(bumpMap, pUv + vec2(0.0, px.y), LOD_BIAS).r;
        eUv += 0.5 * vec2(hr - hl, hd - hu) * 0.5;
      }
      if (envFlip) eUv.y = 1.0 - eUv.y;
      float gloss = (passOn & 1) != 0 ? texture(glossMap, pUv, LOD_BIAS).r : 1.0;
      g += texture(envMap, eUv, LOD_BIAS).rgb * gloss;
    }
    g = min(g, vec3(1.0));
    // D3D vertex RANGE fog (vFog, vertex shader): game1127 0x47d36a sets the world fog property's function bits to 1
    // (flags & 0xfffb | 2 = FOG_RANGE_SQ), for which Gamebryo's fog state 0x6aaa50 sets FOGTABLEMODE NONE,
    // FOGVERTEXMODE LINEAR and RANGEFOGENABLE 1 (0x23 / 0x8c / 0x30), not the table fog on eye depth (function 0).
    // MEASURED 2026-10-11 (real-56, moss pixels at ~32 deg off axis): fog 0.31 of the way, = the range, not the depth.
    if (fogOn && matFog) g = mix(g, linearToSrgb(fogColor), vFog);
    outColor = vec4(g, c.a);
    gl_FragDepth = log2(vFragDepth) * logDepthFC * 0.5;
    return;
  }
  if (lit) {
    vec3 n = normalize(vNormal);
    if (!gl_FrontFacing) n = -n;
    float h = dot(n, hemiUp) * 0.5 + 0.5;
    vec3 light = mix(hemiGround, hemiSky, h);
    light += sunColor * max(dot(n, sunDir), 0.0);
    if (pointRange > 0.0) {
      vec3 toP = pointPos - vView;
      float d = length(toP);
      float fall = clamp(1.0 - d / pointRange, 0.0, 1.0);
      light += pointColor * max(dot(n, toP / max(d, 1e-4)), 0.0) * fall;
    }
    // like three.js's Lambert: lit colour plus emissive, the emissive modulated by the texture (emissiveMap = map)
    rgb = rgb * light * 0.31830989 + (vFxEm.w > 0.5 ? vFxEm.xyz : emissive) * (hasMap ? texel.rgb : vec3(1.0)); // three's BRDF_Lambert divides by pi
  }
  if (fogOn && matFog) {
    float f = smoothstep(fogNear, fogFar, length(vView));
    rgb = mix(rgb, fogColor, f);
  }
  outColor = vec4(linearToSrgb(max(rgb, 0.0)), c.a);
  gl_FragDepth = log2(vFragDepth) * logDepthFC * 0.5;
}`;

// The backdrop's program (WasmRenderer.drawBackdrop): the same shaders with the sky put on the far plane in the vertex
// shader and no gl_FragDepth, so the depth test can reject its fragments before they are shaded (a program that writes
// gl_FragDepth has that early test off for every fragment it draws).
const VERT_BACKDROP = VERT.replace(/vFragDepth = 1\.0 \+ gl_Position\.w;\n\}$/, 'vFragDepth = 1.0 + gl_Position.w;\n  gl_Position.z = gl_Position.w;\n}');
const FRAG_BACKDROP = FRAG.replace(/\n *gl_FragDepth = [^;]*;/g, '');
if (VERT_BACKDROP === VERT || FRAG_BACKDROP === FRAG) throw new Error('backdrop shader variants not made');
// The main program with the early depth test kept (VERT conservativeDepth): EXT_conservative_depth and
// WEBGL_clip_cull_distance; without them the plain shaders.
const VERT_CD = VERT.replace('#version 300 es\n', '#version 300 es\n#extension GL_ANGLE_clip_cull_distance : require\n#define CONSERVATIVE_DEPTH\n');
const FRAG_CD = FRAG.replace('#version 300 es\n', '#version 300 es\n#extension GL_EXT_conservative_depth : require\n').replace('out vec4 outColor;\n', 'out vec4 outColor;\nlayout (depth_greater) out float gl_FragDepth;\n');
if (VERT_CD === VERT || !FRAG_CD.includes('depth_greater')) throw new Error('conservative depth shader variants not made');

// The projected shadow's caster pass: the casters flattened into the shadow texture in one grey (no depth test).
// shadowMat is the map's sampling matrix (texture span 2.02 x half); the client draws the casters with a frustum of
// +-half into the viewport 0.01..0.99, i.e. at casterScale = 0.98 x 1.01 of the sampled position.
const SHADOW_VERT = `#version 300 es
precision highp float;
precision highp int;
in vec3 position;
in vec4 skinIndex;
in vec4 skinWeight;
in float ibone;
uniform bool skinned;
uniform highp sampler2D boneTex;
uniform mat4 model;
uniform mat4 shadowMat;
uniform float casterScale;
vec4 boneRow(int i) { return texelFetch(boneTex, ivec2(i & 1023, i >> 10), 0); }
void main() {
  vec3 pos = position;
  if (skinned) {
    int base = int(ibone + 0.5);
    vec4 P = vec4(position, 1.0);
    pos = vec3(0.0);
    for (int k = 0; k < 4; k++) {
      float w = skinWeight[k];
      if (w == 0.0) continue;
      int r = base + int(skinIndex[k] + 0.5) * 3;
      pos += w * vec3(dot(boneRow(r), P), dot(boneRow(r + 1), P), dot(boneRow(r + 2), P));
    }
  }
  vec4 p = shadowMat * model * vec4(pos, 1.0);
  gl_Position = vec4((p.xy * 2.0 - 1.0) * casterScale, 0.0, 1.0);
}`;
const SHADOW_FRAG = `#version 300 es
precision highp float;
uniform float shade;
out vec4 outColor;
void main() { outColor = vec4(vec3(shade), 1.0); }`;

const SPRITE_QUAD = new Float32Array([-0.5, -0.5, 0, 0.5, -0.5, 0, 0.5, 0.5, 0, -0.5, 0.5, 0]);
const SPRITE_UV = new Float32Array([0, 0, 1, 0, 1, 1, 0, 1]); // three.js's sprite UVs: v = 0 at the bottom
const SPRITE_INDEX = new Uint16Array([0, 1, 2, 0, 2, 3]);
const linearToSrgb1 = (v) => (v <= 0.0031308 ? v * 12.92 : 1.055 * Math.pow(v, 1 / 2.4) - 0.055);
const srgbToLinear1 = (v) => (v <= 0.04045 ? v / 12.92 : Math.pow((v + 0.055) / 1.055, 2.4));
// the scene root's material emissive 0.0625 (game1127 0x45213f), for meshes without a NIF material, as the linear
// value the shader turns back into sRGB
const ROOT_EMISSIVE_LINEAR = srgbToLinear1(0.0625);
// GPU skinning: the bone texture's unit (after the 16 fragment samplers, 0-15) and a batch's model matrix
const BONE_UNIT = 16;
// fxReorderRuns: how many drawn items back an entry may move to join its batch's run
const FX_REORDER_SCAN = 192;
const IDENTITY16 = new Float32Array([1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1]);
// per-draw constants (draw() used to build these every call)
const IDENTITY9 = new Float32Array([1, 0, 0, 0, 1, 0, 0, 0, 1]);
const ZERO3 = new Float32Array(3);
const UV_SET = ['uv', 'uv1', 'uv2'];
const IMAT = ['imat0', 'imat1', 'imat2', 'imat3'];
const ZL_PLAYER = { player: true };
const byRenderOrder = (a, b) => a.renderOrder - b.renderOrder; // render's opaque list (a stable sort)
const newPick = () => ({ sunny: false, list: null, noPlayer: false, key: undefined, zk: null, arr: [], n: -1 }); // zoneLightPick // zoneLightPick: the player's light among a figure's candidates
const PASSES = [['gloss', 1, 0], ['bump', 2, 1], ['env', 4, 2], ['glow', 8, 3], ['detail', 16, 4], ['decal', 32, 5]];
const D_LAYER = ['dLayer0', 'dLayer1', 'dLayer2', 'dLayer3', 'dLayer4', 'dLayer5', 'dLayer6', 'dLayer7'];
const D_WEIGHTS = ['dWeights0', 'dWeights1', 'dWeights2'];

// batchSkinned grouping (geoContentId / matSigId): what a draw reads from a geometry and a material, as flat lists
// compared by identity each render.
const GEO_ATTRS = ['position', 'normal', 'uv', 'uv1', 'uv2', 'color', 'skinIndex', 'skinWeight'];
const ARRAY_TYPES = [Float32Array, Uint32Array, Uint16Array, Uint8Array, Int32Array, Int16Array, Int8Array, Float64Array, Uint8ClampedArray];
// (written into `out`, a scratch list the caller copies only when it changed: asked per mesh per frame)
function geoInputs(g, out = []) {
  out.length = 0;
  for (const name of GEO_ATTRS) { const a = g.attributes[name]; out.push(a, a ? a.version : -1, a ? a.itemSize : 0, a ? a.array : null); }
  out.push(g.index, g.index ? g.index.version : -1, g.index ? g.index.array : null, g.drawRange?.count, g.userData?.nifLights);
  return out;
}
// the content: per attribute its item size, array type and bytes (0 when absent), the index, the draw range's count
function geoArrays(g) {
  const out = [];
  for (const name of GEO_ATTRS) {
    const a = g.attributes[name];
    if (!a) { out.push(0); continue; }
    out.push(a.itemSize, ARRAY_TYPES.indexOf(a.array.constructor) + 1, a.array);
  }
  if (g.index) out.push(ARRAY_TYPES.indexOf(g.index.array.constructor) + 1, g.index.array);
  else out.push(0);
  const dc = g.drawRange?.count;
  out.push(dc === Infinity || dc == null ? -1 : dc);
  return out;
}
const bytesOf = (a) => new Uint8Array(a.buffer, a.byteOffset, a.byteLength);
function hashBytes(a, h) {
  const b = bytesOf(a), n4 = b.byteLength >> 2;
  h = Math.imul(h ^ b.byteLength, 16777619);
  if (!(b.byteOffset & 3)) {
    const u = new Uint32Array(b.buffer, b.byteOffset, n4);
    for (let i = 0; i < n4; i++) h = Math.imul(h ^ u[i], 16777619);
  } else for (let i = 0; i < n4 * 4; i++) h = Math.imul(h ^ b[i], 16777619);
  for (let i = n4 * 4; i < b.byteLength; i++) h = Math.imul(h ^ b[i], 16777619);
  return h;
}
function sameArrays(x, y) {
  if (x.length !== y.length) return false;
  for (let i = 0; i < x.length; i++) {
    const a = x[i], b = y[i];
    if (a === b) continue;
    if (typeof a === 'number' || typeof b === 'number') return false;
    const p = bytesOf(a), q = bytesOf(b);
    if (p.byteLength !== q.byteLength) return false;
    for (let k = 0; k < p.byteLength; k++) if (p[k] !== q[k]) return false;
  }
  return true;
}
function sameList(x, y) {
  if (x.length !== y.length) return false;
  for (let i = 0; i < x.length; i++) if (x[i] !== y[i]) return false;
  return true;
}
// the material fields draw() reads (MAT_SNAP_FIELDS of them; userData at MAT_SNAP_UD), then userData's top-level
// keys and values
const MAT_SNAP_UD = 0, MAT_SNAP_FIELDS = 24;
// (written into `out`, a scratch list the caller copies only when it changed)
function matSnapshot(m, out = []) {
  const c = m.color, e = m.emissive, ud = m.userData;
  out.length = MAT_SNAP_FIELDS;
  out[0] = ud; out[1] = m.type; out[2] = m.version; out[3] = m.visible;
  out[4] = c ? c.r : -1; out[5] = c ? c.g : -1; out[6] = c ? c.b : -1; out[7] = e ? e.r : -1; out[8] = e ? e.g : -1; out[9] = e ? e.b : -1;
  out[10] = m.emissiveIntensity; out[11] = m.opacity; out[12] = m.alphaTest; out[13] = m.side; out[14] = m.fog; out[15] = m.vertexColors;
  out[16] = m.depthTest; out[17] = m.depthWrite; out[18] = m.transparent; out[19] = m.blending; out[20] = m.blendSrc; out[21] = m.blendDst;
  out[22] = m.map; out[23] = m.size;
  if (ud) for (const k in ud) out.push(k, ud[k]);
  return out;
}

// The live renderers, weakly. A geometry or texture's 'dispose' frees its GPU copy in each of them: the listener is
// registered once per object, and objects are shared across renderers (module-level caches such as rig.js
// GPU_GEOMETRY outlive a game mount), so a listener holding the first renderer that drew the object kept that renderer
// - and its whole unmounted game - alive, and never freed the copies of the renderers after it.
// How many display refreshes each drawn frame takes under a frame cap: the whole number nearest refreshRate / cap, at
// least 1 (60 Hz at a 60 cap: every refresh; 75 Hz: every refresh; 120 Hz: every 2nd; 144 Hz: every 2nd, 72 fps;
// 240 Hz: every 4th; never below 4/5 of the cap, so 90 Hz draws every refresh). refreshMs unknown yet: every refresh.
export function frameSkip(refreshMs, maxFps) {
  if (!(maxFps > 0) || !(refreshMs > 0)) return 1;
  const hz = 1000 / refreshMs;
  let n = Math.max(1, Math.round(hz / maxFps));
  if (n > 1 && hz / n < maxFps * 0.8) n--; // 90 Hz: every refresh, not 45 fps
  return n;
}
function configuredMaxFps() {
  try {
    const v = new URLSearchParams(globalThis.location?.search ?? '').get('maxfps') ?? globalThis.localStorage?.getItem('blackthorn.game.maxfps');
    // 60 unless set; ?maxfps=0 uncaps (the display's rate, as game1127 runs)
    if (v == null || v === '') return 60;
    const n = Math.floor(Number(v));
    return Number.isFinite(n) && n > 0 ? n : 0;
  } catch { return 60; }
}
// A texture that can fetch its file again (userData.reload, zone-viewer/assets.js decodeTexture) keeps no decoded pixels
// once they are on the GPU: the levels / image become { width, height } and userData.released is set (a clone made
// after this inherits both). A later upload (a restored context, a changed texture) fetches them first (reloadPixels).
function releasePixels(t) {
  if (t.isCompressedTexture) t.mipmaps = t.mipmaps.map((m) => ({ width: m.width, height: m.height }));
  else if (t.image) t.image = { width: t.image.width, height: t.image.height };
  t.userData.released = true;
}
const RELOADING = new WeakSet();
function reloadPixels(t) {
  if (RELOADING.has(t)) return;
  RELOADING.add(t);
  t.userData.reload().then((fresh) => {
    RELOADING.delete(t);
    if (!fresh || !t.userData.released) return;
    if (t.isCompressedTexture) t.mipmaps = fresh.mipmaps; else t.image = fresh.image;
    // (no version bump: a renderer that has this version keeps its copy; the one that asked uploads at its next draw)
    t.userData.released = false;
  }).catch(() => RELOADING.delete(t));
}
const LIVE_RENDERERS = new Set();
function freeEverywhere(kind, o) {
  for (const ref of LIVE_RENDERERS) { const r = ref.deref(); if (r) r[kind](o); else LIVE_RENDERERS.delete(ref); }
}
// made out here so the listener's closure holds only (kind, o), not the drawing method's context (gl, this)
const disposer = (kind, o) => () => freeEverywhere(kind, o);

// The last value set on each of the main program's uniforms (their locations carry __mirror, initGl), so the backdrop
// program can be given the same ones (syncBackdropUniforms) without the renderer tracking which it sets where.
// Array values are copied: callers reuse their arrays.
function installUniformMirror(gl) {
  if (gl.__umirror) return;
  gl.__umirror = true;
  const names = ['uniform1i', 'uniform1f', 'uniform1ui', 'uniform2f', 'uniform3f', 'uniform4f', 'uniform2i', 'uniform3i', 'uniform4i',
    'uniform1fv', 'uniform2fv', 'uniform3fv', 'uniform4fv', 'uniform1iv', 'uniform2iv', 'uniform3iv', 'uniform4iv', 'uniformMatrix3fv', 'uniformMatrix4fv'];
  for (const m of names) {
    const f = gl[m];
    if (typeof f !== 'function') continue;
    const matrix = m.startsWith('uniformMatrix'), vector = !matrix && m.endsWith('v'), ints = m.endsWith('iv');
    gl[m] = function (l, a, b, c, d) {
      const s = l?.__mirror;
      if (s) {
        s.m = m;
        const src = matrix ? b : vector ? a : null;
        if (src) {
          if (!s.v || s.v.length !== src.length || (ints ? !(s.v instanceof Int32Array) : !(s.v instanceof Float32Array))) s.v = ints ? new Int32Array(src.length) : new Float32Array(src.length);
          s.v.set(src);
        } else { s.n = arguments.length - 1; s.a = a; s.b = b; s.c = c; s.d = d; }
      }
      return f.apply(this, arguments);
    };
  }
}

export class WasmRenderer {
  // Usable at once: frames are skipped until the WebAssembly core has loaded.
  constructor(canvas, { antialias = true, alpha = false, stateCache = true } = {}) {
    this.domElement = canvas;
    this.alpha = alpha;
    this.core = null;
    this.ready = loadEngineWasm().then((core) => this.attachCore(core));
    const gl = canvas.getContext('webgl2', { antialias, alpha, premultipliedAlpha: true, depth: true, powerPreference: 'high-performance' });
    if (!gl) throw new Error('WebGL2 is not available');
    this.gl = gl;
    // redundant uniform / attribute / texture / state calls are dropped (engine/gl-cache.js); gl.__glcache.enabled = false
    // switches it off (A/B checks)
    if (stateCache) installGlStateCache(gl);
    // the backdrop program takes the main program's uniform values from the state cache (syncBackdropUniforms); only
    // without it does every uniform call go through a mirror that copies its value
    else installUniformMirror(gl);
    // live GL object counts (created - deleted; objects only the garbage collector frees stay counted): glCounts()
    if (!gl.__glcounts) {
      const n = (gl.__glcounts = { textures: 0, buffers: 0, vertexArrays: 0 });
      for (const [kind, c, d] of [['textures', 'createTexture', 'deleteTexture'], ['buffers', 'createBuffer', 'deleteBuffer'], ['vertexArrays', 'createVertexArray', 'deleteVertexArray']]) {
        const mk = gl[c], del = gl[d];
        gl[c] = function () { n[kind]++; return mk.call(this); };
        gl[d] = function (o) { if (o) n[kind]--; return del.call(this, o); };
      }
    }
    this.pixelRatio = 1;
    this.sleepMode = 0; // /clientsleep, see sleeping()
    this.maxFps = configuredMaxFps(); // 0: every display refresh (vsync), as game1127 draws
    this.stateSort = true; // sortByState
    this.depthSortNear = 6000; // sortByState: opaque draws within this of the camera go first, near to far
    this.instanceSort = true; // instances: an opaque instanced mesh's instances drawn near to far (main pass)
    this.figureBatch = true; // batchSkinned: skinned meshes grouped by content and state, figure lights per instance
    this.initGl();
    this.watchContext(canvas);
    this.objIds = new WeakMap();
    this.objIdNext = 1;
    this.shadow = null; // { fbo, tex, size, program, u } once a scene asks for the projected shadow
    this.spriteGeo = null;
    this.sphereCap = 0;
    this.spheres = null;
    this.visible = 0;
    this.info = { render: { calls: 0, triangles: 0 }, memory: {} };
    this.capabilities = { isWebGL2: true, reversedDepthBuffer: false };
  }

  // The main program (with the early depth test kept, VERT conservativeDepth, when the context has
  // EXT_conservative_depth and WEBGL_clip_cull_distance and this.conservativeDepth is not false) and the backdrop's.
  // attribs: the locations to keep (a switch at run time, setConservativeDepth: the VAOs are laid out for them).
  mainPrograms(attribs = null) {
    const gl = this.gl;
    this.clipExt = this.conservativeDepth !== false && gl.getExtension('EXT_conservative_depth') ? gl.getExtension('WEBGL_clip_cull_distance') : null;
    this.program = null;
    if (this.clipExt) {
      try { this.program = this.makeProgram(VERT_CD, FRAG_CD, attribs); } catch (err) { console.warn('conservative depth shaders failed, plain ones used', err); this.clipExt = null; }
    }
    this.program ??= this.makeProgram(VERT, FRAG, attribs);
    this.loc = this.locations(this.program);
    this.mainLoc = this.loc;
    // the backdrop's program, its attributes where the main program has them (the VAOs are laid out for that one);
    // it takes the main program's uniform values (the locations' __mirror, installUniformMirror) when it draws
    this.backdropProgram = this.makeProgram(VERT_BACKDROP, FRAG_BACKDROP, this.loc.a);
    this.backdropLoc = this.locations(this.backdropProgram);
    for (const name in this.loc.u) if (this.loc.u[name]) this.loc.u[name].__mirror = { m: null, n: 0, a: 0, b: 0, c: 0, d: 0, v: null };
    this.backdropSync = this.uniformSetters(this.program, this.mainLoc.u, this.backdropLoc.u);
    // texture units: 0 the material's map, 1 the water ripples, 2-9 terrain layers (2-7 also an item's gloss, bump, env, glow, detail, decal maps), 10-12 terrain weights, 13-14 emblem pattern and symbol, 15 dark map
    const U = this.loc.u;
    gl.useProgram(this.program);
    if (U.map) gl.uniform1i(U.map, 0);
    if (U.wMap) gl.uniform1i(U.wMap, 1);
    if (U['dLayer[0]']) gl.uniform1iv(U['dLayer[0]'], [2, 3, 4, 5, 6, 7, 8, 9]);
    if (U['dWeights[0]']) gl.uniform1iv(U['dWeights[0]'], [10, 11, 12]);
    if (U.emblemPattern) gl.uniform1i(U.emblemPattern, 13);
    if (U.darkMap) gl.uniform1i(U.darkMap, 15);
    if (U.emblemInsignia) gl.uniform1i(U.emblemInsignia, 14);
    if (U.boneTex) gl.uniform1i(U.boneTex, BONE_UNIT);
  }

  // A/B checks: the main program with (true) or without (false: the plain gl_FragDepth one) the early depth test.
  setConservativeDepth(on) {
    const gl = this.gl, old = [this.program, this.backdropProgram];
    this.conservativeDepth = !!on;
    this.mainPrograms(this.loc.a);
    for (const p of old) gl.deleteProgram(p);
    return !!this.clipExt;
  }

  // Every GL object the renderer owns, made afresh: at start and after a lost context is restored (the old objects
  // are dead then). The caches keyed by geometry / material / texture are emptied with them, so each upload is redone
  // from the three.js objects, which keep their data.
  initGl() {
    const gl = this.gl;
    // extensions are per context: a restored context has them all off again
    this.s3tc = gl.getExtension('WEBGL_compressed_texture_s3tc');
    this.aniso = gl.getExtension('EXT_texture_filter_anisotropic');
    this.mainPrograms();
    this.geoms = new WeakMap();
    this.textures = new WeakMap();
    this.white = this.makeWhite();
    // GPU skinning: the palettes texture (unit 16, a vertex texture), its staging copy, and the batch instance buffer
    this.bones = { tex: gl.createTexture(), rows: 0, data: new Float32Array(0), used: 0, dirtyFrom: 0, frame: 0, slots: new WeakMap() };
    this.batchBuf = { buf: gl.createBuffer(), size: 0, data: new Float32Array(0) };
    this.shadow = null; this.reflection = null; this.fxTex = null; this.spriteGeo = null; this.shadowSig = null;
    this.instanceBufs = null; this.fxRecBufs = null; this.bs = null; this.bsMesh = null; this.bsStatic = null;
    this.geoContent = null; this.matSigs = null; this.batchUsers = null;
  }

  // WebGL context loss (GPU reset, driver timeout, memory pressure): the browser is told we can restore (preventDefault),
  // frames are skipped while it is lost, a notice is shown over the canvas, and on restore every GL resource is rebuilt
  // so the world comes back without a reload.
  watchContext(canvas) {
    this.contextLost = false;
    this.contextLosses = 0;
    canvas.addEventListener?.('webglcontextlost', (e) => {
      if (this.disposed) return;
      e.preventDefault();
      this.contextLost = true;
      this.contextLosses++;
      console.warn(`WebGL context lost (#${this.contextLosses}); drawing paused until the browser restores it`);
      this.lostNotice(true);
    });
    canvas.addEventListener?.('webglcontextrestored', () => {
      console.warn('WebGL context restored; rebuilding GPU resources');
      try {
        this.gl.__glcache?.reset();
        const n = this.gl.__glcounts;
        if (n) n.textures = n.buffers = n.vertexArrays = 0; // the old objects died with the context
        this.initGl();
        this.contextLost = false;
      } catch (err) { console.error('rebuilding GPU resources failed', err); }
      this.lostNotice(false);
    });
  }

  lostNotice(on) {
    const c = this.domElement, doc = c.ownerDocument;
    if (!doc || !c.parentNode) return;
    if (on && !this.noticeEl) {
      const el = (this.noticeEl = doc.createElement('div'));
      el.textContent = 'Graphics device lost - restoring...';
      el.style.cssText = 'position:absolute;left:50%;top:40%;transform:translateX(-50%);padding:6px 12px;background:rgba(0,0,0,.7);color:#fc6;font:14px sans-serif;border:1px solid #fc6;z-index:50;pointer-events:none';
      c.parentNode.appendChild(el);
    } else if (!on && this.noticeEl) { this.noticeEl.remove(); this.noticeEl = null; }
  }

  // A camera with a NaN / infinite position or rotation draws nothing (everything culled: a black screen with no
  // error). It is put back where it last was sane, and the bad frame is reported once per run of bad frames.
  cameraSane(camera) {
    const p = camera.position, q = camera.quaternion, m = camera.matrixWorld.elements;
    let ok = Number.isFinite(p.x + p.y + p.z + q.x + q.y + q.z + q.w);
    for (let i = 0; ok && i < 16; i++) ok = Number.isFinite(m[i]);
    const good = (this.camGood ??= { p: null, q: null, bad: false });
    if (ok) {
      if (!good.p) { good.p = p.clone(); good.q = q.clone(); } else { good.p.copy(p); good.q.copy(q); }
      good.bad = false;
      return true;
    }
    if (!good.bad) console.error('camera position / rotation is not finite; restored to the last good one', { x: p.x, y: p.y, z: p.z });
    good.bad = true;
    if (!good.p) return false;
    p.copy(good.p); q.copy(good.q);
    camera.updateMatrixWorld();
    return true;
  }

  freeGeometry(g) {
    const e = this.geoms.get(g), gl = this.gl;
    if (!e) return;
    this.geoms.delete(g);
    if (this.contextLost) return;
    gl.deleteVertexArray(e.vao);
    for (const b of e.bufs.values()) gl.deleteBuffer(b.buf);
    if (e.index) gl.deleteBuffer(e.index);
    if (e.wire) gl.deleteBuffer(e.wire);
    if (e.spanBuf) gl.deleteBuffer(e.spanBuf);
  }

  freeTexture(t) {
    const e = this.textures.get(t);
    if (!e) return;
    this.textures.delete(t);
    if (!this.contextLost) this.gl.deleteTexture(e.tex);
  }

  // GPU-side object counts (for leak soaks): live textures / buffers / vertex arrays the renderer created and has not deleted
  glCounts() { return { ...(this.gl.__glcounts ?? {}) }; }

  attachCore(core) {
    // per-frame scratch in WebAssembly memory
    this.core = core;
    this.mView = core.floats(16);
    this.mProj = core.floats(16);
    this.mViewProj = core.floats(16);
    this.planes = core.floats(24);
    return this;
  }

  setPixelRatio(r) { this.pixelRatio = r; }

  setSize(w, h, updateStyle = true) {
    const c = this.domElement;
    c.width = Math.max(1, Math.floor(w * this.pixelRatio));
    c.height = Math.max(1, Math.floor(h * this.pixelRatio));
    if (updateStyle) { c.style.width = `${w}px`; c.style.height = `${h}px`; }
  }

  getContext() { return this.gl; }
  // /clientsleep (game1127 [0xf966cc], 0x44c2cf): 0 minimized (default), 1 background, 2 never. The loop runs on
  // requestAnimationFrame, which already stops in a hidden tab (minimized); background also slows it to the client's
  // 10 a second while the page does not have the focus. The game draws at the display's refresh rate otherwise
  // (vsync): game1127 has no frame limiter of its own.
  sleeping() {
    const d = globalThis.document;
    if (!d || this.sleepMode === 2) return false;
    if (d.hidden) return true;
    return this.sleepMode === 1 && typeof d.hasFocus === 'function' && !d.hasFocus();
  }
  setAnimationLoop(fn) {
    this.loop = fn;
    if (!fn) return;
    // A frame that throws is reported and the loop carries on, as the client keeps drawing; before, one exception
    // stopped all drawing for good (a black screen).
    const tick = () => {
      if (this.loop !== fn) return;
      requestAnimationFrame(tick);
      if (this.sleeping()) {
        // game1127's main loop skips the frame and Sleep(100)s while it 'sleeps' (0x4423f0 / 0x47dc6e): ~10 frames a second
        const now = performance.now();
        if (now - (this.lastFrameAt ?? 0) < 100) return;
        this.lastFrameAt = now;
      } else if (this.maxFps > 0) {
        // a cap below the display's rate, 60 by default (?maxfps=N or localStorage blackthorn.game.maxfps, 0 = uncapped;
        // not a client setting). Frames come on the display's refresh, so the cap draws every Nth refresh, N the whole
        // number nearest refresh rate / cap (frameSkip): an even pace. Skipping on a timer instead drew 144 Hz as
        // 2,2,3,2,2,3 refreshes and 75 Hz as 1,1,1,2, a judder that made movement and turning feel off.
        const now = performance.now();
        const gap = now - (this.lastTickAt ?? now);
        this.lastTickAt = now;
        if (gap > 2 && gap < 50) this.refreshMs = this.refreshMs ? this.refreshMs * 0.95 + gap * 0.05 : gap;
        this.skipped = (this.skipped ?? 0) + 1;
        if (this.skipped < frameSkip(this.refreshMs, this.maxFps)) return;
        this.skipped = 0;
        this.lastFrameAt = now;
      } else this.lastFrameAt = performance.now();
      try { fn(); this.loopFails = 0; } catch (e) {
        // logged with its stack the first time, then every 600th failure in a row (so a frame failing every time is seen)
        this.loopFails = (this.loopFails ?? 0) + 1;
        if (!this.loopError || this.loopFails % 600 === 1) console.error(`frame failed (${this.loopFails} in a row)`, e, e?.stack);
        this.loopError = e;
      }
    };
    requestAnimationFrame(tick);
  }
  // The context is given up at once (its GPU memory with it): each game mount (re-entering the world, every HMR
  // update in dev) makes a new canvas and renderer, and the old ones' contexts held all their textures until GC.
  dispose() {
    this.loop = null;
    this.disposed = true;
    this.lostNotice(false);
    this.gl.getExtension('WEBGL_lose_context')?.loseContext();
  }
  forceContextLoss() { this.gl.getExtension('WEBGL_lose_context')?.loseContext(); }

  // ---- GL setup --------------------------------------------------------------------------

  makeProgram(vs, fs, attribs = null) {
    const gl = this.gl;
    const sh = (type, src) => {
      const s = gl.createShader(type);
      gl.shaderSource(s, src);
      gl.compileShader(s);
      if (!gl.getShaderParameter(s, gl.COMPILE_STATUS)) throw new Error(gl.getShaderInfoLog(s));
      return s;
    };
    const p = gl.createProgram();
    gl.attachShader(p, sh(gl.VERTEX_SHADER, vs));
    gl.attachShader(p, sh(gl.FRAGMENT_SHADER, fs));
    if (attribs) for (const a in attribs) if (attribs[a] >= 0) gl.bindAttribLocation(p, attribs[a], a);
    gl.linkProgram(p);
    if (!gl.getProgramParameter(p, gl.LINK_STATUS)) throw new Error(gl.getProgramInfoLog(p));
    return p;
  }

  locations(p) {
    const gl = this.gl, loc = { a: {}, u: {} };
    for (const a of ['position', 'normal', 'uv', 'uv1', 'uv2', 'color', 'imat0', 'imat1', 'imat2', 'imat3', 'icolor', 'skinIndex', 'skinWeight', 'ibone', 'ilight', 'spanE']) loc.a[a] = gl.getAttribLocation(p, a);
    const n = gl.getProgramParameter(p, gl.ACTIVE_UNIFORMS);
    for (let i = 0; i < n; i++) { const u = gl.getActiveUniform(p, i); loc.u[u.name] = gl.getUniformLocation(p, u.name); }
    return loc;
  }

  makeWhite() {
    const gl = this.gl, t = gl.createTexture();
    gl.bindTexture(gl.TEXTURE_2D, t);
    gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA, 1, 1, 0, gl.RGBA, gl.UNSIGNED_BYTE, new Uint8Array([255, 255, 255, 255]));
    return t;
  }

  // ---- geometry ----------------------------------------------------------------------------

  // GPU buffers for a three.js BufferGeometry, refreshed when an attribute's version changes.
  geometry(g) {
    const gl = this.gl;
    let e = this.geoms.get(g);
    if (!e) {
      e = { vao: gl.createVertexArray(), bufs: new Map(), index: null, indexVersion: -1, layout: new Map() };
      this.geoms.set(g, e);
      // geometry.dispose() frees its GPU buffers at once (before, only the garbage collector did, whenever it ran:
      // zone / cell / figure unloads piled GPU memory up until the context was lost - a black screen)
      if (g.addEventListener && !g.__glDispose) g.addEventListener('dispose', (g.__glDispose = disposer('freeGeometry', g)));
    }
    gl.bindVertexArray(e.vao);
    // The VAO keeps its attribute arrays: an attribute is (re)pointed when it appears, goes or changes its item size,
    // and uploaded when its version changes; otherwise a draw only binds the VAO (it re-set them all every draw).
    for (const name of ['position', 'normal', 'uv', 'uv1', 'uv2', 'color', 'skinIndex', 'skinWeight']) {
      const attr = g.attributes[name];
      const at = this.loc.a[name];
      if (at < 0) continue;
      const was = e.layout.get(name);
      if (!attr) { if (was !== null) { gl.disableVertexAttribArray(at); e.layout.set(name, null); } continue; }
      if (was && was.attr === attr && was.size === attr.itemSize && was.buf.version === attr.version) continue;
      const b = this.upload(e, name, attr, gl.ARRAY_BUFFER);
      if (was && was.attr === attr && was.size === attr.itemSize) continue;
      gl.enableVertexAttribArray(at);
      gl.vertexAttribPointer(at, attr.itemSize, gl.FLOAT, false, 0, 0);
      e.layout.set(name, { attr, size: attr.itemSize, buf: b });
    }
    if (g.index) {
      if (!e.index) e.index = gl.createBuffer();
      gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, e.index);
      if (e.indexVersion !== g.index.version) {
        gl.bufferData(gl.ELEMENT_ARRAY_BUFFER, g.index.array, gl.STATIC_DRAW);
        e.indexVersion = g.index.version;
        e.indexType = g.index.array instanceof Uint32Array ? gl.UNSIGNED_INT : gl.UNSIGNED_SHORT;
      }
    }
    return e;
  }

  upload(e, name, attr, target) {
    const gl = this.gl;
    const perMesh = name === 'instanceMatrix' || name === 'instanceColor';
    let b = perMesh ? null : e.bufs.get(name);
    if (!perMesh && !b) { b = { buf: gl.createBuffer(), version: -1, size: 0 }; e.bufs.set(name, b); }
    // Per-instance data belongs to the mesh, not the geometry: many InstancedMeshes share one geometry (fixtures are
    // instanced per model AND per streaming cell, game/world.js), and their attributes' versions can be equal, so a
    // buffer cached on the geometry drew one cell's instances for every cell (the Caer Renaris pines vanished,
    // 2026-10-11). Each instance attribute keeps its own buffer.
    if (perMesh) {
      this.instanceBufs ??= new WeakMap();
      b = this.instanceBufs.get(attr);
      if (!b) { b = { buf: gl.createBuffer(), version: -1, size: 0 }; this.instanceBufs.set(attr, b); }
    }
    gl.bindBuffer(target, b.buf);
    if (b.version !== attr.version) {
      const data = attr.array instanceof Float32Array ? attr.array : new Float32Array(attr.array);
      if (b.size === data.byteLength) gl.bufferSubData(target, 0, data);
      else { gl.bufferData(target, data, attr.usage === 35048 ? gl.DYNAMIC_DRAW : gl.STATIC_DRAW); b.size = data.byteLength; }
      b.version = attr.version;
    }
    return b;
  }

  instances(e, mesh, sortable = false) {
    const gl = this.gl;
    const attr = mesh.instanceMatrix;
    const order = sortable ? this.instanceOrder(mesh) : null;
    if (order) this.uploadOrdered(attr, order, 16); else this.upload(e, 'instanceMatrix', attr, gl.ARRAY_BUFFER);
    for (let i = 0; i < 4; i++) {
      const at = this.loc.a[IMAT[i]];
      gl.enableVertexAttribArray(at);
      gl.vertexAttribPointer(at, 4, gl.FLOAT, false, 64, i * 16);
      gl.vertexAttribDivisor(at, 1);
    }
    const ic = this.loc.a.icolor;
    if (mesh.instanceColor && ic >= 0) {
      if (order) this.uploadOrdered(mesh.instanceColor, order, 3); else this.upload(e, 'instanceColor', mesh.instanceColor, gl.ARRAY_BUFFER);
      gl.enableVertexAttribArray(ic);
      gl.vertexAttribPointer(ic, 3, gl.FLOAT, false, 0, 0);
      gl.vertexAttribDivisor(ic, 1);
    } else if (ic >= 0) gl.disableVertexAttribArray(ic);
    const il = this.loc.a.ilight;
    if (il >= 0) { gl.disableVertexAttribArray(il); gl.vertexAttribDivisor(il, 0); }
  }

  // The draw order of an opaque instanced mesh's instances, nearest to the camera (this.instCam, the main pass's) first,
  // or null when it is the stored order (or the mesh has too many to sort each frame). Same pixels as the stored order
  // (depth tested and written, not blended), and hidden instances' fragments are rejected before they are shaded.
  instanceOrder(mesh) {
    const n = mesh.count, cam = this.instCam;
    if (!this.instanceSort || !cam || n < 2 || n > 512) return null;
    const S = (this.instSortScratch ??= { d: new Float64Array(512), idx: new Uint16Array(512) });
    const a = mesh.instanceMatrix.array, w = mesh.matrixWorld.elements, d = S.d, idx = S.idx;
    // the camera in the mesh's frame would need an inverse; the instances' world positions are cheap enough
    for (let i = 0; i < n; i++) {
      const x = a[i * 16 + 12], y = a[i * 16 + 13], z = a[i * 16 + 14];
      const wx = w[0] * x + w[4] * y + w[8] * z + w[12] - cam[0], wy = w[1] * x + w[5] * y + w[9] * z + w[13] - cam[1], wz = w[2] * x + w[6] * y + w[10] * z + w[14] - cam[2];
      d[i] = wx * wx + wy * wy + wz * wz;
      idx[i] = i;
    }
    const v = idx.subarray(0, n);
    v.sort((p, q) => d[p] - d[q] || p - q);
    for (let i = 0; i < n; i++) if (v[i] !== i) return v;
    return null;
  }

  // An instance attribute uploaded in `order` (instanceOrder) to its own buffer, kept while the order and the
  // attribute's version stay (the stored-order copy is upload()'s).
  uploadOrdered(attr, order, size) {
    const gl = this.gl;
    this.orderedBufs ??= new WeakMap();
    let b = this.orderedBufs.get(attr);
    if (!b) { b = { buf: gl.createBuffer(), version: -1, order: new Uint16Array(0), data: new Float32Array(0) }; this.orderedBufs.set(attr, b); }
    gl.bindBuffer(gl.ARRAY_BUFFER, b.buf);
    const n = order.length;
    let same = b.version === attr.version && b.order.length === n;
    if (same) for (let i = 0; i < n; i++) if (b.order[i] !== order[i]) { same = false; break; }
    if (same) return b;
    if (b.order.length !== n) b.order = new Uint16Array(n);
    b.order.set(order);
    if (b.data.length !== n * size) b.data = new Float32Array(n * size);
    const src = attr.array, out = b.data;
    for (let i = 0; i < n; i++) { const s0 = order[i] * size, d0 = i * size; for (let j = 0; j < size; j++) out[d0 + j] = src[s0 + j]; }
    gl.bufferData(gl.ARRAY_BUFFER, out, gl.DYNAMIC_DRAW);
    b.version = attr.version;
    return b;
  }

  noInstances() {
    const gl = this.gl;
    for (let i = 0; i < 4; i++) { const at = this.loc.a[IMAT[i]]; if (at >= 0) { gl.disableVertexAttribArray(at); gl.vertexAttribDivisor(at, 0); } }
    const ic = this.loc.a.icolor;
    if (ic >= 0) { gl.disableVertexAttribArray(ic); gl.vertexAttribDivisor(ic, 0); }
    const ib = this.loc.a.ibone;
    if (ib >= 0) { gl.disableVertexAttribArray(ib); gl.vertexAttribDivisor(ib, 0); }
    const il = this.loc.a.ilight;
    if (il >= 0) { gl.disableVertexAttribArray(il); gl.vertexAttribDivisor(il, 0); }
  }

  // ---- GPU skinning ------------------------------------------------------------------------

  // The first texel of a figure's palette (userData.gpuSkin) in this render's bone texture, placing it on first use.
  boneBase(sk) {
    const B = this.bones;
    let slot = B.slots.get(sk);
    if (slot && slot.frame === B.frame) return slot.base;
    const base = B.used, texels = sk.count * 3;
    if ((base + texels) * 4 > B.data.length) {
      const grown = new Float32Array(Math.max(B.data.length * 2, (base + texels) * 4, 1024 * 4 * 16));
      grown.set(B.data.subarray(0, base * 4));
      B.data = grown;
    }
    B.data.set(sk.palette.subarray(0, sk.count * 12), base * 4);
    B.used = base + texels;
    if (!slot) B.slots.set(sk, (slot = { frame: 0, base: 0 }));
    slot.frame = B.frame;
    slot.base = base;
    return base;
  }

  // Uploads the palettes placed since the last upload (whole 1024-texel rows), growing the texture as needed.
  flushBones() {
    const gl = this.gl, B = this.bones;
    if (B.used <= B.dirtyFrom) return;
    const need = Math.ceil(B.used / 1024);
    let from = Math.floor(B.dirtyFrom / 1024);
    gl.activeTexture(gl.TEXTURE0 + BONE_UNIT);
    gl.bindTexture(gl.TEXTURE_2D, B.tex);
    if (need > B.rows) {
      B.rows = Math.max(need, B.rows * 2, 16);
      gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA32F, 1024, B.rows, 0, gl.RGBA, gl.FLOAT, null);
      gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.NEAREST);
      gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, gl.NEAREST);
      from = 0;
    }
    if ((B.data.length >> 12) < need) {
      const grown = new Float32Array(need * 4096);
      grown.set(B.data);
      B.data = grown;
    }
    gl.pixelStorei(gl.UNPACK_FLIP_Y_WEBGL, false);
    gl.texSubImage2D(gl.TEXTURE_2D, 0, 0, from, 1024, need - from, gl.RGBA, gl.FLOAT, B.data, from * 4096);
    gl.activeTexture(gl.TEXTURE0);
    B.dirtyFrom = B.used;
  }

  objId(o) {
    let id = this.objIds.get(o);
    if (!id) { id = this.objIdNext++; this.objIds.set(o, id); }
    return id;
  }

  // Whether a figure part within 1500 of the player takes the static shadow map (FRAG figureShadow)
  figureShadowed(o, mat) {
    const ff = mat.userData?.figure && this.figureShadowFeet;
    if (!ff) return false;
    const m = o.matrixWorld.elements, dx = m[12] - ff[0], dz = m[14] - ff[2];
    return dx * dx + dz * dz < 1500 * 1500;
  }

  // Opaque GPU-skinned meshes that would set the same state go into one instanced draw. A batch takes the place of its
  // first mesh (the opaque pass is depth tested, so the order among them does not change the picture). Returns the draw
  // list: meshes and { batch } items. Meshes are grouped by what their draw sets, not by object: the geometry by
  // content (geoContentId: Rigs of different templates of one figure carry equal copies of a part), the material by
  // the state draw() reads from it (matSigId: every template clones its materials), render order, emblem and figure
  // shadow. A figure's zone lights (zoneLightPick: its 3 nearest lights, a sun room's ambient and sun) go per instance
  // into the bone texture (lightBlock; vertex shader `ilight`), so figures under different lights share a draw; other
  // skinned meshes keep their lights in the key. this.figureBatch = false: the previous grouping (batchSkinnedPrev),
  // for A/B checks.
  batchSkinned(opaque) {
    if (this.figureBatch === false) return this.batchSkinnedPrev(opaque);
    const S = (this.bs ??= { ids: [], counts: new Map(), groups: new Map(), out: [], items: [], zlIds: new Map(), lights: [new Map(), new Map()] });
    const frame = this.bones.frame, n = opaque.length, ids = S.ids, counts = S.counts, groups = S.groups, out = S.out;
    ids.length = n;
    counts.clear();
    groups.clear();
    S.lights[0].clear();
    S.lights[1].clear();
    if (S.zlIds.size > 4000) S.zlIds.clear();
    let nOut = 0; // (out filled by index, cut to length after: see render)
    for (let i = 0; i < n; i++) {
      const id = this.skinStaticId(opaque[i], frame);
      ids[i] = id;
      if (id) counts.set(id, (counts.get(id) ?? 0) + 1);
    }
    const zlOn = !!this.zl;
    let items = 0, total = 0;
    for (let i = 0; i < n; i++) {
      const o = opaque[i], id = ids[i];
      // a mesh no other candidate could share a draw with keeps its place
      if (!id || counts.get(id) < 2) { out[nOut++] = o; continue; }
      const mat = o.material, fig = !!mat.userData?.figure;
      let key = id * 2 + (this.figureShadowed(o, mat) ? 1 : 0);
      if (zlOn && !fig) {
        const z = this.zoneLightPick(o, o.geometry, false), zk = (z.zk ??= `${z.sunny ? 1 : 0}${z.key}`);
        let zid = S.zlIds.get(zk);
        if (zid == null) S.zlIds.set(zk, (zid = S.zlIds.size + 1));
        key = -(key * 8192 + zid) - 1;
      }
      const grp = groups.get(key);
      if (grp) { grp.batch.push(o); total++; continue; }
      const it = (S.items[items++] ??= { batch: [], offset: 0, lights: false, stride: 72 });
      it.batch.length = 0;
      it.batch.push(o);
      it.lights = zlOn && fig;
      groups.set(key, it);
      out[nOut++] = it;
    }
    out.length = nOut;
    // the instance data of every batch of more than one, in one buffer: world matrix (16), bone base, light block + 1
    // (0: the draw's uniforms)
    if (total) {
      total += groups.size;
      const BB = this.batchBuf;
      if (BB.data.length < total * 18) BB.data = new Float32Array(Math.max(total * 18, BB.data.length * 2));
      const d = BB.data;
      let at = 0;
      for (let i = 0; i < out.length; i++) {
        const it = out[i];
        if (!it.batch || it.batch.length < 2) continue;
        it.offset = at;
        for (const o of it.batch) {
          const k = at * 18;
          d.set(o.matrixWorld.elements, k);
          d[k + 16] = this.boneBase(o.userData.gpuSkin);
          d[k + 17] = it.lights ? this.lightBlock(this.zoneLightPick(o, o.geometry, true)) + 1 : 0;
          at++;
        }
      }
      const gl = this.gl;
      gl.bindBuffer(gl.ARRAY_BUFFER, BB.buf);
      if (BB.size < at * 72) { BB.size = BB.data.byteLength; gl.bufferData(gl.ARRAY_BUFFER, BB.size, gl.DYNAMIC_DRAW); }
      gl.bufferSubData(gl.ARRAY_BUFFER, 0, d, 0, at * 18);
    }
    for (let i = 0; i < out.length; i++) { const it = out[i]; if (it.batch && it.batch.length === 1) out[i] = it.batch[0]; }
    return out;
  }

  // A batchable skinned mesh's grouping id (0: not batchable): equal ids draw the same geometry content with the same
  // material state, render order and emblem. Kept per mesh while its parts' ids stay.
  skinStaticId(o, frame) {
    if (!o.userData?.gpuSkin || !o.isMesh || o.isInstancedMesh) return 0;
    const mat = o.material, g = o.geometry;
    if (Array.isArray(mat) || mat.transparent || mat.wireframe || !mat.visible || g.userData?.billboard) return 0; // a wireframe draw is its own (drawWireframe)
    const gid = this.geoContentId(g, frame), mid = this.matSigId(mat, frame);
    const emb = o.userData.engineEmblem ?? mat.userData?.engineEmblem, eid = emb ? this.objId(emb) : 0;
    const M = (this.bsMesh ??= new WeakMap());
    let r = M.get(o);
    if (r && r.gid === gid && r.mid === mid && r.ro === o.renderOrder && r.eid === eid) return r.id;
    const T = (this.bsStatic ??= new Map()), k = `${gid}|${mid}|${o.renderOrder}|${eid}`;
    let id = T.get(k);
    if (id == null) T.set(k, (id = T.size + 1));
    if (!r) M.set(o, (r = {}));
    r.gid = gid; r.mid = mid; r.ro = o.renderOrder; r.eid = eid; r.id = id;
    return id;
  }

  // Geometries with equal content share an id: the attributes geometry() uploads (array type, item size, every byte),
  // the index, the draw range; a fixture's own lights keep a geometry to itself. Checked again when an attribute,
  // its version, the index or the draw range changes.
  geoContentId(g, frame) {
    const C = (this.geoContent ??= { recs: new WeakMap(), byHash: new Map(), next: 1 });
    let r = C.recs.get(g);
    if (r && r.frame === frame) return r.id;
    const inputs = geoInputs(g, (C.scratch ??= []));
    if (r && sameList(r.inputs, inputs)) { r.frame = frame; return r.id; }
    C.scratch = null; // kept as r.inputs below
    let id;
    if (g.userData?.nifLights) id = C.next++;
    else {
      const arrays = geoArrays(g);
      let h = 2166136261;
      for (const a of arrays) h = typeof a === 'number' ? Math.imul(h ^ a, 16777619) : hashBytes(a, h);
      h >>>= 0;
      const list = C.byHash.get(h) ?? [];
      const hit = list.find((e) => sameArrays(e.arrays, arrays));
      if (hit) id = hit.id;
      else { id = C.next++; list.push({ arrays, id }); C.byHash.set(h, list); }
    }
    if (!r) C.recs.set(g, (r = {}));
    r.frame = frame; r.inputs = inputs; r.id = id;
    return id;
  }

  // Materials whose draw state is equal share an id: the fields draw() reads (colours, opacity, alpha test, sides,
  // depth, blending, fog, vertex colours, the map by object) and userData by value (textures by object, deeper or
  // non-plain objects by object). Checked again when one of those fields or a top-level userData value changes.
  matSigId(mat, frame) {
    const C = (this.matSigs ??= { recs: new WeakMap(), ids: new Map() });
    let r = C.recs.get(mat);
    if (r && r.frame === frame) return r.id;
    const snap = matSnapshot(mat, (C.scratch ??= []));
    if (r && sameList(r.snap, snap)) { r.frame = frame; return r.id; }
    C.scratch = null; // kept as r.snap below
    const ser = (v, depth) => {
      if (v == null) return '_';
      const t = typeof v;
      if (t === 'number') return Object.is(v, -0) ? 'n-0' : `n${v}`;
      if (t === 'boolean') return v ? 'b1' : 'b0';
      if (t === 'string') return `s${JSON.stringify(v)}`;
      if (t !== 'object') return `x${this.objId(v)}`;
      if (v.isTexture) return `t${this.objId(v)}`;
      if (Array.isArray(v) || ArrayBuffer.isView(v)) { let s = '['; for (let i = 0; i < v.length; i++) s += `${ser(v[i], depth + 1)},`; return `${s}]`; }
      if (depth < 3 && Object.getPrototypeOf(v) === Object.prototype) {
        let s = '{';
        for (const k of Object.keys(v).sort()) s += `${JSON.stringify(k)}:${ser(v[k], depth + 1)},`;
        return `${s}}`;
      }
      return `o${this.objId(v)}`;
    };
    let sig = '';
    for (let i = 0; i < MAT_SNAP_FIELDS; i++) if (i !== MAT_SNAP_UD) sig += `${ser(snap[i], 0)}|`;
    sig += ser(mat.userData, 0);
    let id = C.ids.get(sig);
    if (id == null) C.ids.set(sig, (id = C.ids.size + 1));
    if (!r) C.recs.set(mat, (r = {}));
    r.frame = frame; r.snap = snap; r.id = id;
    return id;
  }

  // Texels of the bone texture for this render (after what is placed so far); returns the first.
  boneAlloc(texels) {
    const B = this.bones, base = B.used;
    if ((base + texels) * 4 > B.data.length) {
      const grown = new Float32Array(Math.max(B.data.length * 2, (base + texels) * 4, 1024 * 4 * 16));
      grown.set(B.data.subarray(0, base * 4));
      B.data = grown;
    }
    B.used = base + texels;
    return base;
  }

  // A figure's zone lights (a zoneLightPick) as the uniforms zoneLightList sets, in the bone texture for a batch's
  // vertex shader: (count, no player light), ambient, sun, then each light's view position, colour, attenuation. One
  // block per pick key and sun-room state a render; returns its first texel.
  lightBlock(pick) {
    const M = this.bs.lights[pick.sunny ? 1 : 0];
    let base = M.get(pick.key);
    if (base !== undefined) return base;
    const list = pick.list, n = list?.length ?? 0;
    base = this.boneAlloc(3 + 3 * n);
    const d = this.bones.data, c = pick.sunny ? this.clBase.sunRoom : this.clBase;
    let k = base * 4;
    d[k] = n; d[k + 1] = pick.noPlayer ? 1 : 0; d[k + 2] = 0; d[k + 3] = 0;
    d[k + 4] = c.ambient[0]; d[k + 5] = c.ambient[1]; d[k + 6] = c.ambient[2]; d[k + 7] = 0;
    d[k + 8] = c.sun[0]; d[k + 9] = c.sun[1]; d[k + 10] = c.sun[2]; d[k + 11] = 0;
    k += 12;
    for (let i = 0; i < n; i++, k += 12) {
      const l = list[i];
      d[k] = l.view[0]; d[k + 1] = l.view[1]; d[k + 2] = l.view[2]; d[k + 3] = 0;
      d[k + 4] = l.color[0]; d[k + 5] = l.color[1]; d[k + 6] = l.color[2]; d[k + 7] = 0;
      d[k + 8] = l.att[0]; d[k + 9] = l.att[1]; d[k + 10] = l.att[2]; d[k + 11] = 0;
    }
    M.set(pick.key, base);
    return base;
  }

  // The grouping before 2026-10-12 round 3 (geometry and material by object, zone lights in the key); this.figureBatch
  // = false.
  batchSkinnedPrev(opaque) {
    const out = [], groups = new Map();
    const can = (o, mat, g) => !!o.userData?.gpuSkin && o.isMesh && !o.isInstancedMesh && !Array.isArray(mat) && !mat.transparent && !mat.wireframe && mat.visible && !g.userData?.billboard;
    // a mesh whose geometry no other candidate draws is a batch of one: it keeps its place without a key (most
    // figures: one template each in a crowd of different monsters)
    const users = (this.batchUsers ??= new Map());
    users.clear();
    for (const o of opaque) if (can(o, o.material, o.geometry)) users.set(o.geometry, (users.get(o.geometry) ?? 0) + 1);
    for (const o of opaque) {
      const mat = o.material, g = o.geometry;
      if (!can(o, mat, g) || users.get(g) < 2) { out.push(o); continue; }
      const emb = o.userData?.engineEmblem ?? mat.userData?.engineEmblem;
      let key = `${this.objId(g)}|${this.objId(mat)}|${o.renderOrder}|${emb ? this.objId(emb) : 0}|${this.figureShadowed(o, mat) ? 1 : 0}`;
      if (this.zl) { const z = this.zoneLightPick(o, g, !!mat.userData?.figure); key += `|${z.sunny ? 1 : 0}|${z.key}`; }
      const grp = groups.get(key);
      if (grp) { grp.batch.push(o); continue; }
      const item = { batch: [o] };
      groups.set(key, item);
      out.push(item);
    }
    // the instance data of every batch of more than one, in one buffer: world matrix (16) + bone base (1)
    let n = 0;
    for (const it of out) if (it.batch?.length > 1) n += it.batch.length;
    if (!n) return out.map((it) => (it.batch ? it.batch[0] : it));
    const BB = this.batchBuf;
    if (BB.data.length < n * 17) BB.data = new Float32Array(Math.max(n * 17, BB.data.length * 2));
    const d = BB.data;
    let at = 0;
    for (const it of out) {
      if (!it.batch || it.batch.length < 2) continue;
      it.offset = at;
      for (const o of it.batch) {
        d.set(o.matrixWorld.elements, at * 17);
        d[at * 17 + 16] = this.boneBase(o.userData.gpuSkin);
        at++;
      }
    }
    const gl = this.gl;
    gl.bindBuffer(gl.ARRAY_BUFFER, BB.buf);
    if (BB.size < n * 68) { BB.size = BB.data.byteLength; gl.bufferData(gl.ARRAY_BUFFER, BB.size, gl.DYNAMIC_DRAW); }
    gl.bufferSubData(gl.ARRAY_BUFFER, 0, d, 0, n * 17);
    return out.map((it) => (it.batch && it.batch.length === 1 ? it.batch[0] : it));
  }

  // Points the geometry's VAO at a batch's instance data (imat0-3, ibone and ilight, divisor 1). item.stride: 72 bytes
  // an instance (batchSkinned), absent 68 (batchSkinnedPrev, no light block).
  batchInstances(item) {
    const gl = this.gl, A = this.loc.a, stride = item.stride ?? 68, off = item.offset * stride;
    gl.bindBuffer(gl.ARRAY_BUFFER, this.batchBuf.buf);
    for (let i = 0; i < 4; i++) {
      const at = A[IMAT[i]];
      gl.enableVertexAttribArray(at);
      gl.vertexAttribPointer(at, 4, gl.FLOAT, false, stride, off + i * 16);
      gl.vertexAttribDivisor(at, 1);
    }
    gl.enableVertexAttribArray(A.ibone);
    gl.vertexAttribPointer(A.ibone, 1, gl.FLOAT, false, stride, off + 64);
    gl.vertexAttribDivisor(A.ibone, 1);
    if (A.ilight >= 0) {
      if (stride === 72) {
        gl.enableVertexAttribArray(A.ilight);
        gl.vertexAttribPointer(A.ilight, 1, gl.FLOAT, false, 72, off + 68);
        gl.vertexAttribDivisor(A.ilight, 1);
      } else { gl.disableVertexAttribArray(A.ilight); gl.vertexAttribDivisor(A.ilight, 0); }
    }
    if (A.icolor >= 0) { gl.disableVertexAttribArray(A.icolor); gl.vertexAttribDivisor(A.icolor, 0); }
  }

  // ---- textures ----------------------------------------------------------------------------

  texture(t) {
    if (!t) return null;
    const gl = this.gl;
    let e = this.textures.get(t);
    if (e && e.version === t.version) return e.tex;
    // pixels dropped after upload (releasePixels): fetched again first; until then the old copy, if any, is drawn
    if (t.userData?.released) { reloadPixels(t); return e?.tex ?? null; }
    const img = t.image;
    const compressed = !!t.isCompressedTexture;
    if (!compressed && !img) return null;
    if (!e) {
      e = { tex: gl.createTexture(), version: -1 };
      this.textures.set(t, e);
      if (t.addEventListener && !t.__glDispose) t.addEventListener('dispose', (t.__glDispose = disposer('freeTexture', t)));
    }
    gl.bindTexture(gl.TEXTURE_2D, e.tex);
    gl.pixelStorei(gl.UNPACK_FLIP_Y_WEBGL, !!t.flipY);
    gl.pixelStorei(gl.UNPACK_PREMULTIPLY_ALPHA_WEBGL, false);
    let mips = false;
    if (compressed && t.format === 1023) {
      // uncompressed DDS pixels, already expanded to RGBA per level
      t.mipmaps.forEach((m, i) => gl.texImage2D(gl.TEXTURE_2D, i, gl.RGBA, m.width, m.height, 0, gl.RGBA, gl.UNSIGNED_BYTE, m.data));
      mips = t.mipmaps.length > 1;
      if (mips) gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAX_LEVEL, t.mipmaps.length - 1);
    } else if (compressed) {
      const fmt = this.compressedFormat(t.format);
      if (!fmt || !t.mipmaps?.length) return null;
      t.mipmaps.forEach((m, i) => gl.compressedTexImage2D(gl.TEXTURE_2D, i, fmt, m.width, m.height, 0, m.data));
      mips = t.mipmaps.length > 1;
      if (mips) gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAX_LEVEL, t.mipmaps.length - 1);
    } else if (t.isDataTexture || img.data) {
      gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA, img.width, img.height, 0, gl.RGBA, gl.UNSIGNED_BYTE, img.data);
      mips = t.generateMipmaps !== false;
      if (mips) gl.generateMipmap(gl.TEXTURE_2D);
    } else {
      gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA, gl.RGBA, gl.UNSIGNED_BYTE, img);
      mips = t.generateMipmaps !== false;
      if (mips) gl.generateMipmap(gl.TEXTURE_2D);
    }
    const wrap = (w) => (w === 1001 ? gl.CLAMP_TO_EDGE : w === 1002 ? gl.MIRRORED_REPEAT : gl.REPEAT);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_S, wrap(t.wrapS));
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, wrap(t.wrapT));
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, t.magFilter === 1003 ? gl.NEAREST : gl.LINEAR);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, mips ? gl.LINEAR_MIPMAP_LINEAR : gl.LINEAR);
    if (this.aniso && mips) gl.texParameterf(gl.TEXTURE_2D, this.aniso.TEXTURE_MAX_ANISOTROPY_EXT, Math.min(t.anisotropy || 1, 8));
    e.version = t.version;
    if (t.userData?.reload && this.releasePixels !== false) releasePixels(t);
    return e.tex;
  }

  compressedFormat(f) {
    const s = this.s3tc;
    if (!s) return null;
    // three.js constants for DXT1/3/5
    if (f === 33776) return s.COMPRESSED_RGB_S3TC_DXT1_EXT;
    if (f === 33777) return s.COMPRESSED_RGBA_S3TC_DXT1_EXT;
    if (f === 33778) return s.COMPRESSED_RGBA_S3TC_DXT3_EXT;
    if (f === 33779) return s.COMPRESSED_RGBA_S3TC_DXT5_EXT;
    return null;
  }

  // ---- frame -------------------------------------------------------------------------------

  // The opaque list (sorted by render order) reordered: draws whose bounding sphere comes within depthSortNear of the
  // camera first, nearest first (they cover most of the screen: drawn front to back, the early depth test rejects
  // what they hide before it is shaded - the forest's leaf cards were ~2/3 of the GPU's time at 3440x1440), then the
  // rest so that draws sharing state follow each other: by material, map texture, geometry (material first: its ~25
  // uniforms are most of a draw's; sorting by texture first interleaved figures' parts and sent MORE uniforms, 7,100
  // against 4,400 a frame in the A/B scene). Only draws whose order cannot show move - depth tested, depth written,
  // not blended (the nearest fragment wins whatever the order; equal depths aside) - and never across a render order
  // change or a draw that is order dependent (no depth test or write, blended: the backdrop's layers); those stay where
  // they were. this.stateSort = false: as gathered (A/B checks); this.depthSortNear = 0: state order only.
  // (`out`: the list to fill, render's own kept one; the mirror pass's gets a new one; `depth`: use __engineNear,
  // which the main pass's culling sets)
  sortByState(list, out = [], depth = false) {
    const n = list.length;
    if (!this.stateSort || n < 2) return list;
    let K = this.sortKeys;
    if (!K || K.cap < n) K = this.sortKeys = { cap: n * 2, k: new Float64Array(n * 10), idx: [] };
    const k = K.k, idx = K.idx, near = depth ? this.depthSortNear : 0;
    idx.length = n;
    let seg = 0, ro = list[0].renderOrder;
    for (let i = 0; i < n; i++) {
      const o = list[i], m = Array.isArray(o.material) ? o.material[0] : o.material;
      const free = !m.transparent && m.depthTest !== false && m.depthWrite !== false;
      if (!free || o.renderOrder !== ro) { seg++; ro = o.renderOrder; }
      const d = free && near > 0 ? o.__engineNear ?? near : near;
      k[i * 5] = seg;
      k[i * 5 + 1] = d < near ? d : near;
      k[i * 5 + 2] = free ? m.id ?? 0 : 0;
      k[i * 5 + 3] = free ? m.map?.id ?? 0 : 0;
      k[i * 5 + 4] = free ? o.geometry?.id ?? 0 : 0;
      if (!free) seg++;
      idx[i] = i;
    }
    idx.sort((a, b) => k[a * 5] - k[b * 5] || k[a * 5 + 1] - k[b * 5 + 1] || k[a * 5 + 2] - k[b * 5 + 2] || k[a * 5 + 3] - k[b * 5 + 3] || k[a * 5 + 4] - k[b * 5 + 4] || a - b);
    out.length = n;
    for (let i = 0; i < n; i++) out[i] = list[idx[i]];
    return out;
  }

  render(scene, camera) {
    const gl = this.gl, core = this.core, L = this.loc.u;
    if (!core || this.contextLost || gl.isContextLost()) return;
    scene.updateMatrixWorld();
    if (!camera.parent) camera.updateMatrixWorld();
    if (!this.cameraSane(camera)) return;
    const canvas = this.domElement;
    gl.viewport(0, 0, canvas.width, canvas.height);
    const bg = scene.background?.isColor ? scene.background : null;
    // this pass's lists, kept on the renderer and refilled (no new arrays or closures a frame)
    const R = (this.pass ??= { items: [], cull: [], drawn: [], opaque: [], blend: [], lights: { hemi: null, sun: null, point: null }, bg: null, visit: null });
    const bgS = bg ? (R.bg ??= bg.clone()).copy(bg).convertLinearToSRGB?.() ?? bg : null;
    gl.clearColor(bgS?.r ?? 0, bgS?.g ?? 0, bgS?.b ?? 0, bgS || !this.alpha ? 1 : 0);
    gl.clearDepth(1);
    gl.depthMask(true);
    gl.clear(gl.COLOR_BUFFER_BIT | gl.DEPTH_BUFFER_BIT);

    // view-projection and frustum in WebAssembly
    this.mView.view().set(camera.matrixWorldInverse.elements);
    this.mProj.view().set(camera.projectionMatrix.elements);
    core.x.mat4Multiply(this.mViewProj.ptr, this.mProj.ptr, this.mView.ptr);
    core.x.frustumPlanes(this.planes.ptr, this.mViewProj.ptr);

    // gather
    // (filled by index and cut to length at the end, not emptied first: emptying an array drops its storage)
    const items = R.items, lights = R.lights;
    R.n = 0;
    lights.hemi = null; lights.sun = null; lights.point = null;
    R.visit ??= (o) => {
      if (o.isHemisphereLight) R.lights.hemi = o;
      else if (o.isDirectionalLight) R.lights.sun ??= o;
      else if (o.isPointLight && o.intensity > 0) R.lights.point ??= o;
      else if ((o.isMesh || o.isSprite || o.isPoints || o.isLine) && o.material && !o.material.isShaderMaterial && !o.material.isRawShaderMaterial) R.items[R.n++] = o;
    };
    scene.traverseVisible(R.visit);
    items.length = R.n;

    // cull in WebAssembly
    const cull = R.cull;
    let nc = 0;
    for (let i = 0; i < items.length; i++) { const o = items[i]; if (o.frustumCulled !== false && !o.isSprite) cull[nc++] = o; }
    cull.length = nc;
    if (cull.length > this.sphereCap) {
      if (this.spheres) { core.free(this.spheres.ptr); core.free(this.visible); }
      this.sphereCap = Math.max(256, cull.length * 2);
      this.spheres = core.floats(this.sphereCap * 4);
      this.visible = core.alloc(this.sphereCap);
    }
    if (cull.length) {
      const s = this.spheres.view(), ce = camera.matrixWorld.elements, cx = ce[12], cy = ce[13], cz = ce[14];
      for (let i = 0; i < cull.length; i++) {
        const o = cull[i], g = o.geometry;
        if (!g.boundingSphere) g.computeBoundingSphere();
        const bs = o.isInstancedMesh && o.boundingSphere ? o.boundingSphere : g.boundingSphere;
        const e = o.matrixWorld.elements;
        const c = bs.center;
        const scale = Math.sqrt(Math.max(e[0] * e[0] + e[1] * e[1] + e[2] * e[2], e[4] * e[4] + e[5] * e[5] + e[6] * e[6], e[8] * e[8] + e[9] * e[9] + e[10] * e[10]));
        s[i * 4] = e[0] * c.x + e[4] * c.y + e[8] * c.z + e[12];
        s[i * 4 + 1] = e[1] * c.x + e[5] * c.y + e[9] * c.z + e[13];
        s[i * 4 + 2] = e[2] * c.x + e[6] * c.y + e[10] * c.z + e[14];
        s[i * 4 + 3] = bs.radius * scale;
        // the nearest the sphere comes to the camera (sortByState's near-to-far order)
        const dx = s[i * 4] - cx, dy = s[i * 4 + 1] - cy, dz = s[i * 4 + 2] - cz, d = Math.sqrt(dx * dx + dy * dy + dz * dz) - s[i * 4 + 3];
        o.__engineNear = d > 0 ? d : 0;
      }
      core.x.cullSpheres(this.planes.ptr, this.spheres.ptr, cull.length, this.visible);
      const vis = core.u8;
      for (let i = 0; i < cull.length; i++) cull[i].__engineCulled = vis[this.visible + i] === 0;
    }

    const camPos = camera.matrixWorld.elements;
    const drawn = R.drawn, opaqueIn = R.opaque, blendIn = R.blend;
    let nd = 0, no = 0, nb = 0;
    // A negative render order is the backdrop (game/sky.js): game1127 draws its sky before the world with z test and
    // z write off (0x589177 / 0x58db2b), so its blended layers (cloud domes, sun, moon, stars) go first with the
    // opaque things, not after the world: drawn last with the depth test, the cloud domes (radius ~0.9 x the draw
    // distance) washed over every tree and hill farther than the dome (the 'green sheet' over the Caer Renaris pines).
    for (let i = 0; i < items.length; i++) {
      const o = items[i];
      if (o.frustumCulled !== false && !o.isSprite && o.__engineCulled) continue;
      drawn[nd++] = o;
      if (o.material.transparent && !(o.renderOrder < 0)) blendIn[nb++] = o; else opaqueIn[no++] = o;
    }
    drawn.length = nd; opaqueIn.length = no; blendIn.length = nb;
    const depthOf = (R.depthOf ??= (o) => {
      const e = o.matrixWorld.elements, c = R.camPos;
      return (e[12] - c[12]) ** 2 + (e[13] - c[13]) ** 2 + (e[14] - c[14]) ** 2;
    });
    R.camPos = camPos;
    const ic = (this.instCamPos ??= new Float64Array(3));
    ic[0] = camPos[12]; ic[1] = camPos[13]; ic[2] = camPos[14];
    this.instCam = ic; // instanceOrder (main pass only)
    const opaque = this.sortByState(opaqueIn.sort(byRenderOrder), (R.sorted ??= []), true);
    // effect batches (game/effectbatch.js) take their places entry by entry (fxInterleave)
    const blended = this.fxInterleave(blendIn, depthOf, camPos, camera);

    // game1127's Reflective water (mode 2, 0x56b4cf): the sky and the terrain seen from the camera mirrored in the
    // nearest water's plane, into a render target the water samples (scene.userData.waterReflection, game/play.js)
    // this render's palettes: placed from the start of the bone texture (boneBase), uploaded before the first draw
    this.bones.frame++;
    this.bones.used = 0;
    this.bones.dirtyFrom = 0;
    for (const o of drawn) if (o.userData?.gpuSkin) this.boneBase(o.userData.gpuSkin);
    if (this.reflection) this.reflection.on = false;
    const wr = scene.userData?.waterReflection;
    if (wr && drawn.some((o) => o.material.userData?.engineWater)) this.renderReflection(scene, camera, wr, lights);
    this.shadowOn = this.renderShadow(scene.userData?.projectedShadow);
    gl.viewport(0, 0, canvas.width, canvas.height);
    gl.useProgram(this.program);
    this.clipPlanes(true);
    gl.uniform1i(L.shadowOn, 0);
    gl.uniform1f(L.clipBelow, -1e30);
    if (this.shadowOn) {
      const maps = this.shadowMapList(scene.userData.projectedShadow);
      gl.uniformMatrix4fv(L.shadowMat, false, maps[0].matrix);
      if (L.shadowMat2) gl.uniformMatrix4fv(L.shadowMat2, false, (maps[1] ?? maps[0]).matrix);
      if (L.shadowMaps) gl.uniform1i(L.shadowMaps, maps.length);
    }
    gl.uniformMatrix4fv(L.view, false, camera.matrixWorldInverse.elements);
    gl.uniformMatrix4fv(L.proj, false, camera.projectionMatrix.elements);
    gl.uniform1f(L.logDepthFC, 2.0 / (Math.log(camera.far + 1.0) / Math.LN2));
    gl.uniform3f(L.cameraPos, camPos[12], camPos[13], camPos[14]);
    this.setLights(lights, camera, scene);
    // figures within 1500 of the player receive the static map (FRAG figureShadow; game1127 0x43075e, 0x57385a)
    const plf = scene.userData?.playerLight;
    this.figureShadowFeet = this.shadowOn && plf && this.shadowMapList(scene.userData.projectedShadow).length > 1 ? [plf.x, plf.y - 128, plf.z] : null;
    gl.enable(gl.DEPTH_TEST);
    gl.depthFunc(gl.LEQUAL);
    this.info.render.calls = 0;
    this.info.render.triangles = 0;
    const list = this.batchSkinned(opaque);
    this.flushBones();
    // The backdrop (sky, negative render order) heads the list, as game1127 draws it first, but it is drawn after the
    // opaque world that writes depth, on the far plane with the depth test (drawBackdrop): the pixels the world covers
    // are rejected before they are shaded (its three or four full-screen layers were over a third of the GPU's time
    // at 3440x1440). Same pixels: the layers blend only among themselves, opaque draws do not blend, and where a
    // depth-writing opaque draw covers a pixel it replaced the sky there anyway. It goes in before the first opaque
    // draw that does not write depth (or ignores it), so everything from there on keeps its order.
    const sky = (R.sky ??= []);
    let ns = 0, skyDone = false, skyOk = !!this.backdropProgram && this.backdropLate !== false && (!!gl.__umirror || !!(gl.__glcache?.enabled && this.backdropSync)); // backdropLate = false: drawn first (A/B checks)
    for (const o of list) {
      if (o.batch || !(o.renderOrder < 0)) break;
      if ((Array.isArray(o.material) ? o.material[0] : o.material).depthTest === false) skyOk = false;
      sky[ns++] = o;
    }
    sky.length = ns;
    for (let i = 0; i < list.length; i++) {
      const o = list[i];
      if (i < ns && skyOk) continue;
      if (!skyDone && skyOk && !o.batch) {
        const m = Array.isArray(o.material) ? o.material[0] : o.material;
        if (m.depthWrite === false || m.depthTest === false) { this.drawBackdrop(sky, camera); skyDone = true; }
      }
      if (o.batch) this.draw(o.batch[0], camera, o);
      else this.draw(o, camera);
    }
    if (!skyDone && skyOk) this.drawBackdrop(sky, camera);
    for (const o of blended) if (o.fxRunOf) this.fxRunDraw(o, camera); else this.draw(o, camera);
    this.clipPlanes(false);
    gl.bindVertexArray(null);
  }

  // The backdrop's draws with the backdrop program (VERT_BACKDROP / FRAG_BACKDROP), given the main program's uniforms.
  drawBackdrop(sky, camera) {
    if (!sky.length) return;
    const gl = this.gl;
    gl.useProgram(this.backdropProgram);
    this.syncBackdropUniforms();
    this.loc = this.backdropLoc;
    this.clipPlanes(false);
    try {
      for (const o of sky) this.draw(o, camera);
    } finally {
      this.loc = this.mainLoc;
      gl.useProgram(this.program);
      this.clipPlanes(true);
    }
  }

  // The near / far clip distances of the conservative-depth program (VERT conservativeDepth), on while it draws.
  clipPlanes(on) {
    const x = this.clipExt;
    if (!x) return;
    const gl = this.gl;
    if (on) { gl.enable(x.CLIP_DISTANCE0_WEBGL); gl.enable(x.CLIP_DISTANCE1_WEBGL); }
    else { gl.disable(x.CLIP_DISTANCE0_WEBGL); gl.disable(x.CLIP_DISTANCE1_WEBGL); }
  }

  // The spanE attribute of a triangle geometry (VERT conservativeDepth): per vertex, the longest edge of the
  // triangles round it (object units). Made again when the positions or the index change; a geometry that keeps
  // changing (more than 3 times) gets none and is drawn without early rejection. Returns whether it has one.
  spanAttr(g, e) {
    const gl = this.gl, at = this.loc.a.spanE, pos = g.attributes.position;
    if (at < 0 || !pos || pos.itemSize !== 3 || e.spanDynamic) return false;
    const iv = g.index ? g.index.version : -1;
    if (e.spanPos === pos && e.spanVer === pos.version && e.spanIndex === g.index && e.spanIv === iv) return e.spanOk;
    if (e.spanPos && ++e.spanChanges > 3) {
      e.spanDynamic = true;
      gl.disableVertexAttribArray(at);
      return (e.spanOk = false);
    }
    const a = pos.array, ix = g.index?.array, n = ix ? ix.length : pos.count, count = pos.count;
    const out = new Float32Array(count);
    let ok = true;
    for (let t = 0; t + 2 < n; t += 3) {
      const v0 = ix ? ix[t] : t, v1 = ix ? ix[t + 1] : t + 1, v2 = ix ? ix[t + 2] : t + 2;
      if (v0 >= count || v1 >= count || v2 >= count) { ok = false; break; }
      const i0 = v0 * 3, i1 = v1 * 3, i2 = v2 * 3;
      const ax = a[i0], ay = a[i0 + 1], az = a[i0 + 2], bx = a[i1], by = a[i1 + 1], bz = a[i1 + 2], cx = a[i2], cy = a[i2 + 1], cz = a[i2 + 2];
      const d0 = Math.sqrt((ax - bx) ** 2 + (ay - by) ** 2 + (az - bz) ** 2), d1 = Math.sqrt((bx - cx) ** 2 + (by - cy) ** 2 + (bz - cz) ** 2), d2 = Math.sqrt((cx - ax) ** 2 + (cy - ay) ** 2 + (cz - az) ** 2);
      const m0 = d0 > d2 ? d0 : d2, m1 = d0 > d1 ? d0 : d1, m2 = d1 > d2 ? d1 : d2;
      if (!(m0 <= out[v0])) out[v0] = m0; // (NaN goes in and spoils the check below)
      if (!(m1 <= out[v1])) out[v1] = m1;
      if (!(m2 <= out[v2])) out[v2] = m2;
    }
    if (ok) for (let i = 0; i < count; i++) if (!Number.isFinite(out[i])) { ok = false; break; }
    e.spanPos = pos; e.spanVer = pos.version; e.spanIndex = g.index; e.spanIv = iv; e.spanChanges ??= 0;
    e.spanOk = ok;
    if (!ok) { gl.disableVertexAttribArray(at); return false; }
    e.spanBuf ??= gl.createBuffer();
    gl.bindBuffer(gl.ARRAY_BUFFER, e.spanBuf);
    gl.bufferData(gl.ARRAY_BUFFER, out, gl.STATIC_DRAW);
    gl.enableVertexAttribArray(at);
    gl.vertexAttribPointer(at, 1, gl.FLOAT, false, 0, 0);
    gl.vertexAttribDivisor(at, 0);
    return true;
  }

  // Per uniform the backdrop program shares with the main one: [main location, backdrop location, setter, ints, size].
  uniformSetters(p, M, B) {
    const gl = this.gl, out = [], n = gl.getProgramParameter(p, gl.ACTIVE_UNIFORMS);
    const F = { [gl.FLOAT]: 'uniform1f', [gl.FLOAT_VEC2]: 'uniform2fv', [gl.FLOAT_VEC3]: 'uniform3fv', [gl.FLOAT_VEC4]: 'uniform4fv', [gl.FLOAT_MAT3]: 'uniformMatrix3fv', [gl.FLOAT_MAT4]: 'uniformMatrix4fv',
      [gl.INT]: 'uniform1i', [gl.BOOL]: 'uniform1i', [gl.SAMPLER_2D]: 'uniform1i', [gl.INT_VEC2]: 'uniform2iv', [gl.INT_VEC3]: 'uniform3iv', [gl.INT_VEC4]: 'uniform4iv' };
    for (let i = 0; i < n; i++) {
      const u = gl.getActiveUniform(p, i), m = M[u.name], b = B[u.name];
      if (!m || !b) continue;
      let f = F[u.type];
      if (!f) return null; // a type not handled here: the mirror's way
      if (u.size > 1) f = f === 'uniform1f' ? 'uniform1fv' : f === 'uniform1i' ? 'uniform1iv' : f;
      const ints = f.endsWith('iv') || f === 'uniform1i';
      const comps = { [gl.FLOAT_VEC2]: 2, [gl.FLOAT_VEC3]: 3, [gl.FLOAT_VEC4]: 4, [gl.FLOAT_MAT3]: 9, [gl.FLOAT_MAT4]: 16, [gl.INT_VEC2]: 2, [gl.INT_VEC3]: 3, [gl.INT_VEC4]: 4 }[u.type] ?? 1;
      out.push({ m, b, f, ints, comps, len: comps * u.size, scalar: f === 'uniform1f' || f === 'uniform1i', buf: null });
    }
    return out;
  }

  syncBackdropUniforms() {
    const gl = this.gl, C = gl.__glcache, S = this.backdropSync;
    if (C && S && !gl.__umirror) {
      // the state cache's last values (it drops the calls that change nothing on the backdrop program too)
      for (const s of S) {
        const v = C.value(s.m);
        if (v === undefined) continue;
        if (s.scalar) { gl[s.f](s.b, typeof v === 'number' ? v : v[0]); continue; }
        if (typeof v === 'number') continue;
        // (uniform3f and the like keep [x, y, z, w]; an array may have been sent shorter than declared)
        const len = Math.min(v.length, s.len) - (Math.min(v.length, s.len) % s.comps);
        if (!len) continue;
        let buf = s.buf;
        if (!buf || buf.length !== len) buf = s.buf = s.ints ? new Int32Array(len) : new Float32Array(len);
        for (let i = 0; i < len; i++) buf[i] = v[i];
        if (s.f.startsWith('uniformMatrix')) gl[s.f](s.b, false, buf); else gl[s.f](s.b, buf);
      }
      return;
    }
    const M = this.mainLoc.u, B = this.backdropLoc.u;
    for (const name in M) {
      const s = M[name]?.__mirror, t = B[name];
      if (!s?.m || !t) continue;
      if (s.m.startsWith('uniformMatrix')) gl[s.m](t, false, s.v);
      else if (s.m.endsWith('v')) gl[s.m](t, s.v);
      else if (s.n === 1) gl[s.m](t, s.a);
      else if (s.n === 2) gl[s.m](t, s.a, s.b);
      else if (s.n === 3) gl[s.m](t, s.a, s.b, s.c);
      else gl[s.m](t, s.a, s.b, s.c, s.d);
    }
  }

  // The mirror pass: wr = { y (the water plane, scene), roots: Object3D[] (what is mirrored), filter?(o), size (texels,
  // 128 / 256 / 512 by user.dat [water] item2), tint [r, g, b] (TFACTOR, gamma) }. The camera is reflected in y = wr.y
  // and what lies under the plane is dropped (clipBelow); the result is the screen as the mirror shows it.
  renderReflection(scene, camera, wr, lights) {
    const gl = this.gl, L = this.loc.u, size = wr.size || 512;
    let rf = this.reflection;
    if (!rf) {
      rf = this.reflection = { tex: gl.createTexture(), fbo: gl.createFramebuffer(), depth: gl.createRenderbuffer(), size: 0, on: false };
    }
    if (rf.size !== size) {
      gl.bindTexture(gl.TEXTURE_2D, rf.tex);
      gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA, size, size, 0, gl.RGBA, gl.UNSIGNED_BYTE, null);
      gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.LINEAR);
      gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, gl.LINEAR);
      gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE);
      gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE);
      gl.bindRenderbuffer(gl.RENDERBUFFER, rf.depth);
      gl.renderbufferStorage(gl.RENDERBUFFER, gl.DEPTH_COMPONENT24, size, size);
      gl.bindFramebuffer(gl.FRAMEBUFFER, rf.fbo);
      gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.TEXTURE_2D, rf.tex, 0);
      gl.framebufferRenderbuffer(gl.FRAMEBUFFER, gl.DEPTH_ATTACHMENT, gl.RENDERBUFFER, rf.depth);
      rf.size = size;
    }
    // the mirror about y = h (its own inverse); the mirrored camera = R x camera, its view = view x R
    const h = wr.y, R = [1, 0, 0, 0, 0, -1, 0, 0, 0, 0, 1, 0, 0, 2 * h, 0, 1];
    const mul = (a, b) => { const o = new Array(16); for (let c = 0; c < 4; c++) for (let r = 0; r < 4; r++) o[c * 4 + r] = a[r] * b[c * 4] + a[4 + r] * b[c * 4 + 1] + a[8 + r] * b[c * 4 + 2] + a[12 + r] * b[c * 4 + 3]; return o; };
    const view = mul(camera.matrixWorldInverse.elements, R), world = mul(R, camera.matrixWorld.elements);
    const mirror = { matrixWorld: { elements: world }, matrixWorldInverse: { elements: view }, projectionMatrix: camera.projectionMatrix, near: camera.near, far: camera.far };
    // what the mirror shows, culled to the mirrored view's frustum as the main pass culls (bounding spheres): the
    // terrain patches behind the mirrored camera drew nothing and cost a draw each
    const P = (this.reflPass ??= { items: [], opaque: [], blend: [], vp: new Float64Array(16), planes: new Float64Array(24), visit: null, wr: null, n: 0 });
    const vp = P.vp, pr = camera.projectionMatrix.elements;
    for (let c = 0; c < 4; c++) for (let r = 0; r < 4; r++) vp[c * 4 + r] = pr[r] * view[c * 4] + pr[4 + r] * view[c * 4 + 1] + pr[8 + r] * view[c * 4 + 2] + pr[12 + r] * view[c * 4 + 3];
    const pl = P.planes;
    const plane = (i, a, b, c, d) => { const l = Math.sqrt(a * a + b * b + c * c) || 1; pl[i * 4] = a / l; pl[i * 4 + 1] = b / l; pl[i * 4 + 2] = c / l; pl[i * 4 + 3] = d / l; };
    plane(0, vp[3] + vp[0], vp[7] + vp[4], vp[11] + vp[8], vp[15] + vp[12]);
    plane(1, vp[3] - vp[0], vp[7] - vp[4], vp[11] - vp[8], vp[15] - vp[12]);
    plane(2, vp[3] + vp[1], vp[7] + vp[5], vp[11] + vp[9], vp[15] + vp[13]);
    plane(3, vp[3] - vp[1], vp[7] - vp[5], vp[11] - vp[9], vp[15] - vp[13]);
    plane(4, vp[3] + vp[2], vp[7] + vp[6], vp[11] + vp[10], vp[15] + vp[14]);
    plane(5, vp[3] - vp[2], vp[7] - vp[6], vp[11] - vp[10], vp[15] - vp[14]);
    P.wr = wr; P.n = 0; P.cull = this.reflectionCull !== false; // reflectionCull = false: every item (A/B checks)
    P.visit ??= (o) => {
      const w = P.wr;
      if (!((o.isMesh || o.isSprite || o.isPoints) && o.material && !o.material.userData?.engineWater && (!w.filter || w.filter(o)))) return;
      if (P.cull && o.frustumCulled !== false && !o.isSprite) {
        const g = o.geometry;
        if (!g.boundingSphere) g.computeBoundingSphere();
        const bs = o.isInstancedMesh && o.boundingSphere ? o.boundingSphere : g.boundingSphere;
        const e = o.matrixWorld.elements, c = bs.center, q = P.planes;
        const sc = Math.sqrt(Math.max(e[0] * e[0] + e[1] * e[1] + e[2] * e[2], e[4] * e[4] + e[5] * e[5] + e[6] * e[6], e[8] * e[8] + e[9] * e[9] + e[10] * e[10]));
        const x = e[0] * c.x + e[4] * c.y + e[8] * c.z + e[12], y = e[1] * c.x + e[5] * c.y + e[9] * c.z + e[13], z = e[2] * c.x + e[6] * c.y + e[10] * c.z + e[14], r = bs.radius * sc;
        for (let i = 0; i < 24; i += 4) if (q[i] * x + q[i + 1] * y + q[i + 2] * z + q[i + 3] < -r) return;
      }
      P.items[P.n++] = o;
    };
    for (const root of wr.roots ?? []) if (root?.visible) root.traverseVisible(P.visit);
    const items = P.items;
    items.length = P.n;
    P.wr = null;
    gl.bindFramebuffer(gl.FRAMEBUFFER, rf.fbo);
    gl.viewport(0, 0, size, size);
    const bg = scene.background?.isColor ? scene.background : null;
    const bgS = bg ? bg.clone().convertLinearToSRGB?.() ?? bg : null;
    gl.clearColor(bgS?.r ?? 0, bgS?.g ?? 0, bgS?.b ?? 0, 1);
    gl.depthMask(true);
    gl.clear(gl.COLOR_BUFFER_BIT | gl.DEPTH_BUFFER_BIT);
    gl.useProgram(this.program);
    this.clipPlanes(true);
    gl.uniform1i(L.shadowOn, 0);
    const shadowWas = this.shadowOn;
    const instCamWas = this.instCam;
    this.instCam = null; // the mirror keeps the instances' stored order (each pass re-uploading its own would not pay)
    this.shadowOn = false;
    gl.uniformMatrix4fv(L.view, false, view);
    gl.uniformMatrix4fv(L.proj, false, camera.projectionMatrix.elements);
    gl.uniform1f(L.logDepthFC, 2.0 / (Math.log(camera.far + 1.0) / Math.LN2));
    gl.uniform3f(L.cameraPos, world[12], world[13], world[14]);
    gl.uniform1f(L.clipBelow, h);
    this.setLights(lights, mirror, scene);
    gl.enable(gl.DEPTH_TEST);
    gl.depthFunc(gl.LEQUAL);
    gl.frontFace(gl.CW); // the mirror turns the winding round
    const camPos = world;
    const depthOf = (o) => { const e = o.matrixWorld.elements; return (e[12] - camPos[12]) ** 2 + (e[13] - camPos[13]) ** 2 + (e[14] - camPos[14]) ** 2; };
    const transparent = (o) => o.material.transparent && !(o.renderOrder < 0); // the backdrop first, as in render()
    const opIn = P.opaque, blended = P.blend;
    let no = 0, nb = 0;
    for (const o of items) { if (transparent(o)) { o.__reflDepth = depthOf(o); blended[nb++] = o; } else opIn[no++] = o; }
    opIn.length = no; blended.length = nb;
    const opaque = this.sortByState(opIn.sort((a, b) => a.renderOrder - b.renderOrder), (P.sorted ??= []));
    blended.sort((a, b) => (a.renderOrder - b.renderOrder) || (b.__reflDepth - a.__reflDepth));
    for (const o of opaque) this.draw(o, mirror);
    for (const o of blended) this.draw(o, mirror);
    this.clipPlanes(false);
    gl.frontFace(gl.CCW);
    gl.bindVertexArray(null);
    gl.bindFramebuffer(gl.FRAMEBUFFER, null);
    this.shadowOn = shadowWas;
    this.instCam = instCamWas;
    rf.on = true;
    rf.tint = wr.tint;
  }

  // ps.maps = [{ matrix (world -> shadow uv, column-major), casters? }] (one or two), or ps.matrix for one map.
  // A caster is an Object3D root (drawn in 1 - ps.darkness) or { root, darkness } (its own darkness).
  shadowMapList(ps) {
    return (ps.maps?.length ? ps.maps : ps.matrix ? [{ matrix: ps.matrix }] : []).slice(0, 2);
  }

  // game1127's projected sun shadows (game/projected-shadow.js): ps = { maps: [{ matrix (world -> shadow uv,
  // column-major), casters? }] (the player's 640 map, then the static 2500 map), casters: Object3D roots (for maps
  // without their own), darkness, size (texels per map), casterScale }. Clears the shadow texture (the maps side by
  // side) to white and draws every visible mesh under the roots in (1 - darkness) grey, flattened along the light (no
  // depth test, both sides).
  renderShadow(ps) {
    const gl = this.gl;
    const maps = ps ? this.shadowMapList(ps) : [];
    if (!maps.length || !(ps.casters?.length || maps.some((m) => m.casters?.length))) return false;
    const size = ps.size || 512, width = size * maps.length;
    let sh = this.shadow;
    if (!sh) {
      const p = gl.createProgram();
      const sv = gl.createShader(gl.VERTEX_SHADER), sf = gl.createShader(gl.FRAGMENT_SHADER);
      gl.shaderSource(sv, SHADOW_VERT); gl.compileShader(sv);
      gl.shaderSource(sf, SHADOW_FRAG); gl.compileShader(sf);
      gl.attachShader(p, sv); gl.attachShader(p, sf);
      // the geometry VAOs are laid out for the main program: put `position` at its location
      gl.bindAttribLocation(p, this.loc.a.position, 'position');
      for (const a of ['skinIndex', 'skinWeight', 'ibone']) if (this.loc.a[a] >= 0) gl.bindAttribLocation(p, this.loc.a[a], a);
      gl.linkProgram(p);
      if (!gl.getProgramParameter(p, gl.LINK_STATUS)) throw new Error(`${gl.getShaderInfoLog(sv) || ''}${gl.getProgramInfoLog(p)}`);
      sh = this.shadow = { program: p, u: { model: gl.getUniformLocation(p, 'model'), shadowMat: gl.getUniformLocation(p, 'shadowMat'), shade: gl.getUniformLocation(p, 'shade'), casterScale: gl.getUniformLocation(p, 'casterScale'), skinned: gl.getUniformLocation(p, 'skinned'), boneTex: gl.getUniformLocation(p, 'boneTex') }, size: 0, width: 0, tex: gl.createTexture(), fbo: gl.createFramebuffer() };
      gl.useProgram(p);
      gl.uniform1i(sh.u.boneTex, BONE_UNIT);
    }
    if (sh.size !== size || sh.width !== width) {
      gl.bindTexture(gl.TEXTURE_2D, sh.tex);
      gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA, width, size, 0, gl.RGBA, gl.UNSIGNED_BYTE, null);
      gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.LINEAR);
      gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, gl.LINEAR);
      gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE);
      gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE);
      gl.bindFramebuffer(gl.FRAMEBUFFER, sh.fbo);
      gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.TEXTURE_2D, sh.tex, 0);
      sh.size = size;
      sh.width = width;
    }
    // The static map (the second) is kept from the last frame when everything that goes into it is the same
    // (shadowStaticSame): its casters' shapes and matrices, its matrix, darkness, scale and size. Same texels.
    const keepStatic = maps.length > 1 && this.shadowCache !== false && this.shadowStaticSame(ps, maps[1], size, width);
    if ((maps.length < 2 || this.shadowCache === false) && this.shadowSig) this.shadowSig.valid = false; // (the clear below wipes it)
    gl.bindFramebuffer(gl.FRAMEBUFFER, sh.fbo);
    gl.viewport(0, 0, width, size);
    gl.clearColor(1, 1, 1, 1);
    if (keepStatic) {
      gl.enable(gl.SCISSOR_TEST);
      gl.scissor(0, 0, size, size);
      gl.clear(gl.COLOR_BUFFER_BIT);
      gl.disable(gl.SCISSOR_TEST);
    } else gl.clear(gl.COLOR_BUFFER_BIT);
    gl.useProgram(sh.program);
    gl.uniform1f(sh.u.shade, 1 - (ps.darkness ?? 0.33));
    gl.uniform1f(sh.u.casterScale, ps.casterScale ?? 1);
    gl.disable(gl.DEPTH_TEST);
    gl.disable(gl.CULL_FACE);
    gl.disable(gl.BLEND);
    this.noInstances();
    gl.uniform1i(sh.u.skinned, 0);
    // the skinned casters' palettes, before the first draw
    for (const map of maps) {
      if (keepStatic && map === maps[1]) continue;
      for (const entry of map.casters ?? ps.casters ?? []) {
        const root = entry?.isObject3D ? entry : entry?.root;
        root?.traverseVisible?.((o) => { if (o.isMesh && o.userData?.gpuSkin) this.boneBase(o.userData.gpuSkin); });
      }
    }
    this.flushBones();
    let skinOn = false;
    maps.forEach((map, i) => {
      if (keepStatic && i === 1) return;
      gl.viewport(i * size, 0, size, size);
      gl.uniformMatrix4fv(sh.u.shadowMat, false, map.matrix);
      for (const entry of map.casters ?? ps.casters ?? []) {
        // { draws: [{ geometry, matrix }] }: loose shapes with their world matrices (zone fixtures, game/world.js
        // shadowFixtures; their meshes are instanced, which the root walk below skips)
        if (entry?.draws) {
          gl.uniform1f(sh.u.shade, 1 - (entry.darkness ?? ps.darkness ?? 0.33));
          for (const d of entry.draws) {
            const g = d.geometry;
            if (!g?.attributes?.position) continue;
            const e = this.geometry(g);
            gl.uniformMatrix4fv(sh.u.model, false, d.matrix);
            if (skinOn) { gl.uniform1i(sh.u.skinned, 0); skinOn = false; }
            if (g.index) gl.drawElements(gl.TRIANGLES, g.index.count, e.indexType, 0);
            else gl.drawArrays(gl.TRIANGLES, 0, g.attributes.position.count);
          }
          continue;
        }
        // an Object3D root, or { root, darkness } (a figure's own darkness, projected-shadow.js figureCasters)
        const root = entry?.isObject3D ? entry : entry?.root;
        if (!root) continue;
        gl.uniform1f(sh.u.shade, 1 - (entry.isObject3D ? (ps.darkness ?? 0.33) : (entry.darkness ?? ps.darkness ?? 0.33)));
        if (!root.parent) root.updateMatrixWorld();
        root.traverseVisible((o) => {
          if (!o.isMesh || o.isInstancedMesh || !o.geometry?.attributes?.position) return;
          const g = o.geometry, e = this.geometry(g);
          gl.uniformMatrix4fv(sh.u.model, false, o.matrixWorld.elements);
          const sk = o.userData?.gpuSkin;
          if (!!sk !== skinOn) { skinOn = !!sk; gl.uniform1i(sh.u.skinned, skinOn ? 1 : 0); }
          // (a batch may have left the VAO's ibone on its instance buffer)
          if (sk) { gl.disableVertexAttribArray(this.loc.a.ibone); gl.vertexAttribDivisor(this.loc.a.ibone, 0); gl.vertexAttrib1f(this.loc.a.ibone, this.boneBase(sk)); this.flushBones(); }
          if (g.index) gl.drawElements(gl.TRIANGLES, g.index.count, e.indexType, 0);
          else gl.drawArrays(gl.TRIANGLES, 0, g.attributes.position.count);
        });
      }
    });
    gl.bindVertexArray(null);
    gl.bindFramebuffer(gl.FRAMEBUFFER, null);
    return true;
  }

  // Whether the static shadow map's inputs are what they were when it was last drawn; records them for the next frame.
  // A skinned caster (never one in the static map) or anything not recognised makes it draw.
  shadowStaticSame(ps, map, size, width) {
    const S = (this.shadowSig ??= { v: [], n: 0, same: true });
    const v = S.v;
    let n = 0, same = S.valid === true;
    const put = (x) => { if (same && (n >= S.n || v[n] !== x)) same = false; v[n++] = x; };
    const putM = (m) => { for (let i = 0; i < 16; i++) put(m[i]); };
    put(size); put(width); put(ps.darkness); put(ps.casterScale);
    putM(map.matrix);
    let ok = true;
    const casters = map.casters ?? ps.casters ?? [];
    put(casters.length);
    const visit = (S.visit ??= (o) => {
      if (!o.isMesh || o.isInstancedMesh || !o.geometry?.attributes?.position) return;
      if (o.userData?.gpuSkin) S.ok = false;
      const g = o.geometry;
      S.put(o); S.put(g); S.put(g.attributes.position); S.put(g.attributes.position.version); S.put(g.index); S.put(g.index?.version);
      S.putM(o.matrixWorld.elements);
    });
    S.put = put; S.putM = putM; S.ok = true;
    for (const entry of casters) {
      if (entry?.draws) {
        put(-2); put(entry.darkness); put(entry.draws.length);
        for (const d of entry.draws) {
          const g = d.geometry;
          put(g); put(g?.attributes?.position); put(g?.attributes?.position?.version); put(g?.index); put(g?.index?.version);
          if (d.matrix?.length === 16) putM(d.matrix); else ok = false;
        }
        continue;
      }
      const root = entry?.isObject3D ? entry : entry?.root;
      put(root); put(entry?.isObject3D ? -1 : entry?.darkness);
      if (!root) continue;
      if (!root.parent) root.updateMatrixWorld();
      root.traverseVisible(visit);
    }
    ok = ok && S.ok;
    S.put = null; S.putM = null;
    if (n !== S.n) same = false;
    S.n = n;
    v.length = n;
    S.valid = ok;
    return same && ok;
  }

  setLights(lights, camera, scene) {
    const gl = this.gl, L = this.loc.u;
    const v = camera.matrixWorldInverse.elements;
    const toView = (x, y, z) => [v[0] * x + v[4] * y + v[8] * z, v[1] * x + v[5] * y + v[9] * z, v[2] * x + v[6] * y + v[10] * z];
    const lin = (c, k) => [c.r * k, c.g * k, c.b * k];
    const h = lights.hemi;
    gl.uniform3fv(L.hemiSky, h ? lin(h.color, h.intensity) : [0, 0, 0]);
    gl.uniform3fv(L.hemiGround, h ? lin(h.groundColor, h.intensity) : [0, 0, 0]);
    gl.uniform3fv(L.hemiUp, toView(0, 1, 0));
    const s = lights.sun;
    if (s) {
      const t = s.target?.matrixWorld?.elements ?? [0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1];
      const p = s.matrixWorld.elements;
      const d = [p[12] - t[12], p[13] - t[13], p[14] - t[14]];
      const len = Math.hypot(...d) || 1;
      const dv = toView(d[0] / len, d[1] / len, d[2] / len);
      gl.uniform3fv(L.sunDir, dv);
      this.sunDirView = dv;
      gl.uniform3fv(L.sunColor, lin(s.color, s.intensity));
    } else { gl.uniform3fv(L.sunColor, [0, 0, 0]); this.sunDirView = null; }
    const pt = lights.point;
    if (pt) {
      const e = pt.matrixWorld.elements;
      const vv = v;
      const x = e[12], y = e[13], z = e[14];
      gl.uniform3fv(L.pointPos, [vv[0] * x + vv[4] * y + vv[8] * z + vv[12], vv[1] * x + vv[5] * y + vv[9] * z + vv[13], vv[2] * x + vv[6] * y + vv[10] * z + vv[14]]);
      gl.uniform3fv(L.pointColor, lin(pt.color, pt.intensity));
      gl.uniform1f(L.pointRange, pt.distance || 2000);
    } else gl.uniform1f(L.pointRange, 0);
    const cl = scene.userData?.classicLight; // { ambient: [r,g,b], sun: [r,g,b] } in gamma space
    gl.uniform1i(L.classic, cl ? 1 : 0);
    if (cl) { gl.uniform3fv(L.classicAmbient, cl.ambient); gl.uniform3fv(L.classicSun, cl.sun); }
    // Figures take the lighting block's sun, not the D3D light's: normalize(sun sky position + camera - player)
    // (game1127 0x48a79b; terrain-light.js shaderSunDirection). Without the sky position (night) or the player, the
    // scene sun.
    {
      const plf = scene.userData?.playerLight, sp = cl?.sunPos;
      let fd = null;
      if (sp && plf) {
        const cm = camera.matrixWorld.elements;
        const d = [sp[0] + cm[12] - plf.x, sp[1] + cm[13] - (plf.y - 128), sp[2] + cm[14] - plf.z];
        const len = Math.hypot(...d) || 1;
        fd = toView(d[0] / len, d[1] / len, d[2] / len);
      }
      gl.uniform3fv(L.figureSunDir, fd ?? this.sunDirView ?? [0, 1, 0]);
    }
    // game1127's player light (0x20892d4), 128 units above the player: scene.userData.playerLight = { x, y, z } (scene units)
    const plp = scene.userData?.playerLight;
    // the player's feet in view space, for materials that fade out with distance from the player
    if (plp) {
      const vv = v, x = plp.x, y = plp.y - (plp.up ?? 128), z = plp.z;
      this.fadeCenter = [vv[0] * x + vv[4] * y + vv[8] * z + vv[12], vv[1] * x + vv[5] * y + vv[9] * z + vv[13], vv[2] * x + vv[6] * y + vv[10] * z + vv[14]];
    } else this.fadeCenter = null;
    gl.uniform1i(L.playerLightOn, cl && plp ? 1 : 0);
    if (cl && plp) {
      const vv = v;
      gl.uniform3fv(L.playerLightPos, [vv[0] * plp.x + vv[4] * plp.y + vv[8] * plp.z + vv[12], vv[1] * plp.x + vv[5] * plp.y + vv[9] * plp.z + vv[13], vv[2] * plp.x + vv[6] * plp.y + vv[10] * plp.z + vv[14]]);
    }
    // the zone's point lights (scene.userData.zoneLights, game/zone-lights.js): each lit one's view-space position for
    // this camera; zoneLightList picks a draw's own
    const zl = cl ? scene.userData?.zoneLights : null;
    this.zl = null;
    this.zlLast = null;
    this.zlEpoch = (this.zlEpoch ?? 0) + 1; // zoneLightPick's per-pass cache
    // dungeon sun rooms (game/room-lights.js cellSun): their draws take cl.sunRoom's ambient and sun instead
    this.clBase = cl;
    this.clSunLast = false;
    this.nlLast = undefined; // nifLights uniforms: set again on the first draw
    if (zl?.lights?.some((l) => l.ff || l.fig) || (zl?.hasSun && cl?.sunRoom)) {
      for (const l of zl.lights) {
        if (!l.ff && !l.fig) continue;
        const [x, y, z] = l.pos;
        (l.view ??= [0, 0, 0])[0] = v[0] * x + v[4] * y + v[8] * z + v[12];
        l.view[1] = v[1] * x + v[5] * y + v[9] * z + v[13];
        l.view[2] = v[2] * x + v[6] * y + v[10] * z + v[14];
      }
      this.zl = zl;
      this.zlPlayer = plp ?? null;
    }
    gl.uniform1i(L.zlN, 0);
    gl.uniform1i(L.zlNoPlayer, 0);
    const fog = scene.fog;
    gl.uniform1i(L.fogOn, fog ? 1 : 0);
    if (fog) {
      gl.uniform3fv(L.fogColor, [fog.color.r, fog.color.g, fog.color.b]);
      gl.uniform1f(L.fogNear, fog.near);
      gl.uniform1f(L.fogFar, fog.far);
    }
  }

  // The zone's point lights one draw takes (game/zone-lights.js): those affecting its 8192 cell (0x581cb7) — the
  // cell tagged on it or a parent (cells.js userData.lightCell: terrain chunks, fixture groups), else the cell of its
  // position (figures: their own, as 0x57ffbe files them). Fixed function: the lit ones (on, dimmer >= 0.01) up to
  // FF_ZONE_LIGHTS; figures: the 3 nearest of the lit ones and the player's light (0x4a9906, 0x49dbc1).
  zoneLightList(o, g, figure) {
    const gl = this.gl, L = this.loc.u, zl = this.zl;
    const { sunny, list, noPlayer, key } = this.zoneLightPick(o, g, figure);
    if (zl.hasSun && sunny !== this.clSunLast) {
      this.clSunLast = sunny;
      const c = sunny ? this.clBase.sunRoom : this.clBase;
      gl.uniform3fv(L.classicAmbient, c.ambient);
      gl.uniform3fv(L.classicSun, c.sun);
    }
    if (key === this.zlLast) return;
    this.zlLast = key;
    gl.uniform1i(L.zlNoPlayer, noPlayer ? 1 : 0);
    const n = list?.length ?? 0;
    gl.uniform1i(L.zlN, n);
    if (!n) return;
    const Z = (this.zlArrays ??= { pos: new Float32Array(18), col: new Float32Array(18), att: new Float32Array(18) });
    const pos = Z.pos, col = Z.col, att = Z.att;
    pos.fill(0); col.fill(0); att.fill(0);
    for (let i = 0; i < n; i++) { const l = list[i]; pos.set(l.view, i * 3); col.set(l.color, i * 3); att.set(l.att, i * 3); }
    gl.uniform3fv(L['zlPos[0]'], pos);
    gl.uniform3fv(L['zlCol[0]'], col);
    gl.uniform3fv(L['zlAtt[0]'], att);
  }

  // The choice zoneLightList applies, without touching GL: { sunny (a sun room's light), list, noPlayer, key }. The
  // result is the same object for every draw of one render pass that gives the same input: a figure's parts (their
  // place: the figure's, exactly) and the draws of one light cell; it is not to be changed.
  zoneLightPick(o, g, figure) {
    const zl = this.zl, epoch = this.zlEpoch;
    let cell = null;
    if (!figure) {
      cell = (this.zlCells ??= new WeakMap()).get(o);
      if (cell === undefined) {
        cell = null;
        for (let p = o, i = 0; p && i < 8; p = p.parent, i++) if (p.userData?.lightCell) { cell = p.userData.lightCell; break; }
        this.zlCells.set(o, cell);
      }
    }
    const e = o.matrixWorld.elements;
    let wx = e[12], wy = e[13], wz = e[14];
    if (!cell && !figure && !o.isInstancedMesh && g.boundingSphere) {
      const c = g.boundingSphere.center;
      wx = e[0] * c.x + e[4] * c.y + e[8] * c.z + e[12];
      wy = e[1] * c.x + e[5] * c.y + e[9] * c.z + e[13];
      wz = e[2] * c.x + e[6] * c.y + e[10] * c.z + e[14];
    }
    // a figure's parts all stand at its place: one pick a figure (keyed on the parts' parent and the place)
    let fc = null;
    if (figure) {
      fc = (this.zlFigPicks ??= new WeakMap()).get(o.parent ?? o);
      if (fc && fc.epoch === epoch && fc.x === wx && fc.y === wy && fc.z === wz) return fc.pick;
    }
    // (dungeons / cities: game/room-lights.js picks the room under the point, so it takes the height too)
    if (!cell) cell = zl.cellAt(wx, wz, wy);
    // the draws of one cell share a pick (cells tagged on the scene and room-lights' cells are kept arrays)
    const cells = figure ? null : (this.zlCellPicks ??= new WeakMap());
    if (cells) { const c = cells.get(cell); if (c && c.epoch === epoch) return c.pick; }
    const sunny = zl.hasSun ? !!(this.clBase?.sunRoom && zl.cellSun(cell[0])) : false;
    const all = zl.cellLights(cell[0], cell[1]);
    let list = null, noPlayer = false;
    if (all?.length) {
      if (figure) {
        // the 3 nearest of the lit lights and the player's light (listed last), ties in list order (a stable sort)
        const T = (this.zlTop ??= { d: [0, 0, 0], l: [null, null, null] });
        let nTop = 0, nCand = 0;
        const put = (l, d) => {
          let j = nTop;
          while (j > 0 && T.d[j - 1] > d) j--;
          if (j >= 3) return;
          for (let k = Math.min(nTop, 2); k > j; k--) { T.d[k] = T.d[k - 1]; T.l[k] = T.l[k - 1]; }
          T.d[j] = d; T.l[j] = l;
          if (nTop < 3) nTop++;
        };
        for (const l of all) {
          if (!l.fig) continue;
          nCand++;
          const p = l.pos;
          put(l, (p[0] - wx) ** 2 + (p[1] - wy) ** 2 + (p[2] - wz) ** 2);
        }
        if (nCand) {
          const pp = this.zlPlayer;
          if (pp) put(ZL_PLAYER, (pp.x - wx) ** 2 + (pp.y - wy) ** 2 + (pp.z - wz) ** 2);
          list = (this.zlListTmp ??= []);
          list.length = 0;
          let hasPlayer = false;
          for (let k = 0; k < nTop; k++) { if (T.l[k] === ZL_PLAYER) hasPlayer = true; else list.push(T.l[k]); }
          noPlayer = !!pp && !hasPlayer;
          T.l[0] = T.l[1] = T.l[2] = null;
        }
      } else {
        for (const l of all) {
          if (!l.ff) continue;
          if (!list) { list = (this.zlListTmp ??= []); list.length = 0; }
          list.push(l);
          if (list.length === 6) break;
        }
      }
    }
    // the pick object (and its key strings) of this figure / cell is kept from the last pass and refilled: the key is
    // made again only when the lights in it change
    let holder = null;
    if (figure) {
      if (!fc) this.zlFigPicks.set(o.parent ?? o, (fc = {}));
      fc.epoch = epoch; fc.x = wx; fc.y = wy; fc.z = wz;
      holder = fc;
    } else if (cells && cell) {
      holder = cells.get(cell);
      if (!holder) cells.set(cell, (holder = {}));
      holder.epoch = epoch;
    }
    const pick = (holder ? (holder.pick ??= newPick()) : newPick());
    const n = list?.length ?? 0;
    let same = pick.n === n && pick.noPlayer === noPlayer && pick.key !== undefined;
    for (let k = 0; same && k < n; k++) if (pick.arr[k] !== list[k]) same = false;
    if (!same) {
      let key = '';
      if (n) { key = noPlayer ? '1|' : '0|'; for (let k = 0; k < n; k++) key += k ? `,${list[k].id}` : `${list[k].id}`; }
      pick.key = key;
      pick.arr.length = n;
      for (let k = 0; k < n; k++) pick.arr[k] = list[k];
      pick.n = n; pick.noPlayer = noPlayer;
      pick.zk = null;
    }
    if (pick.sunny !== sunny) { pick.sunny = sunny; pick.zk = null; }
    pick.list = list ? pick.arr : null;
    return pick;
  }

  // `batch`: a batchSkinned item ({ batch: meshes, offset }) drawn as one instanced call; `o` is its first mesh.
  draw(o, camera, batch = null) {
    const gl = this.gl, L = this.loc.u, mat = Array.isArray(o.material) ? o.material[0] : o.material;
    if (!mat.visible) return;
    const kind = o.isSprite ? 1 : o.isPoints ? 2 : 0; // lines draw like meshes, unlit
    let g = o.geometry;
    if (kind === 1) {
      this.spriteGeo ??= this.makeSpriteGeometry(o.geometry);
      g = this.spriteGeo;
    }
    const e = this.geometry(g);
    const sk = kind === 0 ? o.userData?.gpuSkin : null;
    if (batch) this.batchInstances(batch); else if (o.isEffectBatch && o.fxMode === 2) this.fxRecords(e, o); else if (o.isInstancedMesh) this.instances(e, o, !mat.transparent && mat.depthTest !== false && mat.depthWrite !== false); else this.noInstances();
    gl.uniform1i(L.skinned, sk ? 1 : 0);
    if (sk && !batch) {
      gl.vertexAttrib1f(this.loc.a.ibone, this.boneBase(sk));
      this.flushBones();
    }
    gl.uniformMatrix4fv(L.model, false, batch ? IDENTITY16 : o.matrixWorld.elements);
    // a mesh under a NiBillboardNode (nifmesh geometry.userData.billboard): turned to the camera in the vertex shader
    const bb = kind === 0 ? g.userData?.billboard : null;
    gl.uniform1i(L.bbMode, bb ? bb.mode : -1);
    if (bb) { gl.uniformMatrix4fv(L.bbInner, false, bb.inner); gl.uniformMatrix4fv(L.bbInnerInv, false, bb.innerInv); }
    gl.uniform1i(L.instanced, o.isInstancedMesh || batch ? 1 : 0);
    gl.uniform1i(L.hasInstanceColor, o.isInstancedMesh && o.instanceColor ? 1 : 0);
    gl.uniform1i(L.kind, kind);
    if (kind === 1) {
      gl.uniform2f(L.spriteScale, o.scale.x, o.scale.y);
      gl.uniform2f(L.spriteCenter, o.center?.x ?? 0.5, o.center?.y ?? 0.5);
    }
    if (kind === 2) gl.uniform1f(L.pointSize, (mat.size || 1) * this.pixelRatio);
    // material
    const c = mat.color ?? { r: 1, g: 1, b: 1 };
    gl.uniform3f(L.diffuse, c.r, c.g, c.b);
    const em = mat.emissive;
    const cm = mat.userData?.classicMat; // nifmesh: { ambient (sRGB), vcMode, lightMode, rootMaterial }
    if (cm?.rootMaterial) gl.uniform3f(L.emissive, ROOT_EMISSIVE_LINEAR, ROOT_EMISSIVE_LINEAR, ROOT_EMISSIVE_LINEAR);
    else gl.uniform3f(L.emissive, em ? em.r * (mat.emissiveIntensity ?? 1) : 0, em ? em.g * (mat.emissiveIntensity ?? 1) : 0, em ? em.b * (mat.emissiveIntensity ?? 1) : 0);
    // without a NIF material record: ambient = diffuse; the scene root's vertex colour property (AMB_DIFF, E_A_D)
    const amb = cm?.ambient;
    if (amb) gl.uniform3f(L.ambientMat, amb[0], amb[1], amb[2]);
    else gl.uniform3f(L.ambientMat, linearToSrgb1(c.r), linearToSrgb1(c.g), linearToSrgb1(c.b));
    gl.uniform1i(L.vcSource, cm?.vcMode ?? 2);
    const fn = mat.userData?.classicNormal;
    gl.uniform1i(L.fixedNormalOn, fn ? 1 : 0);
    if (fn) gl.uniform3f(L.fixedNormal, fn[0], fn[1], fn[2]);
    gl.uniform1i(L.vcLighting, cm?.lightMode ?? 1);
    gl.uniform1i(L.vcAlpha, mat.userData?.vertexAlpha ? 1 : 0);
    // a NIF mesh whose vertex colours are its diffuse source (AMB_DIFF / E_A_D, inherited from the scene root when it
    // has no NiVertexColorProperty, 0x491b13) takes its alpha from them, not from the NiMaterialProperty (0x68f380:
    // D3DRS_DIFFUSEMATERIALSOURCE = D3DMCS_COLOR1); e.g. the house banner cloth (material alpha 0, vertex alpha 1)
    const vcDiffuseAlpha = cm && !mat.userData.figure && !mat.userData.terrain && (cm.vcMode ?? 2) === 2 && (cm.lightMode ?? 1) === 1 && mat.vertexColors && g.attributes.color?.itemSize === 4;
    gl.uniform1f(L.opacity, vcDiffuseAlpha ? 1 : mat.opacity ?? 1);
    // an effect batch (game/effectbatch.js): its entries' texture and, for particles, the system's closed form
    const fxMode = o.isEffectBatch ? o.fxMode : 0;
    gl.uniform1i(L.fxInst, fxMode);
    gl.uniform1i(L.fxOpInst, fxMode === 1 && !vcDiffuseAlpha ? 1 : 0);
    if (fxMode) {
      this.fxEntryTexture(o.fxData);
      gl.uniform1i(L.fxBase, o.fxBase);
      const fu = fxMode >= 2 ? o.fxUniforms : null;
      if (fu) {
        gl.uniform3fv(L.fxpAccel, fu.accel);
        gl.uniform1f(L.fxpSpin, fu.spin);
        gl.uniform1i(L.fxpGrowFade, fu.growFade);
        gl.uniform1f(L.fxpGrow, fu.grow);
        gl.uniform1f(L.fxpFade, fu.fade);
        gl.uniform1i(L.fxpColorN, fu.colorN);
        if (fu.colorN) { gl.uniform1fv(L['fxpColorT[0]'], fu.colorTimes); gl.uniform4fv(L['fxpColorV[0]'], fu.colorValues); }
        gl.uniform1i(L.fxpRotating, fu.rotating);
      }
      const fe = fxMode === 3 ? o.fxEmit : null;
      if (fe) {
        gl.uniform1i(L.fxeSlots, fe.slots);
        gl.uniform4fv(L['fxeP[0]'], fe.birth);
        gl.uniformMatrix3fv(L.fxeRot, false, fe.rot);
        gl.uniform3fv(L.fxeOff, fe.off);
      }
    }
    gl.uniform1f(L.alphaTest, mat.alphaTest || 0);
    gl.uniform1i(L.matFog, mat.fog === false ? 0 : 1);
    gl.uniform1i(L.lit, mat.isMeshLambertMaterial || mat.isMeshStandardMaterial || mat.isMeshPhongMaterial ? 1 : 0);
    const colorAttr = g.attributes.color;
    gl.uniform1i(L.vertexColorSize, mat.vertexColors && colorAttr ? colorAttr.itemSize : 0);
    const tex = mat.map ? this.texture(mat.map) : null;
    gl.activeTexture(gl.TEXTURE0);
    gl.bindTexture(gl.TEXTURE_2D, tex ?? this.white);
    gl.uniform1i(L.map, 0);
    gl.uniform1i(L.hasMap, tex ? 1 : 0);
    gl.uniform1i(L.mapChannel, tex && g.attributes[UV_SET[mat.map.channel || 0] ?? `uv${mat.map.channel}`] ? mat.map.channel || 0 : 0);
    gl.uniform1i(L.mapSrgb, tex && mat.map.colorSpace === 'srgb' ? 1 : 0);
    gl.uniform1i(L.vcGamma, mat.userData?.vcGamma ? 1 : 0);
    const tn = mat.userData?.engineTint; // [r, g, b] 0..1 (sRGB)
    gl.uniform1i(L.tintOn, tn ? 1 : 0);
    if (tn) {
      gl.uniform3f(L.tint, tn[0], tn[1], tn[2]);
      // the client's tint mask selector (server fig3.ts tintSelector); none: the whole texel takes the colour
      const tm = mat.userData?.engineTintMask;
      gl.uniform4f(L.tintMask, tm?.[0] ?? 0, tm?.[1] ?? 0, tm?.[2] ?? 0, tm?.[3] ?? 0);
      gl.uniform1f(L.tintBias, mat.userData?.engineTintBias ?? 0);
      gl.uniform1i(L.tintPale, mat.userData?.engineTintPale ? 1 : 0);
    }
    gl.uniform1i(L.figure, mat.userData?.figure ? 1 : 0);
    gl.uniform1i(L.figureMatColour, mat.userData?.figureMaterialColour ? 1 : 0);
    if (this.zl && !batch?.lights) this.zoneLightList(o, g, !!mat.userData?.figure);
    // a zone fixture's own NIF lights (nifmesh nifLights; game1127 0x68f0a0)
    const nl = mat.userData?.figure ? null : g.userData?.nifLights ?? null;
    if (nl !== this.nlLast) {
      this.nlLast = nl;
      gl.uniform1i(L.nlN, nl?.n ?? 0);
      gl.uniform3fv(L.nlAmb, nl?.amb ?? ZERO3);
      if (nl?.n) {
        gl.uniform4fv(L['nlVec[0]'], nl.vec);
        gl.uniform3fv(L['nlCol[0]'], nl.col);
        gl.uniform3fv(L['nlAtt[0]'], nl.att);
      }
    }
    gl.uniform1i(L.terrainLit, mat.userData?.terrain ? 1 : 0);
    gl.uniform1i(L.terrainShade, mat.userData?.terrain && !mat.userData?.vcLight && colorAttr?.itemSize >= 3 ? 1 : 0);
    const shadowed = this.shadowOn && mat.userData?.terrain && !mat.userData?.vcLight;
    gl.uniform1i(L.shadowOn, shadowed ? 1 : 0);
    if (shadowed) {
      gl.activeTexture(gl.TEXTURE14);
      gl.bindTexture(gl.TEXTURE_2D, this.shadow.tex);
    }
    const figShadow = this.figureShadowed(o, mat);
    gl.uniform1i(L.figureShadow, figShadow ? 1 : 0);
    if (figShadow) {
      gl.activeTexture(gl.TEXTURE8); // dLayer[6]: figures draw no terrain layers
      gl.bindTexture(gl.TEXTURE_2D, this.shadow.tex);
    }
    gl.uniform1i(L.vcLight, mat.userData?.vcLight ? 1 : 0);
    const fade = mat.userData?.fade; // [near, far] from the player (scene.userData.playerLight less its 128 up)
    const fc = fade && this.fadeCenter;
    gl.uniform1i(L.fadeOn, fc ? 1 : 0);
    if (fc) { gl.uniform3fv(L.fadeCenter, fc); gl.uniform2f(L.fadeRange, fade[0], fade[1]); }
    const emb = o.userData?.engineEmblem ?? mat.userData?.engineEmblem; // per mesh: each wearer has its own
    gl.uniform1i(L.emblem, emb ? 1 : 0);
    if (emb) {
      gl.activeTexture(gl.TEXTURE13);
      gl.bindTexture(gl.TEXTURE_2D, this.texture(emb.pattern) ?? this.white);
      const ins = emb.insignia ? this.texture(emb.insignia) : null;
      gl.activeTexture(gl.TEXTURE14);
      gl.bindTexture(gl.TEXTURE_2D, ins ?? this.white);
      gl.uniform1i(L.hasInsignia, ins ? 1 : 0);
      gl.uniform1i(L.insigniaUv2, mat.userData?.emblemInsigniaUv === 2 && g.attributes.uv2 ? 1 : 0);
      gl.uniform1i(L.emblemStage, mat.userData?.emblemStage ? 1 : 0);
    }
    const dk = mat.userData?.engineDark;
    let dark = null;
    if (dk) {
      gl.activeTexture(gl.TEXTURE15); // texture() uploads through the active unit
      dark = this.texture(dk);
    }
    gl.uniform1i(L.darkOn, dark ? 1 : 0);
    if (dark) {
      gl.bindTexture(gl.TEXTURE_2D, dark);
      gl.uniform1i(L.darkChannel, mat.userData.engineDark.channel === 1 && g.attributes.uv1 ? 1 : 0);
      gl.uniform1i(L.darkSrgb, mat.userData.engineDark.colorSpace === 'srgb' ? 1 : 0);
    }
    // extra texture passes (engine/texture-passes.js) on the terrain layer units 2-7 (no terrain blend on these)
    const ps = mat.userData?.detailOn ? null : mat.userData?.enginePasses;
    let passBits = 0;
    if (ps) {
      for (const [k, bit, slot] of PASSES) {
        if (!ps[k]) continue;
        gl.activeTexture(gl.TEXTURE2 + slot); // texture() uploads through the active unit
        const t = this.texture(ps[k]);
        if (!t) continue;
        gl.bindTexture(gl.TEXTURE_2D, t);
        passBits |= bit;
      }
      if (!(passBits & 4)) passBits &= ~3; // gloss and bump only shape the env map
      // uv0: a fig3 head's / hair's decal (texcoord 0); uv2: a keep piece's damage map on its last set (keeps.js)
      gl.uniform1i(L.passUv, ps.uv2 && g.attributes.uv2 ? 2 : g.attributes.uv1 && !ps.uv0 ? 1 : 0);
      gl.uniform1i(L.envFlip, ps.env?.flipY ? 1 : 0);
    }
    gl.uniform1i(L.passOn, passBits);
    const fx = mat.userData?.engineFx; // an effect NIF's per-map UV sets and transforms (game/moneffects.js)
    gl.uniform1i(L.fxOn, fx && !fx.uvOnly ? 1 : 0);
    gl.uniform1i(L.fxUvOn, fx ? 1 : 0);
    if (fx) { gl.uniform1iv(L['fxSet[0]'], fx.sets); gl.uniformMatrix3fv(L['fxXf[0]'], false, fx.xf); }
    // an effect NIF's base map reads its stage's transform (its UV set's NiUVController and its NiTextureTransform)
    gl.uniform1f(L.passEmissive, ps?.emissive ?? 0);
    const wt = mat.userData?.engineWater;
    gl.uniform1i(L.water, wt ? 1 : 0);
    gl.uniform1f(L.wWave, 0);
    if (wt) {
      gl.activeTexture(gl.TEXTURE1);
      gl.bindTexture(gl.TEXTURE_2D, this.texture(wt.wMap.value) ?? this.white);
      const t = wt.wTime.value;
      gl.uniform1f(L.wTime, t);
      gl.uniform1f(L.wScroll, ((t * (wt.flow ?? 0) * 0.001) % 1 + 1) % 1);
      const rf = this.reflection, bump = wt.bump?.value;
      const reflect = !!(rf?.on && bump && this.texture(bump));
      gl.uniform1i(L.wReflect, reflect ? 1 : 0);
      // Classic only: the waves, on rivers (uv1 = the edge mask)
      if (!reflect && wt.wave) gl.uniform1f(L.wWave, 1);
      if (reflect) {
        gl.activeTexture(gl.TEXTURE2);
        gl.bindTexture(gl.TEXTURE_2D, this.texture(bump));
        gl.activeTexture(gl.TEXTURE3);
        gl.bindTexture(gl.TEXTURE_2D, rf.tex);
        const k = 5 * t, cs = Math.cos(k), sn = Math.sin(k);
        gl.uniform4f(L.wBumpM, 0.01 * cs, -0.04 * sn, 0.01 * sn, 0.04 * cs);
        const tint = rf.tint ?? [1, 1, 1];
        gl.uniform3f(L.wTint, tint[0], tint[1], tint[2]);
        gl.uniform2f(L.wViewport, this.domElement.width, this.domElement.height);
      }
    }
    const dt = mat.userData?.detailOn ? mat.userData.engineDetail : null;
    gl.uniform1i(L.dLayers, dt ? dt.n : 0);
    if (dt) {
      gl.uniform1i(L.dClamp, dt.uniforms.dClamp.value);
      for (let i = 0; i < Math.min(8, dt.n); i++) {
        gl.activeTexture(gl.TEXTURE2 + i);
        gl.bindTexture(gl.TEXTURE_2D, this.texture(dt.uniforms[D_LAYER[i]]?.value) ?? this.white);
      }
      for (let j = 0; j < 3; j++) {
        gl.activeTexture(gl.TEXTURE10 + j);
        gl.bindTexture(gl.TEXTURE_2D, this.texture(dt.uniforms[D_WEIGHTS[j]]?.value) ?? this.white);
      }
      gl.uniform4fv(L['dXform[0]'], dt.uniforms.dXform.value.subarray(0, 32)); // 4 floats a layer
      gl.uniform2fv(L['dOffset[0]'], dt.uniforms.dOffset.value.subarray(0, 16)); // 2 floats a layer
      gl.uniform1f(L.dGain, dt.uniforms.dGain.value);
    }
    gl.activeTexture(gl.TEXTURE0);
    if (fx && fx.xf.length >= 36) gl.uniformMatrix3fv(L.uvTransform, false, fx.xf.subarray(0, 9));
    else if (mat.map) {
      mat.map.updateMatrix?.();
      gl.uniformMatrix3fv(L.uvTransform, false, mat.map.matrix.elements);
    } else gl.uniformMatrix3fv(L.uvTransform, false, IDENTITY9);
    // state
    if (mat.side === 2 || kind !== 0) gl.disable(gl.CULL_FACE);
    else { gl.enable(gl.CULL_FACE); gl.cullFace(mat.side === 1 ? gl.FRONT : gl.BACK); }
    if (mat.depthTest === false) gl.disable(gl.DEPTH_TEST); else gl.enable(gl.DEPTH_TEST);
    gl.depthMask(mat.depthWrite !== false);
    if (mat.transparent) {
      gl.enable(gl.BLEND);
      if (mat.blending === 5) {
        // custom factors (e.g. the stealth look, game1127 render effect 2: ZERO, ONE_MINUS_SRC_COLOR)
        const F = (this.blendFactors ??= { 200: gl.ZERO, 201: gl.ONE, 202: gl.SRC_COLOR, 203: gl.ONE_MINUS_SRC_COLOR, 204: gl.SRC_ALPHA, 205: gl.ONE_MINUS_SRC_ALPHA, 206: gl.DST_ALPHA, 207: gl.ONE_MINUS_DST_ALPHA, 208: gl.DST_COLOR, 209: gl.ONE_MINUS_DST_COLOR });
        gl.blendFuncSeparate(F[mat.blendSrc] ?? gl.SRC_ALPHA, F[mat.blendDst] ?? gl.ONE_MINUS_SRC_ALPHA, gl.ONE, gl.ONE_MINUS_SRC_ALPHA);
      } else if (mat.blending === 2) gl.blendFuncSeparate(gl.SRC_ALPHA, gl.ONE, gl.ONE, gl.ONE);
      else gl.blendFuncSeparate(gl.SRC_ALPHA, gl.ONE_MINUS_SRC_ALPHA, gl.ONE, gl.ONE_MINUS_SRC_ALPHA);
    } else gl.disable(gl.BLEND);
    // draw
    // (lines, points and effect batches: 0; a wireframe's lines are its triangles' edges)
    if (L.spanOn) gl.uniform1i(L.spanOn, !fxMode && kind === 0 && !o.isLine && !o.isPoints && !sk && this.spanAttr(g, e) ? 1 : 0);
    if (fxMode) { this.fxDraw(o, g, e); return; }
    const count = batch ? batch.batch.length : o.isInstancedMesh ? o.count : 1;
    const mode = kind === 2 ? gl.POINTS : o.isLineSegments ? gl.LINES : o.isLineLoop ? gl.LINE_LOOP : o.isLine ? gl.LINE_STRIP : gl.TRIANGLES;
    if (mat.wireframe && mode === gl.TRIANGLES) { this.drawWireframe(o, g, e, count, batch); return; }
    if (g.index) {
      const n = g.drawRange?.count === Infinity || g.drawRange?.count == null ? g.index.count : Math.min(g.index.count, g.drawRange.count);
      if (o.isInstancedMesh || batch) gl.drawElementsInstanced(mode, n, e.indexType, 0, count);
      else gl.drawElements(mode, n, e.indexType, 0);
      this.info.render.triangles += (n / 3) * count;
    } else {
      const pc = g.attributes.position.count; // honours setDrawRange (the weather's rain and snow, game/weather.js)
      const n = g.drawRange?.count === Infinity || g.drawRange?.count == null ? pc : Math.min(pc, g.drawRange.count);
      if (!n) return;
      if (o.isInstancedMesh || batch) gl.drawArraysInstanced(mode, 0, n, count);
      else gl.drawArrays(mode, 0, n);
      this.info.render.triangles += (n / 3) * count;
    }
    this.info.render.calls++;
  }

  // D3DFILL_WIREFRAME (a Gamebryo NiWireframeProperty, e.g. game1127 render effect 1 of 0x471ff2): every triangle's
  // three edges as lines (shared edges twice, as the fill mode draws them). WebGL has no fill mode, so the edges are a
  // second index buffer kept with the geometry's buffers and rebuilt when its index changes.
  drawWireframe(o, g, e, count, batch) {
    const gl = this.gl;
    const src = g.index ? g.index.array : null;
    const version = g.index ? g.index.version : g.attributes.position.count;
    if (!e.wire || e.wireVersion !== version) {
      const tris = src ? src.length / 3 : g.attributes.position.count / 3;
      const big = (src ? src.length : g.attributes.position.count) > 65535 || src instanceof Uint32Array;
      const out = big ? new Uint32Array(tris * 6) : new Uint16Array(tris * 6);
      wireframeEdges(src, tris, out);
      e.wire ??= gl.createBuffer();
      gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, e.wire);
      gl.bufferData(gl.ELEMENT_ARRAY_BUFFER, out, gl.STATIC_DRAW);
      e.wireVersion = version; e.wireCount = out.length; e.wireType = big ? gl.UNSIGNED_INT : gl.UNSIGNED_SHORT;
    } else gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, e.wire);
    if (o.isInstancedMesh || batch) gl.drawElementsInstanced(gl.LINES, e.wireCount, e.wireType, 0, count);
    else gl.drawElements(gl.LINES, e.wireCount, e.wireType, 0);
    // the element binding is VAO state: put the triangle index back
    if (e.index) gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, e.index); else gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, null);
    this.info.render.calls++;
  }

  // ---- effect batches (game/effectbatch.js) -------------------------------------------------------------------------

  // The shared entry texture (8 RGBA32F texels an entry, 1024 a row), uploaded once a frame, on the last texture unit
  // (a vertex sampler; the fragment shader's 16 units stay as they are).
  fxEntryTexture(data) {
    const gl = this.gl;
    let t = this.fxTex;
    if (!t) {
      const unit = Math.min(gl.getParameter(gl.MAX_COMBINED_TEXTURE_IMAGE_UNITS), 32) - 1;
      t = this.fxTex = { tex: gl.createTexture(), unit, data: null, version: -1, rows: 0 };
      gl.uniform1i(this.loc.u.fxData, unit);
    }
    gl.activeTexture(gl.TEXTURE0 + t.unit);
    gl.bindTexture(gl.TEXTURE_2D, t.tex);
    if (t.data !== data || t.version !== data.version) {
      const width = data.width, rows = data.array.length / (width * 4);
      gl.pixelStorei(gl.UNPACK_FLIP_Y_WEBGL, false);
      gl.pixelStorei(gl.UNPACK_PREMULTIPLY_ALPHA_WEBGL, false);
      if (t.data !== data || t.rows !== rows) {
        gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA32F, width, rows, 0, gl.RGBA, gl.FLOAT, data.array);
        gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.NEAREST);
        gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, gl.NEAREST);
        gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE);
        gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE);
        t.rows = rows;
      } else {
        const used = Math.ceil((data.texels ?? data.entries * (FX_ENTRY / 4)) / width);
        if (used) gl.texSubImage2D(gl.TEXTURE_2D, 0, 0, 0, width, used, gl.RGBA, gl.FLOAT, data.array.subarray(0, used * width * 4));
      }
      t.data = data;
      t.version = data.version;
    }
    gl.activeTexture(gl.TEXTURE0);
  }

  // A particle batch's records as per-instance attributes (imat0..3, icolor): only the live ones are uploaded.
  fxRecords(e, o) {
    const gl = this.gl, R = o.fxRecords;
    const first = o.fxRun ? o.fxRecStart[o.fxRun.k0] : 0; // a run of entries draws its own records
    this.fxRecBufs ??= new WeakMap();
    let b = this.fxRecBufs.get(o);
    if (!b) { b = { buf: gl.createBuffer(), version: -1, size: 0 }; this.fxRecBufs.set(o, b); }
    gl.bindBuffer(gl.ARRAY_BUFFER, b.buf);
    if (b.version !== R.version) {
      if (b.size < R.array.byteLength) { gl.bufferData(gl.ARRAY_BUFFER, R.array.byteLength, gl.DYNAMIC_DRAW); b.size = R.array.byteLength; }
      if (R.used) gl.bufferSubData(gl.ARRAY_BUFFER, 0, R.array, 0, R.used * FX_REC);
      b.version = R.version;
    }
    const stride = FX_REC * 4;
    for (let i = 0; i < 4; i++) {
      const at = this.loc.a[IMAT[i]];
      gl.enableVertexAttribArray(at);
      gl.vertexAttribPointer(at, 4, gl.FLOAT, false, stride, first * stride + i * 16);
      gl.vertexAttribDivisor(at, 1);
    }
    const ic = this.loc.a.icolor;
    gl.enableVertexAttribArray(ic);
    gl.vertexAttribPointer(ic, 3, gl.FLOAT, false, stride, first * stride + 64);
    gl.vertexAttribDivisor(ic, 1);
  }

  // The blended list with every effect batch's entries in their own places: sorted as the meshes were (render order,
  // then back to front; equally far entries in the order their effects were started, as their groups were added to
  // the scene), then neighbouring entries of one batch merge into one instanced draw. Entries that commute (dst factor
  // ONE, a src factor of the source alone, no z write: additive) wait for the next entry or object they must not pass,
  // so an additive batch is still one draw between them; any other object is such a barrier.
  //
  // With fxReorder (default) the merge goes further, still without changing a pixel: an entry joins its batch's
  // latest run when nothing drawn after that run can see the difference - every later item either commutes with it
  // (both additive, as above) or covers none of its pixels (conservative screen rectangles: fxScreenRect). Moving a
  // draw past another changes the framebuffer only where both write (blend reads, depth test / write are per pixel),
  // so the draw order is a topological order of the sorted order's real dependencies. fxReorder = false: the merge
  // above only (A/B).
  fxInterleave(list, depthOf, camPos, camera = null) {
    if (!list.some((o) => o.isEffectBatch)) return list.map((o) => [o, depthOf(o)]).sort((a, b) => (a[0].renderOrder - b[0].renderOrder) || (b[1] - a[1])).map((x) => x[0]);
    if (this.fxReorder !== false && camera) return this.fxReorderRuns(list, depthOf, camPos, camera);
    const cx = camPos[12], cy = camPos[13], cz = camPos[14];
    const keys = [];
    list.forEach((o, i) => {
      if (!o.isEffectBatch) { keys.push({ o, k: -1, r: o.renderOrder, d: depthOf(o), i, seq: 0 }); return; }
      const n = o.fxMode === 2 ? o.fxEntries : o.fxCount, arr = o.fxData.array;
      for (let k = 0; k < n; k++) {
        const p = (o.fxBase + k) * FX_ENTRY;
        keys.push({ o, k, r: o.renderOrder, d: (arr[p + 12] - cx) ** 2 + (arr[p + 13] - cy) ** 2 + (arr[p + 14] - cz) ** 2, i, seq: o.fxSeqSorted[k] });
      }
    });
    keys.sort((a, b) => (a.r - b.r) || (b.d - a.d) || (a.k >= 0 && b.k >= 0 ? a.seq - b.seq : a.i - b.i));
    const commutes = (m) => m.transparent && m.depthWrite === false && (m.blending === 2 || (m.blending === 5 && m.blendDst === 201 && m.blendSrc >= 200 && m.blendSrc <= 205));
    const out = [], pending = new Map();
    let last = null;
    const flush = () => { for (const run of pending.values()) out.push(run); const any = pending.size > 0; pending.clear(); return any; };
    for (const x of keys) {
      if (x.k < 0) { flush(); out.push(x.o); last = null; continue; }
      const b = x.o;
      if (b.fxCommutes === undefined) b.fxCommutes = commutes(b.material);
      if (b.fxCommutes) {
        const run = pending.get(b);
        if (run && run.k1 === x.k) run.k1++;
        else { if (run) out.push(run); pending.set(b, { fxRunOf: b, k0: x.k, k1: x.k + 1 }); }
        continue;
      }
      if (flush()) last = null;
      if (last && last.fxRunOf === b && last.k1 === x.k) last.k1++;
      else { last = { fxRunOf: b, k0: x.k, k1: x.k + 1 }; out.push(last); }
    }
    flush();
    return out;
  }

  // fxInterleave's merge across disjoint draws. Items in the sorted order; out holds runs ({ fxRunOf, k0, k1 } of one
  // batch's consecutive entries) and other objects, each with the union of its screen rectangles and whether it
  // commutes. An entry may join its batch's latest run when every out item after that run commutes with it or misses
  // its rectangle (at most FX_REORDER_SCAN items back).
  fxReorderRuns(list, depthOf, camPos, camera) {
    const cx = camPos[12], cy = camPos[13], cz = camPos[14];
    const keys = (this.fxKeyList ??= []);
    keys.length = 0;
    list.forEach((o, i) => {
      if (!o.isEffectBatch) { keys.push({ o, k: -1, r: o.renderOrder, d: depthOf(o), i, seq: 0 }); return; }
      const n = o.fxMode === 2 ? o.fxEntries : o.fxCount, arr = o.fxData.array;
      for (let k = 0; k < n; k++) {
        const p = (o.fxBase + k) * FX_ENTRY;
        keys.push({ o, k, r: o.renderOrder, d: (arr[p + 12] - cx) ** 2 + (arr[p + 13] - cy) ** 2 + (arr[p + 14] - cz) ** 2, i, seq: o.fxSeqSorted[k] });
      }
    });
    keys.sort((a, b) => (a.r - b.r) || (b.d - a.d) || (a.k >= 0 && b.k >= 0 ? a.seq - b.seq : a.i - b.i));
    const commutes = (m) => !!m.transparent && m.depthWrite === false && (m.blending === 2 || (m.blending === 5 && m.blendDst === 201 && m.blendSrc >= 200 && m.blendSrc <= 205));
    const frame = this.fxRectFrame(camera);
    const out = [], items = []; // items[j]: out[j]'s rect (x0, y0, x1, y1) and commuting flag
    const lastRun = new Map();
    const rect = new Float64Array(4);
    for (const x of keys) {
      const b = x.o;
      if (x.k < 0) {
        this.fxScreenRect(frame, b.matrixWorld.elements, 0, this.fxObjectBound(b), rect);
        out.push(b);
        items.push({ x0: rect[0], y0: rect[1], x1: rect[2], y1: rect[3], comm: commutes(Array.isArray(b.material) ? b.material[0] : b.material) });
        continue;
      }
      if (b.fxCommutes === undefined) b.fxCommutes = commutes(b.material);
      const comm = b.fxCommutes;
      // a particle batch's entry carries its own reach (game/effectbatch.js pack: the records' places now); else the
      // batch's bound
      const p = (b.fxBase + x.k) * FX_ENTRY, arr = b.fxData.array;
      let bound = b.fxBound ?? null;
      if (b.fxMode === 2) { const eb = (this.fxEntryBound ??= { c: [0, 0, 0], r: 0 }); eb.r = arr[p + 17]; bound = eb; }
      this.fxScreenRect(frame, arr, p, bound, rect);
      const at = lastRun.get(b);
      if (at !== undefined && out[at].k1 === x.k && out.length - 1 - at <= FX_REORDER_SCAN) {
        let free = true;
        for (let j = out.length - 1; j > at; j--) {
          const it = items[j];
          if (comm && it.comm) continue;
          if (rect[0] < it.x1 && it.x0 < rect[2] && rect[1] < it.y1 && it.y0 < rect[3]) { free = false; break; }
        }
        if (free) {
          out[at].k1++;
          const it = items[at];
          if (rect[0] < it.x0) it.x0 = rect[0]; if (rect[1] < it.y0) it.y0 = rect[1];
          if (rect[2] > it.x1) it.x1 = rect[2]; if (rect[3] > it.y1) it.y1 = rect[3];
          continue;
        }
      }
      lastRun.set(b, out.length);
      out.push({ fxRunOf: b, k0: x.k, k1: x.k + 1 });
      items.push({ x0: rect[0], y0: rect[1], x1: rect[2], y1: rect[3], comm });
    }
    keys.length = 0;
    return out;
  }

  // The camera's view and projection for fxScreenRect (a perspective camera; anything else: every rectangle the
  // whole screen), and a margin of 2 pixels.
  fxRectFrame(camera) {
    const f = (this.fxFrame ??= { v: null, p: null, near: 0, persp: false, mx: 0, my: 0 });
    f.v = camera.matrixWorldInverse.elements;
    f.p = camera.projectionMatrix.elements;
    f.persp = !!camera.isPerspectiveCamera && f.p[11] === -1 && f.p[15] === 0;
    f.near = camera.near ?? 0;
    const c = this.gl.canvas;
    f.mx = 4 / Math.max(1, c.width); f.my = 4 / Math.max(1, c.height);
    return f;
  }

  // A transparent object's bound: its geometry's sphere when the object is drawn where its matrix puts that sphere
  // (no skinning, instances, billboards, sprites, points or lines), else null.
  fxObjectBound(o) {
    if (o.isSprite || o.isPoints || o.isLine || o.isInstancedMesh || o.userData?.gpuSkin || o.isSkinnedMesh) return null;
    const g = o.geometry, bs = g?.boundingSphere;
    if (!bs || g.userData?.billboard || o.morphTargetInfluences) return null;
    return { c: [bs.center.x, bs.center.y, bs.center.z], r: bs.radius };
  }

  // The NDC rectangle (into out: x0, y0, x1, y1) that the sphere bound ({ c, r } in the frame of the matrix at
  // m[o..o+15]) can cover; the whole screen when there is no bound or the sphere reaches the near plane; empty
  // (x0 > x1) when it is off screen. Conservative: the sphere's box in view space, each corner's x / -z.
  fxScreenRect(f, m, o, bound, out) {
    if (!bound || !f.persp) { out[0] = -2; out[1] = -2; out[2] = 2; out[3] = 2; return out; }
    const c = bound.c;
    const wx = m[o] * c[0] + m[o + 4] * c[1] + m[o + 8] * c[2] + m[o + 12];
    const wy = m[o + 1] * c[0] + m[o + 5] * c[1] + m[o + 9] * c[2] + m[o + 13];
    const wz = m[o + 2] * c[0] + m[o + 6] * c[1] + m[o + 10] * c[2] + m[o + 14];
    const sc = Math.sqrt(Math.max(m[o] * m[o] + m[o + 1] * m[o + 1] + m[o + 2] * m[o + 2], m[o + 4] * m[o + 4] + m[o + 5] * m[o + 5] + m[o + 6] * m[o + 6], m[o + 8] * m[o + 8] + m[o + 9] * m[o + 9] + m[o + 10] * m[o + 10]));
    const r = bound.r * sc;
    const v = f.v;
    const vx = v[0] * wx + v[4] * wy + v[8] * wz + v[12];
    const vy = v[1] * wx + v[5] * wy + v[9] * wz + v[13];
    const d = -(v[2] * wx + v[6] * wy + v[10] * wz + v[14]); // distance in front of the camera
    if (!(r < Infinity) || d - r <= f.near) { out[0] = -2; out[1] = -2; out[2] = 2; out[3] = 2; return out; }
    const P = f.p;
    // x_ndc = P0 x / d - P8 (likewise y): the extremes over the box [v - r, v + r] x [d - r, d + r]
    const lo = (a) => (a >= 0 ? a / (d + r) : a / (d - r)), hi = (a) => (a >= 0 ? a / (d - r) : a / (d + r));
    let x0 = P[0] * lo(vx - r) - P[8], x1 = P[0] * hi(vx + r) - P[8];
    let y0 = P[5] * lo(vy - r) - P[9], y1 = P[5] * hi(vy + r) - P[9];
    if (P[0] < 0) { const t = x0; x0 = x1; x1 = t; }
    if (P[5] < 0) { const t = y0; y0 = y1; y1 = t; }
    x0 -= f.mx; x1 += f.mx; y0 -= f.my; y1 += f.my;
    if (x1 < -1 || x0 > 1 || y1 < -1 || y0 > 1) { out[0] = 1; out[1] = 1; out[2] = -1; out[3] = -1; return out; } // off screen
    out[0] = x0; out[1] = y0; out[2] = x1; out[3] = y1;
    return out;
  }

  fxRunDraw(run, camera) {
    const b = run.fxRunOf;
    b.fxRun = run;
    this.draw(b, camera);
    b.fxRun = null;
  }

  // The instanced draw of a batch (or of a run of its entries, fxInterleave). With the zone's lights on (this.zl), a
  // shape batch is drawn in runs of entries that take the same lights (zoneLightList by each entry's place, as each
  // effect shape was drawn on its own before).
  fxDraw(o, g, e) {
    const gl = this.gl, L = this.loc.u;
    const k0 = o.fxRun ? o.fxRun.k0 : 0, k1 = o.fxRun ? o.fxRun.k1 : o.fxMode === 2 ? o.fxEntries : o.fxCount;
    if (k1 <= k0) return;
    const draw = (count) => {
      if (!count) return;
      if (g.index) gl.drawElementsInstanced(gl.TRIANGLES, g.index.count, e.indexType, 0, count);
      else gl.drawArraysInstanced(gl.TRIANGLES, 0, g.attributes.position.count, count);
      this.info.render.triangles += ((g.index ? g.index.count : g.attributes.position.count) / 3) * count;
      this.info.render.calls++;
    };
    if (o.fxMode === 2) { draw(o.fxRecStart[k1] - o.fxRecStart[k0]); return; }
    if (o.fxMode === 3) { gl.uniform1i(L.fxBase, o.fxBase + k0); draw((k1 - k0) * o.fxEmit.slots); return; }
    if (!this.zl || k1 - k0 === 1) { gl.uniform1i(L.fxBase, o.fxBase + k0); draw(k1 - k0); return; }
    const arr = o.fxData.array, keys = (this.fxKeys ??= []);
    const at = (this.fxAt ??= { matrixWorld: { elements: new Float32Array(16) }, parent: null, isInstancedMesh: false, userData: {} });
    const lightsOf = (k) => {
      at.matrixWorld.elements.set(arr.subarray((o.fxBase + k) * FX_ENTRY, (o.fxBase + k) * FX_ENTRY + 16));
      (this.zlCells ??= new WeakMap()).delete(at);
      this.zoneLightList(at, g, false);
      return this.zlLast;
    };
    for (let k = k0; k < k1; k++) keys[k - k0] = lightsOf(k);
    let start = k0;
    for (let k = k0 + 1; k <= k1; k++) {
      if (k < k1 && keys[k - k0] === keys[start - k0]) continue;
      lightsOf(start);
      gl.uniform1i(L.fxBase, o.fxBase + start);
      draw(k - start);
      start = k;
    }
  }

  makeSpriteGeometry(like) {
    // a plain object with the BufferGeometry shape the renderer reads
    const attr = (array, itemSize) => ({ array, itemSize, count: array.length / itemSize, version: 1 });
    return { attributes: { position: attr(SPRITE_QUAD, 3), uv: attr(SPRITE_UV, 2) }, index: { array: SPRITE_INDEX, count: 6, version: 1 }, drawRange: null, boundingSphere: { center: { x: 0, y: 0, z: 0 }, radius: 1 } };
  }
}

