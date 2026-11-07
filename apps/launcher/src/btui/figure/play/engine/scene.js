// The engine's scene: objects, cameras, lights, geometry, materials, textures and picking, with the
// shapes and method names of the three.js classes they replace (see math.js), so the game and the zone
// viewer build their worlds with these and the engine's renderer (renderer.js) draws them.
import { Box3, objectBounds, Color, Euler, MathUtils, Matrix3, Matrix4, Quaternion, Ray, Sphere, Vector2, Vector3, hypot3 } from './math.js';

// ---- constants (three.js's values, so stored settings and comparisons keep working) --------
export const FrontSide = 0, BackSide = 1, DoubleSide = 2;
export const NoBlending = 0, NormalBlending = 1, AdditiveBlending = 2, CustomBlending = 5;
// Custom blend factors and equation, three.js's values (material.blendSrc / blendDst / blendEquation).
export const AddEquation = 100, ZeroFactor = 200, OneFactor = 201, SrcColorFactor = 202, OneMinusSrcColorFactor = 203,
  SrcAlphaFactor = 204, OneMinusSrcAlphaFactor = 205, DstAlphaFactor = 206, OneMinusDstAlphaFactor = 207,
  DstColorFactor = 208, OneMinusDstColorFactor = 209;
export const RepeatWrapping = 1000, ClampToEdgeWrapping = 1001, MirroredRepeatWrapping = 1002;
export const NearestFilter = 1003, LinearFilter = 1006, LinearMipmapLinearFilter = 1008;
export const SRGBColorSpace = 'srgb', LinearSRGBColorSpace = 'srgb-linear', NoColorSpace = '';
export const StaticDrawUsage = 35044, DynamicDrawUsage = 35048;
export const RGBAFormat = 1023;
export const RGB_S3TC_DXT1_Format = 33776, RGBA_S3TC_DXT1_Format = 33777, RGBA_S3TC_DXT3_Format = 33778, RGBA_S3TC_DXT5_Format = 33779;
export const MOUSE = { LEFT: 0, MIDDLE: 1, RIGHT: 2, ROTATE: 0, DOLLY: 1, PAN: 2 };
export const TOUCH = { ROTATE: 0, PAN: 1, DOLLY_PAN: 2, DOLLY_ROTATE: 3 };
export const PCFSoftShadowMap = 2, ACESFilmicToneMapping = 4, LoopOnce = 2200, LoopRepeat = 2201;

let nextId = 1;

// ---- events (TransformControls / controls dispatch these) ----------------------------------
export class EventDispatcher {
  addEventListener(type, fn) { ((this._listeners ??= {})[type] ??= []).includes(fn) || this._listeners[type].push(fn); }
  removeEventListener(type, fn) { const l = this._listeners?.[type]; if (l) { const i = l.indexOf(fn); if (i >= 0) l.splice(i, 1); } }
  hasEventListener(type, fn) { return !!this._listeners?.[type]?.includes(fn); }
  dispatchEvent(event) { const l = this._listeners?.[event.type]; if (!l) return; event.target = this; for (const fn of l.slice()) fn.call(this, event); }
}

// ---- objects --------------------------------------------------------------------------------
class Layers {
  constructor() { this.mask = 1; }
  set(n) { this.mask = (1 << n) >>> 0; }
  enable(n) { this.mask |= 1 << n; }
  disable(n) { this.mask &= ~(1 << n); }
  test(l) { return (this.mask & l.mask) !== 0; }
}


// ---- world-matrix dirty flags -----------------------------------------------------------------------
// scene.updateMatrixWorld() visits only what changed: an object is _dirty when its own position /
// quaternion / rotation / scale / matrix changed (or it was added, or matrixWorldNeedsUpdate or
// matrixAutoUpdate was set), and every ancestor of a dirty object is _childDirty. Writes are caught where
// they happen, so call sites need no change: position and scale are TrackedVector3s (x/y/z setters),
// the quaternion and rotation report through _onChange, .matrix is a TrackedMatrix4 whose mutating
// methods report (assigning .matrix copies into it). Only a direct .matrix.elements[i] write is not seen:
// such code sets matrixWorldNeedsUpdate = true (effectbatch.js). Invariant: a node whose _childDirty or
// _dirty is set has every ancestor _childDirty.
function markDirty(o) {
  if (o._dirty) return;
  o._dirty = true;
  for (let p = o.parent; p !== null && !p._childDirty; p = p.parent) p._childDirty = true;
}
function markAdded(o) {
  o._dirty = true;
  for (let p = o.parent; p !== null && !p._childDirty; p = p.parent) p._childDirty = true;
}

class TrackedVector3 extends Vector3 {
  constructor(owner, x, y, z) { super(x, y, z); this._o = owner; }
  get x() { return this._x; } set x(v) { if (v !== this._x) { this._x = v; if (this._o) markDirty(this._o); } }
  get y() { return this._y; } set y(v) { if (v !== this._y) { this._y = v; if (this._o) markDirty(this._o); } }
  get z() { return this._z; } set z(v) { if (v !== this._z) { this._z = v; if (this._o) markDirty(this._o); } }
}

const composeRaw = Matrix4.prototype.compose;
class TrackedMatrix4 extends Matrix4 {
  constructor(owner) { super(); this._o = owner; }
  set(a, b, c, d, e, f, g, h, i, j, k, l, m, n, o, p) { Matrix4.prototype.set.call(this, a, b, c, d, e, f, g, h, i, j, k, l, m, n, o, p); markDirty(this._o); return this; }
}
for (const name of ['identity', 'copy', 'fromArray', 'multiply', 'premultiply', 'multiplyMatrices', 'multiplyScalar', 'transpose', 'invert',
  'setPosition', 'makeTranslation', 'makeScale', 'makeRotationX', 'makeRotationY', 'makeRotationZ', 'makeRotationAxis',
  'makeRotationFromQuaternion', 'makeRotationFromEuler', 'makeBasis', 'extractRotation', 'lookAt', 'compose', 'makePerspective',
  'makeOrthographic', 'scale', 'makeShear']) {
  const base = Matrix4.prototype[name];
  if (typeof base !== 'function') continue;
  TrackedMatrix4.prototype[name] = function (a, b, c, d, e, f) { base.call(this, a, b, c, d, e, f); markDirty(this._o); return this; };
}

