// NetImmerse/Gamebryo NIF reader for the versions DAoC ships (3.3.0.13 - 10.1.0.0).
// Ported from the zone editor's NiLib (zoneeditor-oss/HMapEdit/NiLib). Pre-5.0 files
// carry no block sizes, so every block type that can appear must be decoded exactly;
// a type we do not know aborts the parse (callers fall back to a placeholder).

export const V = (a, b, c = 0, d = 0) => ((a << 24) | (b << 16) | (c << 8) | d) >>> 0;
const V3_1 = V(3, 1), V3_3_0_13 = V(3, 3, 0, 13), V4_0_0_0 = V(4, 0, 0, 0), V4_0_0_2 = V(4, 0, 0, 2);
const V4_1_0_12 = V(4, 1, 0, 12), V4_2_0_2 = V(4, 2, 0, 2), V4_2_1_0 = V(4, 2, 1, 0), V4_2_2_0 = V(4, 2, 2, 0);
const V5_0_0_1 = V(5, 0, 0, 1), V10_0_1_0 = V(10, 0, 1, 0), V10_0_1_2 = V(10, 0, 1, 2), V10_0_1_3 = V(10, 0, 1, 3);
const V10_1_0_0 = V(10, 1, 0, 0), V10_1_0_106 = V(10, 1, 0, 106), V10_2_0_0 = V(10, 2, 0, 0);
const V10_4_0_1 = V(10, 4, 0, 1), V20_0_0_4 = V(20, 0, 0, 4), V20_0_0_5 = V(20, 0, 0, 5);
const NONE = 0xffffffff;

class Reader {
  constructor(buf) {
    this.u8 = buf instanceof Uint8Array ? buf : new Uint8Array(buf);
    this.dv = new DataView(this.u8.buffer, this.u8.byteOffset, this.u8.byteLength);
    this.p = 0;
  }
  u8_() { return this.dv.getUint8(this.p++); }
  bool() { return this.u8_() !== 0; }
  u16() { const v = this.dv.getUint16(this.p, true); this.p += 2; return v; }
  i16() { const v = this.dv.getInt16(this.p, true); this.p += 2; return v; }
  u32() { const v = this.dv.getUint32(this.p, true); this.p += 4; return v; }
  i32() { const v = this.dv.getInt32(this.p, true); this.p += 4; return v; }
  f32() { const v = this.dv.getFloat32(this.p, true); this.p += 4; return v; }
  floats(n) { const a = new Float32Array(n); for (let i = 0; i < n; i++) a[i] = this.f32(); return a; }
  u16s(n) { const a = new Uint16Array(n); for (let i = 0; i < n; i++) a[i] = this.u16(); return a; }
  skip(n) { this.p += n; if (this.p > this.u8.length) throw new Error('read past end'); }
  str() {
    const n = this.u32();
    if (n > 0x10000) throw new Error(`implausible string length ${n}`);
    let s = '';
    for (let i = 0; i < n; i++) s += String.fromCharCode(this.u8[this.p + i]);
    this.p += n;
    return s;
  }
  ref() { return this.u32(); }
  refs() { const n = this.u32(); const a = []; for (let i = 0; i < n; i++) a.push(this.u32()); return a; }
}

// ---- key groups -----------------------------------------------------------
const LINEAR = 1, QUADRATIC = 2, TBC = 3, XYZ = 4;
// Reads a key group as { type, times, values }, or null when it has no keys. Quadratic (Bezier) keys also keep
// `tangents` (per key the in then the out tangent, valueSize floats each, as stored) and TBC keys `tcb` (tension,
// continuity, bias per key): figure animation interpolates with them as game1127 does (zone-viewer/kfinterp.js).
function readKeys(r, valueSize) {
  const n = r.u32();
  if (!n) return null;
  const type = r.u32();
  const times = new Float32Array(n), values = new Float32Array(n * valueSize);
  const tangents = type === QUADRATIC ? new Float32Array(n * valueSize * 2) : null;
  const tcb = type === TBC ? new Float32Array(n * 3) : null;
  for (let i = 0; i < n; i++) {
    times[i] = r.f32();
    for (let j = 0; j < valueSize; j++) values[i * valueSize + j] = r.f32();
    if (tangents) for (let j = 0; j < valueSize * 2; j++) tangents[i * valueSize * 2 + j] = r.f32();
    if (tcb) for (let j = 0; j < 3; j++) tcb[i * 3 + j] = r.f32();
  }
  const keys = { type, times, values };
  if (tangents) keys.tangents = tangents;
  if (tcb) keys.tcb = tcb;
  return keys;
}