export class Object3D extends EventDispatcher {
  constructor() {
    super();
    this.id = nextId++;
    this.uuid = MathUtils.generateUUID();
    this.name = '';
    this.type = 'Object3D';
    this.parent = null;
    this.children = [];
    this.up = new Vector3(0, 1, 0);
    this._dirty = true;
    this._childDirty = false;
    this._matrixAutoUpdate = true;
    this.position = new TrackedVector3(this, 0, 0, 0);
    this.quaternion = new Quaternion();
    this.scale = new TrackedVector3(this, 1, 1, 1);
    // the rotation and the quaternion stay in step, whichever is set
    const rotation = new Euler();
    let syncing = false;
    rotation._setChange(() => { markDirty(this); if (syncing) return; syncing = true; this.quaternion.setFromEuler(rotation); syncing = false; });
    this.quaternion._setChange(() => { markDirty(this); if (syncing) return; syncing = true; rotation.setFromQuaternion(this.quaternion); syncing = false; });
    this.rotation = rotation;
    this._matrix = new TrackedMatrix4(this);
    this.matrixWorld = new Matrix4();
    this.matrixWorldAutoUpdate = true;
    this.layers = new Layers();
    this.visible = true;
    this.castShadow = false;
    this.receiveShadow = false;
    this.frustumCulled = true;
    this.renderOrder = 0;
    this.userData = {};
  }
  get isObject3D() { return true; }
  /** @returns {Matrix4} */
  get matrix() { return this._matrix; }
  set matrix(m) { this._matrix.copy(m); } // keeps the tracked matrix (and marks the object)
  get matrixAutoUpdate() { return this._matrixAutoUpdate; }
  set matrixAutoUpdate(v) { if (v !== this._matrixAutoUpdate) { this._matrixAutoUpdate = v; markDirty(this); } }
  get matrixWorldNeedsUpdate() { return this._dirty; }
  set matrixWorldNeedsUpdate(v) { if (v) markDirty(this); else this._dirty = false; }

  add(...objects) {
    for (const o of objects) {
      if (o === this) continue;
      o.removeFromParent();
      o.parent = this;
      this.children.push(o);
      markAdded(o);
      o.dispatchEvent({ type: 'added' });
    }
    return this;
  }
  remove(...objects) {
    for (const o of objects) {
      const i = this.children.indexOf(o);
      if (i >= 0) { o.parent = null; this.children.splice(i, 1); o.dispatchEvent({ type: 'removed' }); }
    }
    return this;
  }
  removeFromParent() { this.parent?.remove(this); return this; }
  clear() { return this.remove(...this.children.slice()); }
  attach(o) {
    this.updateWorldMatrix(true, false);
    const inv = this.matrixWorld.clone().invert();
    o.parent?.updateWorldMatrix(true, false);
    const m = inv.multiply(o.parent ? o.parent.matrixWorld : new Matrix4());
    o.applyMatrix4(m);
    this.add(o);
    o.updateWorldMatrix(false, true);
    return this;
  }

  traverse(fn) { fn(this); for (const c of this.children.slice()) c.traverse(fn); }
  traverseVisible(fn) { if (!this.visible) return; fn(this); for (const c of this.children) c.traverseVisible(fn); }
  traverseAncestors(fn) { if (this.parent) { fn(this.parent); this.parent.traverseAncestors(fn); } }
  getObjectByName(name) { return this.getObjectByProperty('name', name); }
  getObjectById(id) { return this.getObjectByProperty('id', id); }
  getObjectByProperty(k, v) {
    if (this[k] === v) return this;
    for (const c of this.children) { const r = c.getObjectByProperty(k, v); if (r) return r; }
    return undefined;
  }

  updateMatrix() { this.matrix.compose(this.position, this.quaternion, this.scale); this.matrixWorldNeedsUpdate = true; }
  // Recomputes dirty objects (and everything under them) and skips subtrees where nothing changed.
  updateMatrixWorld(force = false) {
    if (this._dirty || force) {
      if (this._matrixAutoUpdate) composeRaw.call(this._matrix, this.position, this.quaternion, this.scale);
      if (this.matrixWorldAutoUpdate) {
        if (this.parent) this.matrixWorld.multiplyMatrices(this.parent.matrixWorld, this._matrix);
        else this.matrixWorld.copy(this._matrix);
      }
      this._dirty = false;
      force = true;
    }
    if (force || this._childDirty) {
      this._childDirty = false;
      const ch = this.children;
      for (let i = 0; i < ch.length; i++) ch[i].updateMatrixWorld(force);
    }
  }
  // Always recomputes (as three.js); leaves the dirty flags alone, so the next updateMatrixWorld still
  // brings the children of a changed object along.
  updateWorldMatrix(updateParents, updateChildren) {
    if (updateParents && this.parent) this.parent.updateWorldMatrix(true, false);
    if (this._matrixAutoUpdate) composeRaw.call(this._matrix, this.position, this.quaternion, this.scale);
    if (this.matrixWorldAutoUpdate) {
      if (this.parent) this.matrixWorld.multiplyMatrices(this.parent.matrixWorld, this._matrix);
      else this.matrixWorld.copy(this._matrix);
    }
    if (updateChildren) for (const c of this.children) c.updateWorldMatrix(false, true);
  }
  applyMatrix4(m) {
    if (this.matrixAutoUpdate) this.updateMatrix();
    this.matrix.premultiply(m);
    this.matrix.decompose(this.position, this.quaternion, this.scale);
  }
  applyQuaternion(q) { this.quaternion.premultiply(q); return this; }
  setRotationFromQuaternion(q) { this.quaternion.copy(q); }
  rotateOnAxis(axis, angle) { this.quaternion.multiply(new Quaternion().setFromAxisAngle(axis, angle)); return this; }
  rotateX(a) { return this.rotateOnAxis(new Vector3(1, 0, 0), a); }
  rotateY(a) { return this.rotateOnAxis(new Vector3(0, 1, 0), a); }
  rotateZ(a) { return this.rotateOnAxis(new Vector3(0, 0, 1), a); }
  translateOnAxis(axis, d) { this.position.add(axis.clone().applyQuaternion(this.quaternion).multiplyScalar(d)); return this; }
  translateX(d) { return this.translateOnAxis(new Vector3(1, 0, 0), d); }
  translateY(d) { return this.translateOnAxis(new Vector3(0, 1, 0), d); }
  translateZ(d) { return this.translateOnAxis(new Vector3(0, 0, 1), d); }
  localToWorld(v) { this.updateWorldMatrix(true, false); return v.applyMatrix4(this.matrixWorld); }
  worldToLocal(v) { this.updateWorldMatrix(true, false); return v.applyMatrix4(this.matrixWorld.clone().invert()); }
  getWorldPosition(out) { this.updateWorldMatrix(true, false); return out.setFromMatrixPosition(this.matrixWorld); }
  getWorldQuaternion(out) { this.updateWorldMatrix(true, false); this.matrixWorld.decompose(new Vector3(), out, new Vector3()); return out; }
  getWorldScale(out) { this.updateWorldMatrix(true, false); this.matrixWorld.decompose(new Vector3(), new Quaternion(), out); return out; }
  getWorldDirection(out) { this.updateWorldMatrix(true, false); const e = this.matrixWorld.elements; return out.set(e[8], e[9], e[10]).normalize(); }
  lookAt(x, y, z) {
    const target = x.isVector3 ? x : new Vector3(x, y, z);
    this.updateWorldMatrix(true, false);
    const position = new Vector3().setFromMatrixPosition(this.matrixWorld);
    const m = new Matrix4();
    if (this.isCamera || this.isLight) m.lookAt(position, target, this.up); else m.lookAt(target, position, this.up);
    this.quaternion.setFromRotationMatrix(m);
    if (this.parent) {
      const pq = new Quaternion();
      this.parent.matrixWorld.decompose(new Vector3(), pq, new Vector3());
      this.quaternion.premultiply(pq.invert());
    }
  }
  copy(source, recursive = true) {
    this.name = source.name;
    this.up.copy(source.up);
    this.position.copy(source.position);
    this.quaternion.copy(source.quaternion);
    this.scale.copy(source.scale);
    this.matrix.copy(source.matrix);
    this.matrixWorld.copy(source.matrixWorld);
    this.matrixAutoUpdate = source.matrixAutoUpdate;
    this.visible = source.visible;
    this.frustumCulled = source.frustumCulled;
    this.renderOrder = source.renderOrder;
    this.userData = { ...source.userData };
    if (recursive) for (const c of source.children) this.add(c.clone());
    return this;
  }
  clone(recursive) { return new this.constructor().copy(this, recursive); }
}

export class Group extends Object3D { constructor() { super(); this.type = 'Group'; } get isGroup() { return true; } }

export class Scene extends Object3D {
  constructor() { super(); this.type = 'Scene'; this.background = null; this.fog = null; this.environment = null; }
  get isScene() { return true; }
}

export class Fog {
  constructor(color, near = 1, far = 1000) { this.color = new Color(color); this.near = near; this.far = far; }
  get isFog() { return true; }
  clone() { return new Fog(this.color, this.near, this.far); }
}

export class Camera extends Object3D {
  constructor() { super(); this.matrixWorldInverse = new Matrix4(); this.projectionMatrix = new Matrix4(); this.projectionMatrixInverse = new Matrix4(); }
  get isCamera() { return true; }
  updateMatrixWorld(force) { super.updateMatrixWorld(force); this.matrixWorldInverse.copy(this.matrixWorld).invert(); }
  updateWorldMatrix(p, c) { super.updateWorldMatrix(p, c); this.matrixWorldInverse.copy(this.matrixWorld).invert(); }
  getWorldDirection(out) { return super.getWorldDirection(out).negate(); }
}

export class PerspectiveCamera extends Camera {
  constructor(fov = 50, aspect = 1, near = 0.1, far = 2000) {
    super();
    this.type = 'PerspectiveCamera';
    this.fov = fov; this.aspect = aspect; this.near = near; this.far = far; this.zoom = 1;
    this.updateProjectionMatrix();
  }
  get isPerspectiveCamera() { return true; }
  updateProjectionMatrix() {
    const top = (this.near * Math.tan(MathUtils.DEG2RAD * 0.5 * this.fov)) / this.zoom, height = 2 * top, width = this.aspect * height;
    this.projectionMatrix.makePerspective(-0.5 * width, 0.5 * width, top, top - height, this.near, this.far);
    this.projectionMatrixInverse.copy(this.projectionMatrix).invert();
  }
  copy(s, r) { super.copy(s, r); this.fov = s.fov; this.aspect = s.aspect; this.near = s.near; this.far = s.far; this.zoom = s.zoom; this.updateProjectionMatrix(); return this; }
}

export class Light extends Object3D {
  constructor(color, intensity = 1) { super(); this.color = new Color(color); this.intensity = intensity; }
  get isLight() { return true; }
}
export class HemisphereLight extends Light {
  constructor(sky, ground, intensity) { super(sky, intensity); this.groundColor = new Color(ground); this.position.set(0, 1, 0); }
  get isHemisphereLight() { return true; }
}
export class DirectionalLight extends Light {
  constructor(color, intensity) { super(color, intensity); this.position.set(0, 1, 0); this.target = new Object3D(); this.shadow = { mapSize: new Vector2(512, 512), camera: new PerspectiveCamera(), bias: 0 }; }
  get isDirectionalLight() { return true; }
}
export class PointLight extends Light {
  constructor(color, intensity, distance = 0, decay = 2) { super(color, intensity); this.distance = distance; this.decay = decay; }
  get isPointLight() { return true; }
}
export class AmbientLight extends Light { get isAmbientLight() { return true; } }

// ---- geometry -------------------------------------------------------------------------------
export class BufferAttribute {
  constructor(array, itemSize, normalized = false) {
    this.array = array; this.itemSize = itemSize; this.normalized = normalized;
    this.count = array !== undefined ? array.length / itemSize : 0;
    this.usage = StaticDrawUsage;
    this.version = 0;
    this.name = '';
  }
  get isBufferAttribute() { return true; }
  set needsUpdate(v) { if (v) this.version++; }
  setUsage(u) { this.usage = u; return this; }
  getX(i) { return this.array[i * this.itemSize]; }
  getY(i) { return this.array[i * this.itemSize + 1]; }
  getZ(i) { return this.array[i * this.itemSize + 2]; }
  getW(i) { return this.array[i * this.itemSize + 3]; }
  setX(i, v) { this.array[i * this.itemSize] = v; return this; }
  setY(i, v) { this.array[i * this.itemSize + 1] = v; return this; }
  setZ(i, v) { this.array[i * this.itemSize + 2] = v; return this; }
  setW(i, v) { this.array[i * this.itemSize + 3] = v; return this; }
  setXY(i, x, y) { const o = i * this.itemSize; this.array[o] = x; this.array[o + 1] = y; return this; }
  setXYZ(i, x, y, z) { const o = i * this.itemSize; this.array[o] = x; this.array[o + 1] = y; this.array[o + 2] = z; return this; }
  setXYZW(i, x, y, z, w) { const o = i * this.itemSize; this.array[o] = x; this.array[o + 1] = y; this.array[o + 2] = z; this.array[o + 3] = w; return this; }
  set(values, offset = 0) { this.array.set(values, offset); return this; }
  copyArray(a) { this.array.set(a); return this; }
  clone() { return new this.constructor(this.array.slice(), this.itemSize, this.normalized); }
  applyMatrix4(m) { const v = new Vector3(); for (let i = 0; i < this.count; i++) { v.fromBufferAttribute(this, i).applyMatrix4(m); this.setXYZ(i, v.x, v.y, v.z); } return this; }
  applyNormalMatrix(m) { const v = new Vector3(); for (let i = 0; i < this.count; i++) { v.fromBufferAttribute(this, i).applyMatrix3(m).normalize(); this.setXYZ(i, v.x, v.y, v.z); } return this; }
}
export class Float32BufferAttribute extends BufferAttribute { constructor(a, s, n) { super(a instanceof Float32Array ? a : new Float32Array(a), s, n); } }
export class Uint16BufferAttribute extends BufferAttribute { constructor(a, s, n) { super(new Uint16Array(a), s, n); } }
export class Uint32BufferAttribute extends BufferAttribute { constructor(a, s, n) { super(new Uint32Array(a), s, n); } }
export class InstancedBufferAttribute extends BufferAttribute { constructor(a, s, n, meshPerAttribute = 1) { super(a, s, n); this.meshPerAttribute = meshPerAttribute; } }