// ---- base classes ---------------------------------------------------------
function objectNET(r, f, o) {
  o.name = r.str();
  if (f.version <= V4_2_2_0) o.extra = [r.ref()];
  if (f.version >= V10_0_1_0) o.extra = r.refs();
  o.controller = r.ref();
}
function avObject(r, f, o) {
  objectNET(r, f, o);
  o.flags = r.u16();
  o.translation = r.floats(3);
  o.rotation = r.floats(9); // row-major
  o.scale = r.f32();
  if (f.version <= V4_2_2_0) r.skip(12); // velocity
  o.properties = r.refs();
  if (f.version <= V4_2_2_0 && r.bool()) {
    // bounding box: unknown int, translation, rotation, radius
    r.skip(4 + 12 + 36 + 12);
  }
  if (f.version >= V10_0_1_0) r.ref(); // collision object
}
function node(r, f, o) {
  avObject(r, f, o);
  o.children = r.refs();
  o.effects = r.refs();
}
function geometry(r, f, o) {
  avObject(r, f, o);
  o.data = r.ref();
  if (f.version >= V3_3_0_13) o.skin = r.ref();
  if (f.version >= V10_0_1_0 && r.bool()) { r.str(); r.u32(); } // shader
}
function geometryData(r, f, o) {
  const n = (o.numVertices = r.u16());
  if (f.version >= V10_1_0_0) r.skip(2); // keep/compress flags
  if (r.bool()) o.vertices = r.floats(n * 3);
  let uvSets = 0, tspace = 0;
  if (f.version >= V10_0_1_0) { uvSets = r.u8_(); tspace = r.u8_(); }
  const hasNormals = r.bool();
  if (hasNormals) o.normals = r.floats(n * 3);
  if (f.version >= V10_1_0_0 && hasNormals && (tspace & 0xf0)) r.skip(n * 24);
  o.center = r.floats(3);
  o.radius = r.f32();
  if (r.bool()) o.colors = r.floats(n * 4);
  if (f.version <= V4_2_2_0) { uvSets = r.u8_(); r.u8_(); }
  if (f.version <= V4_0_0_2) r.bool(); // has UV
  uvSets &= 63;
  o.uvSets = [];
  for (let i = 0; i < uvSets; i++) o.uvSets.push(r.floats(n * 2));
  if (f.version >= V10_0_1_0) r.u16(); // consistency
}
function triShapeData(r, f, o) {
  geometryData(r, f, o);
  const numTris = r.u16();
  r.u32(); // num triangle points
  let has = true;
  if (f.version >= V10_1_0_0) has = r.bool();
  if (has) o.triangles = r.u16s(numTris * 3);
  if (f.version >= V3_1) {
    const groups = r.u16();
    for (let i = 0; i < groups; i++) r.skip(r.u16() * 2);
  }
}
function triStripsData(r, f, o) {
  geometryData(r, f, o);
  r.u16(); // num triangles
  const counts = r.u16s(r.u16());
  let has = true;
  if (f.version >= V10_0_1_3) has = r.bool();
  o.strips = [];
  if (has) for (const c of counts) o.strips.push(r.u16s(c));
}
// Particle geometry (game/nifeffect.js simulates it): the particle radius, per-particle radii (10.1), the active count,
// sizes and rotations (quaternions w x y z).
function particlesData(r, f, o) {
  geometryData(r, f, o);
  if (f.version <= V4_0_0_2) r.u16();
  if (f.version <= V10_0_1_0) o.particleRadius = r.f32();
  if (f.version >= V10_1_0_0 && r.bool()) o.radii = r.floats(o.numVertices);
  o.numActive = r.u16();
  if (r.bool()) o.sizes = r.floats(o.numVertices);
  if (f.version >= V10_0_1_0 && r.bool()) o.rotations = r.floats(o.numVertices * 4);
}
function rotatingParticlesData(r, f, o) {
  particlesData(r, f, o);
  if (f.version <= V4_2_2_0 && r.bool()) o.rotations = r.floats(o.numVertices * 4);
}
function texDesc(r, f) {
  const d = { source: r.ref() };
  if (f.version <= V20_0_0_5) { d.clamp = r.u32(); d.filter = r.u32(); }
  if (f.version <= V20_0_0_5) d.uvSet = r.u32();
  if (f.version <= V10_4_0_1) r.skip(4); // PS2 L/K
  if (f.version <= V4_1_0_12) r.u16();
  // NiTextureTransform: translation, tiling, w rotation, method, centre (game1127 0x6a21c0)
  if (f.version >= V10_1_0_0 && r.bool()) d.transform = { translate: r.floats(2), scale: r.floats(2), rotate: r.f32(), method: r.u32(), center: r.floats(2) };
  return d;
}
function timeController(r, f, o) {
  o.next = r.ref();
  o.flags = r.u16();
  [o.frequency, o.phase, o.start, o.stop] = r.floats(4);
  if (f.version >= V3_3_0_13) o.target = r.ref();
  if (f.version <= V3_1) r.u32();
}
function singleInterp(r, f, o) { timeController(r, f, o); if (f.version >= V10_2_0_0) r.ref(); }
// NiParticleModifier: the next modifier of the controller's chain, and the controller
function particleModifier(r, f, o) { o.next = r.ref(); if (f.version >= V4_0_0_2) o.controller = r.ref(); }
function extraData(r, f, o) {
  if (f.version >= V10_0_1_0) o.name = r.str();
  if (f.version <= V4_2_2_0) o.next = r.ref();
}
function dynamicEffect(r, f, o) {
  avObject(r, f, o);
  if (f.version >= V10_1_0_106) r.bool();
  if (f.version <= V4_0_0_2 || f.version >= V10_0_1_0) r.refs();
}
// NiLight: dimmer, ambient, diffuse, specular colour (zone fixtures light their own subtree with them: nifmesh nifLights)
function light(r, f, o) { dynamicEffect(r, f, o); o.dimmer = r.f32(); o.lightAmbient = r.floats(3); o.lightDiffuse = r.floats(3); r.skip(12); }
// NiPixelFormat (format 0 RGB, 1 RGBA, 2 PAL, 3 PALA, 4-6 DXT1/3/5), its channel masks and bits, the palette and the
// mipmap levels ({ width, height, offset } into the pixel bytes): kept for embedded textures (nifpixels.js).
function textureRenderData(r, f, o) {
  o.pixelFormat = r.u32();
  if (f.version <= V10_2_0_0) {
    o.masks = [r.u32(), r.u32(), r.u32(), r.u32()];
    o.bitsPerPixel = r.u8_();
    r.skip(3 + 8);
  }
  if (f.version >= V10_0_1_0 && f.version <= V10_2_0_0) r.u32();
  o.palette = r.ref();
  const mips = r.u32();
  o.bytesPerPixel = r.u32();
  o.mipmaps = [];
  for (let i = 0; i < mips; i++) o.mipmaps.push({ width: r.u32(), height: r.u32(), offset: r.u32() });
}