export class BufferGeometry extends EventDispatcher {
  constructor() {
    super();
    this.id = nextId++;
    this.uuid = MathUtils.generateUUID();
    this.type = 'BufferGeometry';
    this.index = null;
    this.attributes = {};
    this.groups = [];
    this.boundingBox = null;
    this.boundingSphere = null;
    this.drawRange = { start: 0, count: Infinity };
    this.userData = {};
  }
  get isBufferGeometry() { return true; }
  getIndex() { return this.index; }
  setIndex(index) {
    if (Array.isArray(index)) this.index = new BufferAttribute(index.length && Math.max(...index) > 65535 ? new Uint32Array(index) : new Uint16Array(index), 1);
    else this.index = index;
    return this;
  }
  getAttribute(n) { return this.attributes[n]; }
  setAttribute(n, a) { this.attributes[n] = a; return this; }
  deleteAttribute(n) { delete this.attributes[n]; return this; }
  hasAttribute(n) { return this.attributes[n] !== undefined; }
  addGroup(start, count, materialIndex = 0) { this.groups.push({ start, count, materialIndex }); }
  clearGroups() { this.groups = []; }
  setDrawRange(start, count) { this.drawRange.start = start; this.drawRange.count = count; }
  setFromPoints(points) {
    const a = [];
    for (const p of points) a.push(p.x, p.y, p.z ?? 0);
    return this.setAttribute('position', new Float32BufferAttribute(a, 3));
  }
  applyMatrix4(m) {
    this.attributes.position?.applyMatrix4(m);
    if (this.attributes.normal) this.attributes.normal.applyNormalMatrix(new Matrix3().getNormalMatrix(m));
    if (this.boundingBox) this.computeBoundingBox();
    if (this.boundingSphere) this.computeBoundingSphere();
    return this;
  }
  rotateX(a) { return this.applyMatrix4(new Matrix4().makeRotationX(a)); }
  rotateY(a) { return this.applyMatrix4(new Matrix4().makeRotationY(a)); }
  rotateZ(a) { return this.applyMatrix4(new Matrix4().makeRotationZ(a)); }
  translate(x, y, z) { return this.applyMatrix4(new Matrix4().makeTranslation(x, y, z)); }
  scale(x, y, z) { return this.applyMatrix4(new Matrix4().makeScale(x, y, z)); }
  center() { this.computeBoundingBox(); const c = this.boundingBox.getCenter(new Vector3()).negate(); return this.translate(c.x, c.y, c.z); }
  computeBoundingBox() {
    this.boundingBox ??= new Box3();
    const p = this.attributes.position;
    if (p) this.boundingBox.setFromBufferAttribute(p); else this.boundingBox.makeEmpty();
  }
  computeBoundingSphere() {
    this.boundingSphere ??= new Sphere();
    const p = this.attributes.position;
    if (!p) { this.boundingSphere.radius = -1; return; }
    const box = new Box3().setFromBufferAttribute(p);
    box.getCenter(this.boundingSphere.center);
    const c = this.boundingSphere.center, v = new Vector3();
    let max = 0;
    for (let i = 0; i < p.count; i++) max = Math.max(max, c.distanceToSquared(v.fromBufferAttribute(p, i)));
    this.boundingSphere.radius = Math.sqrt(max);
  }
  computeVertexNormals() {
    const pos = this.attributes.position;
    if (!pos) return;
    let nor = this.attributes.normal;
    if (!nor || nor.count !== pos.count) { nor = new BufferAttribute(new Float32Array(pos.count * 3), 3); this.setAttribute('normal', nor); }
    else nor.array.fill(0);
    const a = new Vector3(), b = new Vector3(), c = new Vector3(), cb = new Vector3(), ab = new Vector3();
    const tri = (i0, i1, i2) => {
      a.fromBufferAttribute(pos, i0); b.fromBufferAttribute(pos, i1); c.fromBufferAttribute(pos, i2);
      cb.subVectors(c, b); ab.subVectors(a, b); cb.cross(ab);
      for (const i of [i0, i1, i2]) nor.setXYZ(i, nor.getX(i) + cb.x, nor.getY(i) + cb.y, nor.getZ(i) + cb.z);
    };
    if (this.index) { const ix = this.index.array; for (let i = 0; i < this.index.count; i += 3) tri(ix[i], ix[i + 1], ix[i + 2]); }
    else for (let i = 0; i < pos.count; i += 3) tri(i, i + 1, i + 2);
    const n = new Vector3();
    for (let i = 0; i < nor.count; i++) { n.fromBufferAttribute(nor, i).normalize(); nor.setXYZ(i, n.x, n.y, n.z); }
    nor.needsUpdate = true;
  }
  // Every triangle with its own vertices: each attribute expanded through the index.
  toNonIndexed() {
    if (!this.index) return this;
    const ix = this.index.array, out = new BufferGeometry();
    for (const [name, a] of Object.entries(this.attributes)) {
      const n = a.itemSize, src = a.array, dst = new src.constructor(ix.length * n);
      for (let i = 0; i < ix.length; i++) for (let k = 0; k < n; k++) dst[i * n + k] = src[ix[i] * n + k];
      out.setAttribute(name, new BufferAttribute(dst, n, a.normalized));
    }
    for (const g of this.groups) out.addGroup(g.start, g.count, g.materialIndex);
    out.userData = { ...this.userData };
    return out;
  }
  copy(s) {
    this.index = s.index ? s.index.clone() : null;
    this.attributes = {};
    for (const [k, v] of Object.entries(s.attributes)) this.attributes[k] = v.clone();
    this.groups = s.groups.map((g) => ({ ...g }));
    this.boundingBox = s.boundingBox?.clone() ?? null;
    this.boundingSphere = s.boundingSphere?.clone() ?? null;
    this.drawRange = { ...s.drawRange };
    this.userData = { ...s.userData };
    return this;
  }
  clone() { return new BufferGeometry().copy(this); }
  dispose() { this.dispatchEvent({ type: 'dispose' }); }
}

// Primitive shapes, with three.js's vertex layouts (positions, normals, uvs, indices).
function fromArrays(g, pos, nor, uv, idx) {
  g.setIndex(idx);
  g.setAttribute('position', new Float32BufferAttribute(pos, 3));
  g.setAttribute('normal', new Float32BufferAttribute(nor, 3));
  g.setAttribute('uv', new Float32BufferAttribute(uv, 2));
  return g;
}

export class BoxGeometry extends BufferGeometry {
  constructor(width = 1, height = 1, depth = 1) {
    super();
    this.type = 'BoxGeometry';
    this.parameters = { width, height, depth };
    const pos = [], nor = [], uv = [], idx = [];
    const face = (u, v, w, udir, vdir, W, H, D) => {
      const base = pos.length / 3;
      for (let iy = 0; iy < 2; iy++) for (let ix = 0; ix < 2; ix++) {
        const p = [0, 0, 0], n = [0, 0, 0];
        p[u] = (ix - 0.5) * W * udir; p[v] = (iy - 0.5) * H * vdir; p[w] = D / 2;
        n[w] = D > 0 ? 1 : -1;
        pos.push(...p); nor.push(...n); uv.push(ix, 1 - iy);
      }
      idx.push(base, base + 2, base + 1, base + 2, base + 3, base + 1);
    };
    face(2, 1, 0, -1, -1, depth, height, width);
    face(2, 1, 0, 1, -1, depth, height, -width);
    face(0, 2, 1, 1, 1, width, depth, height);
    face(0, 2, 1, 1, -1, width, depth, -height);
    face(0, 1, 2, 1, -1, width, height, depth);
    face(0, 1, 2, -1, -1, width, height, -depth);
    fromArrays(this, pos, nor, uv, idx);
  }
}

export class SphereGeometry extends BufferGeometry {
  constructor(radius = 1, widthSegments = 32, heightSegments = 16, phiStart = 0, phiLength = Math.PI * 2, thetaStart = 0, thetaLength = Math.PI) {
    super();
    this.type = 'SphereGeometry';
    this.parameters = { radius, widthSegments, heightSegments };
    const pos = [], nor = [], uv = [], idx = [], grid = [];
    for (let iy = 0; iy <= heightSegments; iy++) {
      const row = [], v = iy / heightSegments;
      for (let ix = 0; ix <= widthSegments; ix++) {
        const u = ix / widthSegments;
        const x = -radius * Math.cos(phiStart + u * phiLength) * Math.sin(thetaStart + v * thetaLength);
        const y = radius * Math.cos(thetaStart + v * thetaLength);
        const z = radius * Math.sin(phiStart + u * phiLength) * Math.sin(thetaStart + v * thetaLength);
        pos.push(x, y, z);
        const l = hypot3(x, y, z) || 1;
        nor.push(x / l, y / l, z / l);
        uv.push(u, 1 - v);
        row.push(pos.length / 3 - 1);
      }
      grid.push(row);
    }
    for (let iy = 0; iy < heightSegments; iy++) for (let ix = 0; ix < widthSegments; ix++) {
      const a = grid[iy][ix + 1], b = grid[iy][ix], c = grid[iy + 1][ix], d = grid[iy + 1][ix + 1];
      if (iy !== 0 || thetaStart > 0) idx.push(a, b, d);
      if (iy !== heightSegments - 1 || thetaStart + thetaLength < Math.PI) idx.push(b, c, d);
    }
    fromArrays(this, pos, nor, uv, idx);
  }
}

export class CylinderGeometry extends BufferGeometry {
  constructor(radiusTop = 1, radiusBottom = 1, height = 1, radialSegments = 32, heightSegments = 1, openEnded = false) {
    super();
    this.type = 'CylinderGeometry';
    this.parameters = { radiusTop, radiusBottom, height, radialSegments };
    const pos = [], nor = [], uv = [], idx = [], grid = [];
    const slope = (radiusBottom - radiusTop) / height;
    for (let y = 0; y <= heightSegments; y++) {
      const row = [], v = y / heightSegments, r = v * (radiusBottom - radiusTop) + radiusTop;
      for (let x = 0; x <= radialSegments; x++) {
        const u = x / radialSegments, theta = u * Math.PI * 2, s = Math.sin(theta), c = Math.cos(theta);
        pos.push(r * s, -v * height + height / 2, r * c);
        const n = new Vector3(s, slope, c).normalize();
        nor.push(n.x, n.y, n.z);
        uv.push(u, 1 - v);
        row.push(pos.length / 3 - 1);
      }
      grid.push(row);
    }
    for (let x = 0; x < radialSegments; x++) for (let y = 0; y < heightSegments; y++) {
      const a = grid[y][x], b = grid[y + 1][x], c = grid[y + 1][x + 1], d = grid[y][x + 1];
      if (radiusTop > 0 || y !== 0) idx.push(a, b, d);
      if (radiusBottom > 0 || y !== heightSegments - 1) idx.push(b, c, d);
    }
    if (!openEnded) {
      for (const top of [true, false]) {
        const r = top ? radiusTop : radiusBottom, sign = top ? 1 : -1;
        if (r <= 0) continue;
        // a centre vertex per segment, as three.js makes them
        const centre = pos.length / 3;
        for (let x = 1; x <= radialSegments; x++) { pos.push(0, (height / 2) * sign, 0); nor.push(0, sign, 0); uv.push(0.5, 0.5); }
        const rim = pos.length / 3;
        for (let x = 0; x <= radialSegments; x++) {
          const theta = (x / radialSegments) * Math.PI * 2;
          pos.push(r * Math.sin(theta), (height / 2) * sign, r * Math.cos(theta)); nor.push(0, sign, 0);
          uv.push(Math.sin(theta) * 0.5 + 0.5, Math.cos(theta) * 0.5 * sign + 0.5);
        }
        for (let x = 0; x < radialSegments; x++) {
          const c = centre + x, i = rim + x;
          if (top) idx.push(i, i + 1, c); else idx.push(i + 1, i, c);
        }
      }
    }
    fromArrays(this, pos, nor, uv, idx);
  }
}

export class ConeGeometry extends CylinderGeometry {
  constructor(radius = 1, height = 1, radialSegments = 32, heightSegments = 1, openEnded = false) {
    super(0, radius, height, radialSegments, heightSegments, openEnded);
    this.type = 'ConeGeometry';
  }
}

export class CapsuleGeometry extends BufferGeometry {
  constructor(radius = 1, length = 1, capSegments = 4, radialSegments = 8) {
    super();
    this.type = 'CapsuleGeometry';
    this.parameters = { radius, length, capSegments, radialSegments };
    // a lathe of a stadium outline: bottom cap, straight middle, top cap
    const profile = [];
    for (let i = 0; i <= capSegments; i++) { const a = -Math.PI / 2 + (i / capSegments) * (Math.PI / 2); profile.push([Math.cos(a) * radius, Math.sin(a) * radius - length / 2]); }
    for (let i = 0; i <= capSegments; i++) { const a = (i / capSegments) * (Math.PI / 2); profile.push([Math.cos(a) * radius, Math.sin(a) * radius + length / 2]); }
    const pos = [], nor = [], uv = [], idx = [];
    const rows = profile.length;
    profile.forEach(([r, y], j) => {
      for (let i = 0; i <= radialSegments; i++) {
        const t = (i / radialSegments) * Math.PI * 2, s = Math.sin(t), c = Math.cos(t);
        pos.push(r * s, y, r * c);
        const cy = y > length / 2 ? length / 2 : y < -length / 2 ? -length / 2 : y;
        const n = new Vector3(r * s, y - cy, r * c).normalize();
        nor.push(n.x, n.y, n.z);
        uv.push(i / radialSegments, j / (rows - 1));
      }
    });
    for (let j = 0; j < rows - 1; j++) for (let i = 0; i < radialSegments; i++) {
      const a = j * (radialSegments + 1) + i, b = a + radialSegments + 1;
      idx.push(a, a + 1, b, a + 1, b + 1, b);
    }
    fromArrays(this, pos, nor, uv, idx);
  }
}