// ---- block table ----------------------------------------------------------
const BLOCKS = {
  NiNode: node,
  NiBillboardNode: (r, f, o) => { node(r, f, o); o.billboard = true; o.billboardMode = f.version >= V10_1_0_0 ? r.u16() : (o.flags >> 5) & 3; },
  NiSwitchNode: (r, f, o) => { node(r, f, o); if (f.version >= V10_0_1_0) r.u16(); o.switchIndex = r.i32(); },
  NiLODNode: (r, f, o) => {
    node(r, f, o);
    if (f.version >= V10_0_1_0) r.u16();
    r.i32(); // switch index
    o.lod = true;
    if (f.version >= V4_0_0_2 && f.version <= V10_0_1_0) o.lodCenter = [r.f32(), r.f32(), r.f32()];
    if (f.version <= V10_0_1_0) {
      o.ranges = [];
      const n = r.u32();
      for (let i = 0; i < n; i++) { o.ranges.push([r.f32(), r.f32()]); if (f.version <= V3_1) r.skip(12); }
    }
    if (f.version >= V10_0_1_0) o.lodData = r.ref();
  },
  Ni3dsAnimationNode: null,
  NiTriShape: (r, f, o) => { geometry(r, f, o); o.shape = true; },
  NiTriStrips: (r, f, o) => { geometry(r, f, o); o.shape = true; },
  NiTriShapeData: triShapeData,
  NiTriStripsData: triStripsData,
  NiParticles: geometry,
  NiAutoNormalParticles: geometry,
  NiRotatingParticles: geometry,
  NiParticleMeshes: geometry,
  NiParticlesData: particlesData,
  NiAutoNormalParticlesData: particlesData,
  NiRotatingParticlesData: rotatingParticlesData,
  NiParticleMeshesData: (r, f, o) => { rotatingParticlesData(r, f, o); r.ref(); },

  NiMaterialProperty: (r, f, o) => {
    objectNET(r, f, o);
    if (f.version <= V10_0_1_2) r.u16();
    o.ambient = r.floats(3); o.diffuse = r.floats(3); o.specular = r.floats(3); o.emissive = r.floats(3);
    o.glossiness = r.f32(); o.alpha = r.f32();
  },
  NiTexturingProperty: (r, f, o) => {
    objectNET(r, f, o);
    if (f.version <= V10_0_1_2) r.u16();
    if (f.version <= V20_0_0_5) o.applyMode = r.u32();
    r.u32(); // texture count
    if (r.bool()) o.base = texDesc(r, f);
    if (r.bool()) o.dark = texDesc(r, f);
    if (r.bool()) o.detail = texDesc(r, f);
    if (r.bool()) o.gloss = texDesc(r, f);
    if (r.bool()) o.glow = texDesc(r, f);
    if (r.bool()) { o.bump = texDesc(r, f); r.skip(4 * 6); }
    if (r.bool()) o.decal0 = texDesc(r, f);
    if (f.version >= V10_0_1_0) {
      const n = r.u32();
      for (let i = 0; i < n; i++) if (r.bool()) { texDesc(r, f); r.u32(); }
    }
  },
  NiSourceTexture: (r, f, o) => {
    objectNET(r, f, o);
    o.external = r.bool();
    if (o.external) {
      o.fileName = r.str();
      if (f.version >= V10_1_0_0) r.u32();
    } else {
      if (f.version <= V10_0_1_0) r.u8_();
      if (f.version >= V10_1_0_0) o.fileName = r.str();
      o.pixelData = r.ref();
    }
    r.skip(12); // pixel layout, mipmaps, alpha format
    r.bool(); // static
    if (f.version >= V10_1_0_106) r.bool();
  },
  NiAlphaProperty: (r, f, o) => { objectNET(r, f, o); o.alphaFlags = r.u16(); o.threshold = r.u8_(); },
  NiVertexColorProperty: (r, f, o) => { objectNET(r, f, o); r.u16(); o.vertexMode = r.u32(); o.lightingMode = r.u32(); },
  NiZBufferProperty: (r, f, o) => { objectNET(r, f, o); o.zFlags = r.u16(); if (f.version >= V4_1_0_12 && f.version <= V20_0_0_5) r.u32(); },
  NiDitherProperty: (r, f, o) => { objectNET(r, f, o); r.u16(); },
  NiSpecularProperty: (r, f, o) => { objectNET(r, f, o); r.u16(); },
  NiShadeProperty: (r, f, o) => { objectNET(r, f, o); r.u16(); },
  NiWireframeProperty: (r, f, o) => { objectNET(r, f, o); r.u16(); },
  NiFogProperty: (r, f, o) => { objectNET(r, f, o); r.u16(); r.skip(16); },
  NiStencilProperty: (r, f, o) => {
    objectNET(r, f, o);
    if (f.version <= V10_0_1_2) r.u16();
    r.bool(); r.skip(24);
    o.drawMode = r.u32();
  },

  NiStringExtraData: (r, f, o) => { extraData(r, f, o); if (f.version <= V4_2_2_0) r.u32(); o.value = r.str(); },
  // Catacombs figure parts (figures/fig3) name the skeleton bones their skin binds to in one of these.
  NiStringsExtraData: (r, f, o) => { extraData(r, f, o); const n = r.u32(); o.values = []; for (let i = 0; i < n; i++) o.values.push(r.str()); },
  NiIntegerExtraData: (r, f, o) => { extraData(r, f, o); r.u32(); },
  NiIntegersExtraData: (r, f, o) => { extraData(r, f, o); r.skip(r.u32() * 4); },
  NiFloatExtraData: (r, f, o) => { extraData(r, f, o); r.f32(); },
  NiBooleanExtraData: (r, f, o) => { extraData(r, f, o); r.u8_(); },
  NiBinaryExtraData: (r, f, o) => { extraData(r, f, o); r.skip(r.u32()); },
  NiTextKeyExtraData: (r, f, o) => {
    extraData(r, f, o);
    if (f.version <= V4_2_2_0) r.u32();
    const n = r.u32();
    for (let i = 0; i < n; i++) { r.f32(); r.str(); }
  },

  NiKeyframeController: (r, f, o) => { singleInterp(r, f, o); if (f.version <= V10_1_0_0) o.data = r.ref(); },
  // Rotation keys are quaternions stored w, x, y, z (quadratic ones carry no tangents), or
  // three Euler angle float groups for XYZ rotations.
  NiKeyframeData: (r, f, o) => {
    const n = r.u32();
    let type = 0;
    if (n) type = r.u32();
    if (type !== XYZ) {
      if (n) {
        o.rotation = { type, times: new Float32Array(n), values: new Float32Array(n * 4) };
        if (type === TBC) o.rotation.tcb = new Float32Array(n * 3);
        for (let i = 0; i < n; i++) {
          o.rotation.times[i] = r.f32();
          for (let j = 0; j < 4; j++) o.rotation.values[i * 4 + j] = r.f32();
          if (type === TBC) for (let j = 0; j < 3; j++) o.rotation.tcb[i * 3 + j] = r.f32();
        }
      }
    } else {
      if (f.version <= V10_1_0_0) r.f32();
      o.euler = [readKeys(r, 1), readKeys(r, 1), readKeys(r, 1)];
    }
    o.translation = readKeys(r, 3);
    o.scale = readKeys(r, 1);
  },
  NiVisController: (r, f, o) => { singleInterp(r, f, o); if (f.version <= V10_1_0_0) o.data = r.ref(); },
  // visibility keys: time, visible byte
  NiVisData: (r, f, o) => { const n = r.u32(); o.times = new Float32Array(n); o.visible = new Uint8Array(n); for (let i = 0; i < n; i++) { o.times[i] = r.f32(); o.visible[i] = r.u8_(); } },
  NiAlphaController: (r, f, o) => { singleInterp(r, f, o); if (f.version <= V10_1_0_0) o.data = r.ref(); },
  NiMaterialColorController: (r, f, o) => { singleInterp(r, f, o); if (f.version >= V10_1_0_0) o.targetColor = r.u16(); if (f.version <= V10_1_0_0) o.data = r.ref(); },
  // shader map, texture slot (TexType: 0 base, 1 dark, 2 detail, 3 gloss, 4 glow), operation (0 translate U, 1 V, 2 rotate,
  // 3 scale U, 4 V; game1127 0x6e74f0), NiFloatData
  NiTextureTransformController: (r, f, o) => { singleInterp(r, f, o); o.shaderMap = r.u8_(); o.slot = r.u32(); o.operation = r.u32(); if (f.version <= V10_1_0_0) o.data = r.ref(); },
  // targetColor: the stored u16 (10.1.0.2 on), else game1127's loader 0x6f2ee0 takes it from the flags as converted
  // by 0x67c7e0 (below 10.1.0.1 bits 4 up move up one): (converted & 0x7e0) >> 5; bit 0 set = ambient, else diffuse
  // (nifcontrollers.js lightColorTarget). data: NiPosData.
  NiLightColorController: (r, f, o) => { singleInterp(r, f, o); if (f.version >= V10_1_0_0) o.targetColor = r.u16(); if (f.version <= V10_1_0_0) o.data = r.ref(); },
  NiUVController: (r, f, o) => { timeController(r, f, o); o.textureSet = r.u16(); o.data = r.ref(); },
  // U offset, V offset, U tiling, V tiling key groups (game1127's effects scroll their textures with them)
  NiUVData: (r, f, o) => { o.keys = [readKeys(r, 1), readKeys(r, 1), readKeys(r, 1), readKeys(r, 1)]; },
  NiFloatData: (r, f, o) => { o.keys = readKeys(r, 1); },
  NiPosData: (r, f, o) => { o.keys = readKeys(r, 3); },
  NiColorData: (r, f, o) => { o.keys = readKeys(r, 4); },
  NiLookAtController: (r, f, o) => { timeController(r, f, o); if (f.version >= V10_1_0_0) r.u16(); r.ref(); },
  NiPathController: (r, f, o) => {
    timeController(r, f, o);
    if (f.version >= V10_1_0_0) r.u16();
    o.bankDir = r.i32(); o.maxBankAngle = r.f32(); o.smoothing = r.f32(); o.followAxis = r.i16();
    o.pathData = r.ref(); o.percentData = r.ref(); // NiPosData, NiFloatData (game/nifeffect.js)
  },
  NiRollController: (r, f, o) => { singleInterp(r, f, o); r.ref(); },
  NiGeomMorpherController: (r, f, o) => {
    timeController(r, f, o);
    if (f.version >= V10_0_1_2) r.u16();
    if (f.version === V10_1_0_106) r.u8_();
    o.data = r.ref(); r.bool();
    if (f.version >= V10_1_0_106) r.skip(r.u32() * 4);
  },
  // Morph targets: `relative` targets add to the base (morph 0); fig3 heads and hair carry them.
  NiMorphData: (r, f, o) => {
    const morphs = r.u32(), verts = r.u32();
    o.relative = r.u8_() !== 0;
    o.morphs = [];
    o.morphKeys = []; // each morph's weight keys (effect NIFs animate them, game/nifeffect.js)
    for (let i = 0; i < morphs; i++) {
      if (f.version >= V10_1_0_106) r.str();
      if (f.version <= V10_1_0_0) o.morphKeys.push(readKeys(r, 1));
      if (f.version >= V10_1_0_106 && f.version <= V10_2_0_0) r.u32();
      o.morphs.push(r.floats(verts * 3));
    }
  },

  // The NetImmerse particle system (game1127 runs it as Gamebryo's NiParticleSystemController, 0x72a770 / 0x72a300;
  // simulated by game/nifeffect.js). Field names follow the client's object (+0x48 speed ... +0xbc spawn dir chaos).
  NiParticleSystemController: (r, f, o) => {
    timeController(r, f, o);
    if (f.version <= V3_1) r.u32();
    if (f.version >= V3_3_0_13) o.speed = r.f32();
    o.speedRandom = r.f32();
    o.declination = r.f32(); o.declinationVar = r.f32();
    o.planarAngle = r.f32(); o.planarAngleVar = r.f32();
    o.initialNormal = r.floats(3);
    o.initialColor = r.floats(4);
    o.initialSize = r.f32();
    o.emitStart = r.f32(); o.emitStop = r.f32();
    if (f.version >= V4_0_0_2) o.resetParticleSystem = r.u8_() !== 0;
    if (f.version <= V3_1) r.u32();
    if (f.version >= V3_3_0_13) o.birthRate = r.f32();
    o.lifespan = r.f32(); o.lifespanVar = r.f32();
    // bit 0: emit at the birth rate (else the pool's size over the life span, 0x72a402)
    if (f.version >= V4_0_0_2) o.emitFlags = r.u16();
    o.emitterDimensions = r.floats(3);
    o.emitter = r.ref();
    if (f.version >= V4_0_0_2) {
      o.spawnGenerations = r.u16(); o.percentSpawned = r.f32(); o.spawnMultiplier = r.u16();
      o.spawnSpeedChaos = r.f32(); o.spawnDirChaos = r.f32();
    }
    if (f.version <= V3_1) { r.skip(28); r.ref(); r.skip(8); }
    if (f.version >= V4_0_0_2) {
      const n = r.u16();
      o.numValid = r.u16();
      // per particle: velocity, rotation axis, age, life span, last update, generation, vertex
      o.particles = [];
      for (let i = 0; i < n; i++) {
        const velocity = r.floats(3), axis = r.floats(3);
        o.particles.push({ velocity, axis, age: r.f32(), lifespan: r.f32(), lastUpdate: r.f32(), generation: r.u16(), vertex: r.u16() });
      }
      r.ref();
    }
    o.modifier = r.ref(); // the first NiParticleModifier (each names the next)
    o.collider = r.ref();
    if (f.version >= V4_0_0_2) o.staticBound = r.u8_() !== 0;
    if (f.version <= V3_1) { r.ref(); r.f32(); }
  },
  NiParticleGrowFade: (r, f, o) => { particleModifier(r, f, o); o.grow = r.f32(); o.fade = r.f32(); },
  NiParticleColorModifier: (r, f, o) => { particleModifier(r, f, o); o.colorData = r.ref(); },
  NiParticleRotation: (r, f, o) => { particleModifier(r, f, o); o.randomAxis = r.bool(); o.axis = r.floats(3); o.rotationSpeed = r.f32(); },
  NiParticleBomb: (r, f, o) => {
    particleModifier(r, f, o);
    o.decay = r.f32(); o.duration = r.f32(); o.deltaV = r.f32(); o.start = r.f32();
    o.decayType = r.u32();
    o.symmetryType = f.version >= V4_1_0_12 ? r.u32() : 0;
    o.position = r.floats(3); o.direction = r.floats(3);
  },
  NiGravity: (r, f, o) => {
    particleModifier(r, f, o);
    o.decay = f.version >= V4_0_0_2 ? r.f32() : 0;
    o.force = r.f32(); o.gravityType = r.u32();
    o.position = r.floats(3); o.direction = r.floats(3);
  },
  NiParticleMeshModifier: (r, f, o) => { particleModifier(r, f, o); r.refs(); },
  NiSphericalCollider: (r, f, o) => {
    particleModifier(r, f, o);
    r.f32(); r.u16(); r.f32();
    if (f.version <= V4_2_0_2) r.u16(); else r.f32();
    r.skip(8);
  },
  NiPlanarCollider: (r, f, o) => {
    particleModifier(r, f, o);
    if (f.version >= V10_0_1_0) r.u16();
    r.skip(8);
    if (f.version === V4_2_2_0) r.u16();
    r.skip(14 * 4);
  },

  NiTextureEffect: (r, f, o) => {
    dynamicEffect(r, f, o);
    r.skip(36 + 12);
    // filtering, clamping; type (0 projected light, 1 projected shadow, 2 environment map, 3 fog map) and coordinate
    // generation (0 world parallel, 1 world perspective, 2 sphere map, 3 specular cube, 4 diffuse cube)
    o.filtering = r.u32(); o.clamping = r.u32(); o.textureType = r.u32(); o.coordGen = r.u32();
    if (f.version >= V4_0_0_0) o.source = r.ref();
    r.bool(); r.skip(16);
    if (f.version <= V10_2_0_0) r.skip(4);
    if (f.version <= V4_1_0_12) r.u16();
  },
  NiAmbientLight: light,
  NiDirectionalLight: light,
  NiPointLight: (r, f, o) => { light(r, f, o); o.attenuation = r.floats(3); }, // constant, linear, quadratic
  NiSpotLight: (r, f, o) => { light(r, f, o); o.attenuation = r.floats(3); r.skip(8); },
  NiCamera: (r, f, o) => {
    avObject(r, f, o);
    if (f.version >= V10_1_0_0) r.u16();
    r.skip(24);
    if (f.version >= V10_1_0_0) r.bool();
    r.skip(20);
    r.ref(); r.u32();
    if (f.version >= V4_2_1_0) r.u32();
    if (f.version <= V3_1) r.u32();
  },

  NiPixelData: (r, f, o) => {
    textureRenderData(r, f, o);
    const n = r.u32();
    const faces = f.version >= V20_0_0_4 ? r.u32() : 1;
    o.pixels = r.u8.subarray(r.p, r.p + n * faces);
    r.skip(n * faces);
  },
  NiRangeLODData: (r, f, o) => {
    o.center = [r.f32(), r.f32(), r.f32()];
    o.ranges = [];
    const n = r.u32();
    for (let i = 0; i < n; i++) o.ranges.push([r.f32(), r.f32()]);
  },
  // game1127 0x697590 / stream 0x6979b0: bound (centre, radius), world bound, proportions
  NiScreenLODData: (r, f, o) => {
    o.bound = [r.f32(), r.f32(), r.f32(), r.f32()];
    r.skip(16);
    o.proportions = [];
    const n = r.u32();
    for (let i = 0; i < n; i++) o.proportions.push(r.f32());
  },
  NiPalette: (r, f, o) => { r.u8_(); const n = r.u32(); o.entries = r.u8.slice(r.p, r.p + n * 4); r.skip(n * 4); },

  NiSkinInstance: (r, f, o) => {
    o.data = r.ref();
    if (f.version >= V10_2_0_0) r.ref(); // partition
    o.skeletonRoot = r.ref();
    o.bones = r.refs();
  },
  // Per bone: the transform from the skinned mesh's space into that bone's bind space, and
  // the (vertex, weight) pairs it moves.
  NiSkinData: (r, f, o) => {
    o.rotation = r.floats(9); o.translation = r.floats(3); o.scale = r.f32();
    const bones = r.u32();
    if (f.version >= V4_0_0_2 && f.version <= V10_1_0_0) r.ref();
    let weights = true;
    if (f.version >= V4_2_1_0) weights = r.bool();
    o.bones = [];
    for (let i = 0; i < bones; i++) {
      const bone = { rotation: r.floats(9), translation: r.floats(3), scale: r.f32() };
      r.skip(16); // bounding sphere
      const n = r.u16();
      bone.vertices = new Uint16Array(n);
      bone.weights = new Float32Array(n);
      if (weights) for (let j = 0; j < n; j++) { bone.vertices[j] = r.u16(); bone.weights[j] = r.f32(); }
      o.bones.push(bone);
    }
  },
  NiSkinPartition: (r, f) => {
    const count = r.u32();
    for (let p = 0; p < count; p++) {
      const nv = r.u16(), nt = r.u16(), nb = r.u16(), ns = r.u16(), nw = r.u16();
      r.skip(nb * 2);
      let hasMap = true, hasWeights = true, hasFaces = true;
      if (f.version >= V10_1_0_0) hasMap = r.bool();
      if (hasMap) r.skip(nv * 2);
      if (f.version >= V10_1_0_0) hasWeights = r.bool();
      if (hasWeights) r.skip(nv * nw * 4);
      const lens = r.u16s(ns);
      if (f.version >= V10_1_0_0) hasFaces = r.bool();
      if (hasFaces && ns) for (const l of lens) r.skip(l * 2);
      else if (hasFaces) r.skip(nt * 6);
      if (r.bool()) r.skip(nv * nw);
    }
  },
};