export class RingGeometry extends BufferGeometry {
  constructor(innerRadius = 0.5, outerRadius = 1, thetaSegments = 32, phiSegments = 1, thetaStart = 0, thetaLength = Math.PI * 2) {
    super();
    this.type = 'RingGeometry';
    this.parameters = { innerRadius, outerRadius, thetaSegments };
    const pos = [], nor = [], uv = [], idx = [];
    for (let j = 0; j <= phiSegments; j++) {
      const r = innerRadius + (j / phiSegments) * (outerRadius - innerRadius);
      for (let i = 0; i <= thetaSegments; i++) {
        const s = thetaStart + (i / thetaSegments) * thetaLength;
        const x = r * Math.cos(s), y = r * Math.sin(s);
        pos.push(x, y, 0); nor.push(0, 0, 1);
        uv.push((x / outerRadius + 1) / 2, (y / outerRadius + 1) / 2);
      }
    }
    for (let j = 0; j < phiSegments; j++) for (let i = 0; i < thetaSegments; i++) {
      const s = i + j * (thetaSegments + 1), a = s, b = s + thetaSegments + 1, c = s + thetaSegments + 2, d = s + 1;
      idx.push(a, b, d, b, c, d);
    }
    fromArrays(this, pos, nor, uv, idx);
  }
}

export class PlaneGeometry extends BufferGeometry {
  constructor(width = 1, height = 1, widthSegments = 1, heightSegments = 1) {
    super();
    this.type = 'PlaneGeometry';
    this.parameters = { width, height };
    const pos = [], nor = [], uv = [], idx = [];
    for (let iy = 0; iy <= heightSegments; iy++) for (let ix = 0; ix <= widthSegments; ix++) {
      pos.push((ix / widthSegments - 0.5) * width, (0.5 - iy / heightSegments) * height, 0);
      nor.push(0, 0, 1);
      uv.push(ix / widthSegments, 1 - iy / heightSegments);
    }
    for (let iy = 0; iy < heightSegments; iy++) for (let ix = 0; ix < widthSegments; ix++) {
      const a = ix + (widthSegments + 1) * iy, b = ix + (widthSegments + 1) * (iy + 1), c = ix + 1 + (widthSegments + 1) * (iy + 1), d = ix + 1 + (widthSegments + 1) * iy;
      idx.push(a, b, d, b, c, d);
    }
    fromArrays(this, pos, nor, uv, idx);
  }
}

// ---- textures -------------------------------------------------------------------------------
export class Texture extends EventDispatcher {
  constructor(image = null, mapping, wrapS = ClampToEdgeWrapping, wrapT = ClampToEdgeWrapping, magFilter = LinearFilter, minFilter = LinearMipmapLinearFilter, format = RGBAFormat, type, anisotropy = 1, colorSpace = NoColorSpace) {
    super();
    this.id = nextId++;
    this.uuid = MathUtils.generateUUID();
    this.name = '';
    this.image = image;
    this.mipmaps = [];
    this.wrapS = wrapS; this.wrapT = wrapT;
    this.magFilter = magFilter; this.minFilter = minFilter;
    this.format = format;
    this.anisotropy = anisotropy;
    this.colorSpace = colorSpace;
    this.offset = new Vector2(0, 0);
    this.repeat = new Vector2(1, 1);
    this.center = new Vector2(0, 0);
    this.rotation = 0;
    this.matrix = new Matrix3();
    this.matrixAutoUpdate = true;
    this.generateMipmaps = true;
    this.flipY = true;
    this.channel = 0;
    this.version = 0;
    this.userData = {};
  }
  get isTexture() { return true; }
  set needsUpdate(v) { if (v) this.version++; }
  updateMatrix() { this.matrix.setUvTransform(this.offset.x, this.offset.y, this.repeat.x, this.repeat.y, this.rotation, this.center.x, this.center.y); }
  copy(s) {
    this.name = s.name; this.image = s.image; this.mipmaps = s.mipmaps.slice();
    this.wrapS = s.wrapS; this.wrapT = s.wrapT; this.magFilter = s.magFilter; this.minFilter = s.minFilter;
    this.format = s.format; this.anisotropy = s.anisotropy; this.colorSpace = s.colorSpace;
    this.offset.copy(s.offset); this.repeat.copy(s.repeat); this.center.copy(s.center); this.rotation = s.rotation;
    this.generateMipmaps = s.generateMipmaps; this.flipY = s.flipY; this.channel = s.channel;
    this.userData = { ...s.userData };
    this.needsUpdate = true;
    return this;
  }
  clone() { return new this.constructor().copy(this); }
  dispose() { this.dispatchEvent({ type: 'dispose' }); }
}
export class DataTexture extends Texture {
  constructor(data = null, width = 1, height = 1, format, type, mapping, wrapS, wrapT, magFilter = NearestFilter, minFilter = NearestFilter) {
    super({ data, width, height }, mapping, wrapS, wrapT, magFilter, minFilter, format);
    this.generateMipmaps = false; this.flipY = false;
  }
  get isDataTexture() { return true; }
}
export class CanvasTexture extends Texture {
  constructor(canvas, ...rest) { super(canvas, ...rest); this.needsUpdate = true; }
  get isCanvasTexture() { return true; }
}
export class CompressedTexture extends Texture {
  constructor(mipmaps, width, height, format) {
    super(null);
    this.image = { width, height };
    this.mipmaps = mipmaps;
    this.format = format;
    this.flipY = false;
    this.generateMipmaps = false;
  }
  get isCompressedTexture() { return true; }
}

// ---- materials ------------------------------------------------------------------------------
export class Material extends EventDispatcher {
  constructor() {
    super();
    this.id = nextId++;
    this.uuid = MathUtils.generateUUID();
    this.name = '';
    this.type = 'Material';
    this.blending = NormalBlending;
    this.side = FrontSide;
    this.vertexColors = false;
    this.opacity = 1;
    this.transparent = false;
    this.alphaTest = 0;
    this.depthTest = true;
    this.depthWrite = true;
    this.visible = true;
    this.fog = true;
    this.polygonOffset = false; this.polygonOffsetFactor = 0; this.polygonOffsetUnits = 0;
    this.toneMapped = true;
    this.version = 0;
    this.userData = {};
  }
  get isMaterial() { return true; }
  set needsUpdate(v) { if (v) this.version++; }
  onBeforeCompile() {}
  customProgramCacheKey() { return this.onBeforeCompile.toString(); }
  setValues(values) { for (const [k, v] of Object.entries(values ?? {})) { if (v === undefined) continue; const cur = this[k]; if (cur && cur.isColor && !v?.isColor) cur.set(v); else this[k] = v; } }
  copy(s) {
    for (const k of ['name', 'blending', 'side', 'vertexColors', 'opacity', 'transparent', 'alphaTest', 'depthTest', 'depthWrite', 'visible', 'fog', 'polygonOffset', 'polygonOffsetFactor', 'polygonOffsetUnits', 'toneMapped']) this[k] = s[k];
    this.userData = { ...s.userData };
    return this;
  }
  clone() { return new this.constructor().copy(this); }
  dispose() { this.dispatchEvent({ type: 'dispose' }); }
}

function withColour(Base, type, extra = {}) {
  return class extends Base {
    constructor(params) {
      super();
      this.type = type;
      this.color = new Color(0xffffff);
      this.map = null;
      Object.assign(this, structuredCloneSafe(extra));
      for (const k of Object.keys(extra)) if (extra[k]?.isColor) this[k] = extra[k].clone();
      this.setValues(params);
    }
    copy(s) {
      super.copy(s);
      this.color.copy(s.color);
      this.map = s.map;
      for (const k of Object.keys(extra)) this[k] = s[k]?.isColor ? s[k].clone() : s[k];
      return this;
    }
  };
}
const structuredCloneSafe = (o) => Object.fromEntries(Object.entries(o).map(([k, v]) => [k, v?.isColor ? v.clone() : v]));