// Drops what a parsed file no longer needs once its meshes are built (buildParts copies them into geometries): the
// shapes' vertices, normals, colours, UV sets, triangles and strips, morph targets and internal texels (a view of the
// whole file). The node tree, transforms, controllers, skins and bone weights stay (figureanim.js createAnimator).
// For a figure template kept for its animators (zone-viewer/mobs.js): ~45 MB of a busy zone's heap.
const GEOMETRY_FIELDS = ['vertices', 'normals', 'colors', 'uvSets', 'triangles', 'strips', 'morphs', 'pixels'];
export function compactNif(nif) {
  for (const b of nif.blocks) {
    if (!b) continue;
    for (const k of GEOMETRY_FIELDS) if (b[k] !== undefined) b[k] = undefined;
  }
  nif.compact = true;
  return nif;
}

export function parseNif(buffer) {
  const r = new Reader(buffer);
  let nl = r.u8.indexOf(0x0a);
  if (nl < 0 || nl > 80) throw new Error('not a NIF');
  const header = String.fromCharCode(...r.u8.subarray(0, nl));
  r.p = nl + 1;
  const f = { header, version: r.u32(), blocks: [] };
  if (f.version < V3_3_0_13) throw new Error(`unsupported NIF version (${header})`);
  if (f.version >= V20_0_0_4) throw new Error(`unsupported NIF version (${header})`);
  if (f.version >= V10_1_0_0) f.userVersion = r.u32();
  const numBlocks = r.u32();
  let types, typeIndex;
  if (f.version >= V10_0_1_0) {
    types = [];
    const nt = r.u16();
    for (let i = 0; i < nt; i++) types.push(r.str());
    typeIndex = r.u16s(numBlocks);
    r.u32();
  }
  for (let i = 0; i < numBlocks; i++) {
    let type;
    if (f.version >= V5_0_0_1) {
      if (f.version <= V10_1_0_106 && r.u32() !== 0) throw new Error(`bad block check at ${i}`);
      type = types[typeIndex[i]];
    } else {
      type = r.str();
    }
    const read = BLOCKS[type];
    if (!read) throw new Error(`unsupported block ${type} (#${i}, ${header})`);
    const o = { type, index: i };
    try { read(r, f, o); } catch (e) { throw new Error(`${type} #${i}: ${e.message}`); }
    f.blocks.push(o);
  }
  f.roots = r.refs();
  f.trailing = r.u8.length - r.p;
  return f;
}

export const INVALID_REF = NONE;