export class MeshBasicMaterial extends withColour(Material, 'MeshBasicMaterial', { alphaMap: null, wireframe: false }) { get isMeshBasicMaterial() { return true; } }
export class MeshLambertMaterial extends withColour(Material, 'MeshLambertMaterial', { emissive: new Color(0x000000), emissiveIntensity: 1, emissiveMap: null, alphaMap: null, wireframe: false }) { get isMeshLambertMaterial() { return true; } }
export class MeshStandardMaterial extends withColour(Material, 'MeshStandardMaterial', { emissive: new Color(0x000000), emissiveIntensity: 1, emissiveMap: null, roughness: 1, metalness: 0, wireframe: false }) { get isMeshStandardMaterial() { return true; } }
export class LineBasicMaterial extends withColour(Material, 'LineBasicMaterial', { linewidth: 1 }) { get isLineBasicMaterial() { return true; } }
export class PointsMaterial extends withColour(Material, 'PointsMaterial', { size: 1, sizeAttenuation: true }) { get isPointsMaterial() { return true; } }
export class SpriteMaterial extends withColour(Material, 'SpriteMaterial', { rotation: 0, sizeAttenuation: true }) {
  constructor(params) { super(params); if (params?.transparent === undefined) this.transparent = true; }
  get isSpriteMaterial() { return true; }
}
export class ShadowMaterial extends withColour(Material, 'ShadowMaterial', {}) { constructor(p) { super(p); this.transparent = true; } get isShadowMaterial() { return true; } }

// ---- drawable objects -----------------------------------------------------------------------
export class Mesh extends Object3D {
  constructor(geometry = new BufferGeometry(), material = new MeshBasicMaterial()) { super(); this.type = 'Mesh'; this.geometry = geometry; this.material = material; }
  get isMesh() { return true; }
  copy(s, r) { super.copy(s, r); this.geometry = s.geometry; this.material = s.material; return this; }
  raycast(raycaster, hits) { raycastMesh(this, raycaster, hits, this.matrixWorld, -1); }
}

export class InstancedMesh extends Mesh {
  constructor(geometry, material, count) {
    super(geometry, material);
    this.count = count;
    this.instanceMatrix = new InstancedBufferAttribute(new Float32Array(count * 16), 16);
    for (let i = 0; i < count; i++) this.instanceMatrix.array.set(new Matrix4().elements, i * 16);
    this.instanceColor = null;
    this.boundingSphere = null;
    this.boundingBox = null;
  }
  get isInstancedMesh() { return true; }
  setMatrixAt(i, m) { this.instanceMatrix.array.set(m.elements, i * 16); }
  getMatrixAt(i, m) { m.fromArray(this.instanceMatrix.array, i * 16); }
  setColorAt(i, c) {
    this.instanceColor ??= new InstancedBufferAttribute(new Float32Array(this.instanceMatrix.count * 3).fill(1), 3);
    c.toArray(this.instanceColor.array, i * 3);
  }
  getColorAt(i, c) { c.r = this.instanceColor.array[i * 3]; c.g = this.instanceColor.array[i * 3 + 1]; c.b = this.instanceColor.array[i * 3 + 2]; }
  computeBoundingSphere() {
    const g = this.geometry;
    if (!g.boundingSphere) g.computeBoundingSphere();
    const m = new Matrix4(), points = [];
    let r = 0;
    for (let i = 0; i < this.count; i++) {
      this.getMatrixAt(i, m);
      const s = g.boundingSphere.clone().applyMatrix4(m);
      points.push(s.center);
      r = Math.max(r, s.radius);
    }
    this.boundingSphere ??= new Sphere();
    if (!points.length) { this.boundingSphere.radius = -1; return; }
    this.boundingSphere.setFromPoints(points);
    this.boundingSphere.radius += r;
  }
  computeBoundingBox() {
    const g = this.geometry;
    if (!g.boundingBox) g.computeBoundingBox();
    this.boundingBox ??= new Box3();
    this.boundingBox.makeEmpty();
    const m = new Matrix4();
    for (let i = 0; i < this.count; i++) { this.getMatrixAt(i, m); this.boundingBox.union(g.boundingBox.clone().applyMatrix4(m)); }
  }
  raycast(raycaster, hits) {
    const m = new Matrix4(), world = new Matrix4();
    for (let i = 0; i < this.count; i++) {
      this.getMatrixAt(i, m);
      world.multiplyMatrices(this.matrixWorld, m);
      raycastMesh(this, raycaster, hits, world, i);
    }
  }
  dispose() { this.dispatchEvent({ type: 'dispose' }); }
}

export class Sprite extends Object3D {
  constructor(material = new SpriteMaterial()) { super(); this.type = 'Sprite'; this.material = material; this.center = new Vector2(0.5, 0.5); this.geometry = SPRITE_GEOMETRY; }
  get isSprite() { return true; }
  raycast(raycaster, hits) {
    const p = new Vector3().setFromMatrixPosition(this.matrixWorld);
    const s = new Sphere(p, Math.max(this.scale.x, this.scale.y) * 0.5);
    if (!raycaster.ray.intersectsSphere(s)) return;
    const d = raycaster.ray.origin.distanceTo(p);
    if (d < raycaster.near || d > raycaster.far) return;
    hits.push({ distance: d, point: p.clone(), object: this });
  }
}
const SPRITE_GEOMETRY = new PlaneGeometry(1, 1);

export class Points extends Object3D {
  constructor(geometry = new BufferGeometry(), material = new PointsMaterial()) { super(); this.type = 'Points'; this.geometry = geometry; this.material = material; }
  get isPoints() { return true; }
  raycast() {}
}

export class Line extends Object3D {
  constructor(geometry = new BufferGeometry(), material = new LineBasicMaterial()) { super(); this.type = 'Line'; this.geometry = geometry; this.material = material; }
  get isLine() { return true; }
  raycast(raycaster, hits) {
    // the closest approach of the ray to each segment, within the raycaster's line threshold
    const pos = this.geometry.attributes.position;
    if (!pos) return;
    const threshold = raycaster.params.Line?.threshold ?? 1;
    const a = new Vector3(), b = new Vector3(), step = this.isLineSegments ? 2 : 1;
    const n = pos.count - (this.isLineSegments ? 1 : this.isLineLoop ? 0 : 1);
    for (let i = 0; i < n; i += step) {
      a.fromBufferAttribute(pos, i).applyMatrix4(this.matrixWorld);
      b.fromBufferAttribute(pos, (i + 1) % pos.count).applyMatrix4(this.matrixWorld);
      const hit = closestOnSegment(raycaster.ray, a, b);
      if (hit && hit.dist <= threshold && hit.t >= raycaster.near && hit.t <= raycaster.far) hits.push({ distance: hit.t, point: hit.point, index: i, object: this });
    }
  }
}
export class LineSegments extends Line { constructor(g, m) { super(g, m); this.type = 'LineSegments'; } get isLineSegments() { return true; } }
export class LineLoop extends Line { constructor(g, m) { super(g, m); this.type = 'LineLoop'; } get isLineLoop() { return true; } }

function closestOnSegment(ray, a, b) {
  const u = new Vector3().subVectors(b, a), v = ray.direction, w = new Vector3().subVectors(a, ray.origin);
  const uu = u.dot(u), uv = u.dot(v), vv = v.dot(v), uw = u.dot(w), vw = v.dot(w);
  const den = uu * vv - uv * uv;
  let s = den > 1e-9 ? (uv * vw - vv * uw) / den : 0;
  s = Math.max(0, Math.min(1, s));
  const onSeg = a.clone().addScaledVector(u, s);
  const t = Math.max(0, onSeg.clone().sub(ray.origin).dot(v) / vv);
  const onRay = ray.origin.clone().addScaledVector(v, t);
  return { t, dist: onSeg.distanceTo(onRay), point: onSeg };
}

// Box3Helper: the edges of a box, as lines.
export class Box3Helper extends LineSegments {
  constructor(box, color = 0xffff00) {
    const g = new BufferGeometry();
    g.setAttribute('position', new Float32BufferAttribute(new Float32Array(72), 3));
    super(g, new LineBasicMaterial({ color }));
    this.box = box;
    this.type = 'Box3Helper';
    this.frustumCulled = false;
  }
  updateMatrixWorld(force) {
    const b = this.box, p = this.geometry.attributes.position.array;
    if (!b.isEmpty()) {
      const c = [[b.min.x, b.min.y, b.min.z], [b.max.x, b.min.y, b.min.z], [b.max.x, b.max.y, b.min.z], [b.min.x, b.max.y, b.min.z], [b.min.x, b.min.y, b.max.z], [b.max.x, b.min.y, b.max.z], [b.max.x, b.max.y, b.max.z], [b.min.x, b.max.y, b.max.z]];
      const edges = [0, 1, 1, 2, 2, 3, 3, 0, 4, 5, 5, 6, 6, 7, 7, 4, 0, 4, 1, 5, 2, 6, 3, 7];
      edges.forEach((k, i) => p.set(c[k], i * 3));
      this.geometry.attributes.position.needsUpdate = true;
    }
    super.updateMatrixWorld(force);
  }
}

// ---- picking --------------------------------------------------------------------------------
// scratch for raycastMesh (the walk and line-of-sight casts run it many times a frame); only a hit is new
const RC = { sphere: new Sphere(), inv: new Matrix4(), local: new Ray(), a: new Vector3(), b: new Vector3(), c: new Vector3(), hit: new Vector3(), point: new Vector3() };
function raycastMesh(mesh, raycaster, hits, world, instanceId) {
  // a GPU-skinned figure part (zone-viewer/figureanim.js): its posed vertices come from the figure's palette
  const g = mesh.geometry, sk = mesh.userData?.gpuSkin, pos = sk?.positions && g.attributes?.skinIndex ? sk.positions(g) : g.attributes?.position;
  if (!pos || !mesh.material) return;
  // The bounds must be those of the vertices tested: a posed part can lie wholly outside its bind-pose box (a
  // figure's legs bound at z -63..-7 stand at 7..62), and the bind bounds then rejected every click on it.
  const { box, sphere: ball } = objectBounds(mesh);
  const sphere = RC.sphere.copy(ball).applyMatrix4(world);
  if (!raycaster.ray.intersectsSphere(sphere)) return;
  const inv = RC.inv.copy(world).invert();
  const local = RC.local.copy(raycaster.ray).applyMatrix4(inv);
  if (!local.intersectsBox(box)) return;
  const mat = Array.isArray(mesh.material) ? mesh.material[0] : mesh.material;
  const backface = mat.side === FrontSide;
  const { a, b, c, hit, point } = RC;
  const idx = g.index?.array;
  const n = idx ? g.index.count : pos.count;
  let best = null;
  for (let i = 0; i < n; i += 3) {
    const i0 = idx ? idx[i] : i, i1 = idx ? idx[i + 1] : i + 1, i2 = idx ? idx[i + 2] : i + 2;
    a.fromBufferAttribute(pos, i0); b.fromBufferAttribute(pos, i1); c.fromBufferAttribute(pos, i2);
    const p = mat.side === BackSide ? local.intersectTriangle(c, b, a, true, hit) : local.intersectTriangle(a, b, c, backface, hit);
    if (!p) continue;
    point.copy(p).applyMatrix4(world);
    const distance = raycaster.ray.origin.distanceTo(point);
    if (distance < raycaster.near || distance > raycaster.far) continue;
    if (!best || distance < best.distance) best = { distance, point: point.clone(), faceIndex: Math.floor(i / 3), face: { a: i0, b: i1, c: i2 }, object: mesh };
  }
  if (best) { if (instanceId >= 0) best.instanceId = instanceId; hits.push(best); }
}

export class Raycaster {
  constructor(origin, direction, near = 0, far = Infinity) {
    this.ray = new Ray(origin?.clone?.() ?? new Vector3(), direction?.clone?.() ?? new Vector3(0, 0, -1));
    this.near = near; this.far = far;
    this.camera = null;
    this.layers = new Layers();
    this.params = { Mesh: {}, Line: { threshold: 1 }, Points: { threshold: 1 }, Sprite: {} };
  }
  set(origin, direction) { this.ray.set(origin, direction); }
  setFromCamera(coords, camera) {
    this.camera = camera;
    this.ray.origin.setFromMatrixPosition(camera.matrixWorld);
    this.ray.direction.set(coords.x, coords.y, 0.5).unproject(camera).sub(this.ray.origin).normalize();
  }
  intersectObject(object, recursive = true, hits = []) {
    if (object.layers.test(this.layers)) object.raycast?.(this, hits);
    if (recursive) for (const c of object.children) this.intersectObject(c, true, hits);
    hits.sort((x, y) => x.distance - y.distance);
    return hits;
  }
  intersectObjects(objects, recursive = true, hits = []) {
    for (const o of objects) this.intersectObject(o, recursive, hits);
    hits.sort((x, y) => x.distance - y.distance);
    return hits;
  }
}

// ---- time -----------------------------------------------------------------------------------
export class Clock {
  constructor(autoStart = true) { this.autoStart = autoStart; this.startTime = 0; this.oldTime = 0; this.elapsedTime = 0; this.running = false; }
  start() { this.startTime = performance.now(); this.oldTime = this.startTime; this.elapsedTime = 0; this.running = true; }
  stop() { this.getElapsedTime(); this.running = false; this.autoStart = false; }
  getElapsedTime() { this.getDelta(); return this.elapsedTime; }
  getDelta() {
    let diff = 0;
    if (this.autoStart && !this.running) { this.start(); return 0; }
    if (this.running) { const now = performance.now(); diff = (now - this.oldTime) / 1000; this.oldTime = now; this.elapsedTime += diff; }
    return diff;
  }
}
