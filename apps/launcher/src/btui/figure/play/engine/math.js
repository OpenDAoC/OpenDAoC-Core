// The engine's maths: vectors, matrices, quaternions, colours, bounds and rays, with the method names and
// conventions of the three.js classes they replace (column-major matrices, right-handed, radians), so code
// moves over by changing its import. Only what the game and the zone viewer use is here.

// Math.hypot without the garbage: Chrome's builtin copies its arguments into a fresh array on every call (~9-12 MB/s
// of garbage from the per-frame distance checks before these)
export function hypot2(a, b) { return Math.sqrt(a * a + b * b); }
export function hypot3(a, b, c) { return Math.sqrt(a * a + b * b + c * c); }

export const MathUtils = {
  DEG2RAD: Math.PI / 180,
  RAD2DEG: 180 / Math.PI,
  degToRad: (d) => d * (Math.PI / 180),
  radToDeg: (r) => r * (180 / Math.PI),
  clamp: (v, lo, hi) => Math.max(lo, Math.min(hi, v)),
  lerp: (a, b, t) => a + (b - a) * t,
  smoothstep: (x, lo, hi) => (x <= lo ? 0 : x >= hi ? 1 : ((x - lo) / (hi - lo)) ** 2 * (3 - 2 * ((x - lo) / (hi - lo)))),
  euclideanModulo: (n, m) => ((n % m) + m) % m,
  generateUUID: () => (globalThis.crypto?.randomUUID?.() ?? `${Math.random()}`.slice(2)),
};

export class Vector2 {
  constructor(x = 0, y = 0) { this.x = x; this.y = y; }
  get isVector2() { return true; }
  set(x, y) { this.x = x; this.y = y; return this; }
  copy(v) { this.x = v.x; this.y = v.y; return this; }
  clone() { return new Vector2(this.x, this.y); }
  add(v) { this.x += v.x; this.y += v.y; return this; }
  sub(v) { this.x -= v.x; this.y -= v.y; return this; }
  multiplyScalar(s) { this.x *= s; this.y *= s; return this; }
  divideScalar(s) { return this.multiplyScalar(1 / s); }
  dot(v) { return this.x * v.x + this.y * v.y; }
  lengthSq() { return this.x * this.x + this.y * this.y; }
  length() { return Math.sqrt(this.lengthSq()); }
  normalize() { return this.divideScalar(this.length() || 1); }
  distanceTo(v) { return hypot2(this.x - v.x, this.y - v.y); }
  equals(v) { return v.x === this.x && v.y === this.y; }
  toArray() { return [this.x, this.y]; }
}

export class Vector3 {
  constructor(x = 0, y = 0, z = 0) { this.x = x; this.y = y; this.z = z; }
  get isVector3() { return true; }
  set(x, y, z) { this.x = x; this.y = y; this.z = z; return this; }
  setScalar(s) { this.x = this.y = this.z = s; return this; }
  copy(v) { this.x = v.x; this.y = v.y; this.z = v.z; return this; }
  clone() { return new Vector3(this.x, this.y, this.z); }
  add(v) { this.x += v.x; this.y += v.y; this.z += v.z; return this; }
  addScalar(s) { this.x += s; this.y += s; this.z += s; return this; }
  addVectors(a, b) { this.x = a.x + b.x; this.y = a.y + b.y; this.z = a.z + b.z; return this; }
  addScaledVector(v, s) { this.x += v.x * s; this.y += v.y * s; this.z += v.z * s; return this; }
  sub(v) { this.x -= v.x; this.y -= v.y; this.z -= v.z; return this; }
  subVectors(a, b) { this.x = a.x - b.x; this.y = a.y - b.y; this.z = a.z - b.z; return this; }
  multiply(v) { this.x *= v.x; this.y *= v.y; this.z *= v.z; return this; }
  multiplyScalar(s) { this.x *= s; this.y *= s; this.z *= s; return this; }
  divideScalar(s) { return this.multiplyScalar(1 / s); }
  negate() { this.x = -this.x; this.y = -this.y; this.z = -this.z; return this; }
  min(v) { this.x = Math.min(this.x, v.x); this.y = Math.min(this.y, v.y); this.z = Math.min(this.z, v.z); return this; }
  max(v) { this.x = Math.max(this.x, v.x); this.y = Math.max(this.y, v.y); this.z = Math.max(this.z, v.z); return this; }
  dot(v) { return this.x * v.x + this.y * v.y + this.z * v.z; }
  cross(v) { return this.crossVectors(this, v); }
  crossVectors(a, b) {
    const ax = a.x, ay = a.y, az = a.z, bx = b.x, by = b.y, bz = b.z;
    this.x = ay * bz - az * by; this.y = az * bx - ax * bz; this.z = ax * by - ay * bx;
    return this;
  }
  lengthSq() { return this.x * this.x + this.y * this.y + this.z * this.z; }
  length() { return Math.sqrt(this.lengthSq()); }
  normalize() { return this.divideScalar(this.length() || 1); }
  setLength(l) { return this.normalize().multiplyScalar(l); }
  distanceTo(v) { return Math.sqrt(this.distanceToSquared(v)); }
  distanceToSquared(v) { const dx = this.x - v.x, dy = this.y - v.y, dz = this.z - v.z; return dx * dx + dy * dy + dz * dz; }
  lerp(v, t) { this.x += (v.x - this.x) * t; this.y += (v.y - this.y) * t; this.z += (v.z - this.z) * t; return this; }
  lerpVectors(a, b, t) { this.x = a.x + (b.x - a.x) * t; this.y = a.y + (b.y - a.y) * t; this.z = a.z + (b.z - a.z) * t; return this; }
  equals(v) { return v.x === this.x && v.y === this.y && v.z === this.z; }
  applyMatrix3(m) {
    const x = this.x, y = this.y, z = this.z, e = m.elements;
    this.x = e[0] * x + e[3] * y + e[6] * z; this.y = e[1] * x + e[4] * y + e[7] * z; this.z = e[2] * x + e[5] * y + e[8] * z;
    return this;
  }
  applyMatrix4(m) {
    const x = this.x, y = this.y, z = this.z, e = m.elements;
    const w = 1 / (e[3] * x + e[7] * y + e[11] * z + e[15]);
    this.x = (e[0] * x + e[4] * y + e[8] * z + e[12]) * w;
    this.y = (e[1] * x + e[5] * y + e[9] * z + e[13]) * w;
    this.z = (e[2] * x + e[6] * y + e[10] * z + e[14]) * w;
    return this;
  }
  transformDirection(m) {
    const x = this.x, y = this.y, z = this.z, e = m.elements;
    this.x = e[0] * x + e[4] * y + e[8] * z; this.y = e[1] * x + e[5] * y + e[9] * z; this.z = e[2] * x + e[6] * y + e[10] * z;
    return this.normalize();
  }
  applyQuaternion(q) {
    const vx = this.x, vy = this.y, vz = this.z, qx = q.x, qy = q.y, qz = q.z, qw = q.w;
    const tx = 2 * (qy * vz - qz * vy), ty = 2 * (qz * vx - qx * vz), tz = 2 * (qx * vy - qy * vx);
    this.x = vx + qw * tx + qy * tz - qz * ty;
    this.y = vy + qw * ty + qz * tx - qx * tz;
    this.z = vz + qw * tz + qx * ty - qy * tx;
    return this;
  }
  applyAxisAngle(axis, angle) { return this.applyQuaternion(new Quaternion().setFromAxisAngle(axis, angle)); }
  project(camera) { return this.applyMatrix4(camera.matrixWorldInverse).applyMatrix4(camera.projectionMatrix); }
  unproject(camera) { return this.applyMatrix4(camera.projectionMatrixInverse).applyMatrix4(camera.matrixWorld); }
  setFromMatrixPosition(m) { const e = m.elements; return this.set(e[12], e[13], e[14]); }
  setFromMatrixColumn(m, i) { const e = m.elements; return this.set(e[i * 4], e[i * 4 + 1], e[i * 4 + 2]); }
  setFromMatrixScale(m) {
    const e = m.elements;
    return this.set(hypot3(e[0], e[1], e[2]), hypot3(e[4], e[5], e[6]), hypot3(e[8], e[9], e[10]));
  }
  fromArray(a, o = 0) { this.x = a[o]; this.y = a[o + 1]; this.z = a[o + 2]; return this; }
  toArray(a = [], o = 0) { a[o] = this.x; a[o + 1] = this.y; a[o + 2] = this.z; return a; }
  fromBufferAttribute(attr, i) { this.x = attr.getX(i); this.y = attr.getY(i); this.z = attr.getZ(i); return this; }
  *[Symbol.iterator]() { yield this.x; yield this.y; yield this.z; }
}

const noop = () => {};
let eulerTemp;

export class Quaternion {
  constructor(x = 0, y = 0, z = 0, w = 1) { this.x = x; this.y = y; this.z = z; this.w = w; this._onChange = noop; }
  get isQuaternion() { return true; }
  set(x, y, z, w) { this.x = x; this.y = y; this.z = z; this.w = w; this._onChange(); return this; }
  _setChange(fn) { this._onChange = fn; }
  copy(q) { return this.set(q.x, q.y, q.z, q.w); }
  clone() { return new Quaternion(this.x, this.y, this.z, this.w); }
  identity() { return this.set(0, 0, 0, 1); }
  setFromAxisAngle(axis, angle) {
    const h = angle / 2, s = Math.sin(h);
    return this.set(axis.x * s, axis.y * s, axis.z * s, Math.cos(h));
  }
  setFromEuler(e) {
    // XYZ order (three.js's default)
    const c1 = Math.cos(e.x / 2), c2 = Math.cos(e.y / 2), c3 = Math.cos(e.z / 2);
    const s1 = Math.sin(e.x / 2), s2 = Math.sin(e.y / 2), s3 = Math.sin(e.z / 2);
    return this.set(s1 * c2 * c3 + c1 * s2 * s3, c1 * s2 * c3 - s1 * c2 * s3, c1 * c2 * s3 + s1 * s2 * c3, c1 * c2 * c3 - s1 * s2 * s3);
  }
  setFromRotationMatrix(m) {
    const te = m.elements, m11 = te[0], m12 = te[4], m13 = te[8], m21 = te[1], m22 = te[5], m23 = te[9], m31 = te[2], m32 = te[6], m33 = te[10];
    const trace = m11 + m22 + m33;
    if (trace > 0) { const s = 0.5 / Math.sqrt(trace + 1); return this.set((m32 - m23) * s, (m13 - m31) * s, (m21 - m12) * s, 0.25 / s); }
    if (m11 > m22 && m11 > m33) { const s = 2 * Math.sqrt(1 + m11 - m22 - m33); return this.set(0.25 * s, (m12 + m21) / s, (m13 + m31) / s, (m32 - m23) / s); }
    if (m22 > m33) { const s = 2 * Math.sqrt(1 + m22 - m11 - m33); return this.set((m12 + m21) / s, 0.25 * s, (m23 + m32) / s, (m13 - m31) / s); }
    const s = 2 * Math.sqrt(1 + m33 - m11 - m22);
    return this.set((m13 + m31) / s, (m23 + m32) / s, 0.25 * s, (m21 - m12) / s);
  }
  multiply(q) { return this.multiplyQuaternions(this, q); }
  premultiply(q) { return this.multiplyQuaternions(q, this); }
  multiplyQuaternions(a, b) {
    const ax = a.x, ay = a.y, az = a.z, aw = a.w, bx = b.x, by = b.y, bz = b.z, bw = b.w;
    return this.set(ax * bw + aw * bx + ay * bz - az * by, ay * bw + aw * by + az * bx - ax * bz, az * bw + aw * bz + ax * by - ay * bx, aw * bw - ax * bx - ay * by - az * bz);
  }
  invert() { return this.set(-this.x, -this.y, -this.z, this.w); }
  length() { return Math.sqrt(this.x * this.x + this.y * this.y + this.z * this.z + this.w * this.w); }
  normalize() { const l = this.length() || 1; return this.set(this.x / l, this.y / l, this.z / l, this.w / l); }
  dot(q) { return this.x * q.x + this.y * q.y + this.z * q.z + this.w * q.w; }
  slerp(qb, t) {
    if (t === 0) return this;
    if (t === 1) return this.copy(qb);
    const x = this.x, y = this.y, z = this.z, w = this.w;
    let cos = w * qb.w + x * qb.x + y * qb.y + z * qb.z;
    let bx = qb.x, by = qb.y, bz = qb.z, bw = qb.w;
    if (cos < 0) { cos = -cos; bx = -bx; by = -by; bz = -bz; bw = -bw; }
    if (cos >= 1) return this;
    const sqrSin = 1 - cos * cos;
    if (sqrSin <= Number.EPSILON) {
      const s = 1 - t;
      return this.set(s * x + t * bx, s * y + t * by, s * z + t * bz, s * w + t * bw).normalize();
    }
    const sin = Math.sqrt(sqrSin), half = Math.atan2(sin, cos);
    const ra = Math.sin((1 - t) * half) / sin, rb = Math.sin(t * half) / sin;
    return this.set(x * ra + bx * rb, y * ra + by * rb, z * ra + bz * rb, w * ra + bw * rb);
  }
  slerpQuaternions(a, b, t) { return this.copy(a).slerp(b, t); }
  fromArray(a, o = 0) { return this.set(a[o], a[o + 1], a[o + 2], a[o + 3]); }
  toArray(a = [], o = 0) { a[o] = this.x; a[o + 1] = this.y; a[o + 2] = this.z; a[o + 3] = this.w; return a; }
}

export class Euler {
  constructor(x = 0, y = 0, z = 0, order = 'XYZ') { this._x = x; this._y = y; this._z = z; this.order = order; this._onChange = noop; }
  get isEuler() { return true; }
  get x() { return this._x; } set x(v) { this._x = v; this._onChange(); }
  get y() { return this._y; } set y(v) { this._y = v; this._onChange(); }
  get z() { return this._z; } set z(v) { this._z = v; this._onChange(); }
  set(x, y, z, order = this.order) { this._x = x; this._y = y; this._z = z; this.order = order; this._onChange(); return this; }
  copy(e) { return this.set(e.x, e.y, e.z, e.order); }
  setFromQuaternion(q) {
    const e = (eulerTemp ??= new Matrix4()).makeRotationFromQuaternion(q).elements;
    const m13 = e[8];
    this._y = Math.asin(MathUtils.clamp(m13, -1, 1));
    if (Math.abs(m13) < 0.9999999) { this._x = Math.atan2(-e[9], e[10]); this._z = Math.atan2(-e[4], e[0]); }
    else { this._x = Math.atan2(e[6], e[5]); this._z = 0; }
    this._onChange();
    return this;
  }
  _setChange(fn) { this._onChange = fn; }
}

export class Matrix3 {
  constructor() { this.elements = [1, 0, 0, 0, 1, 0, 0, 0, 1]; }
  get isMatrix3() { return true; }
  set(n11, n12, n13, n21, n22, n23, n31, n32, n33) {
    const e = this.elements;
    e[0] = n11; e[1] = n21; e[2] = n31; e[3] = n12; e[4] = n22; e[5] = n32; e[6] = n13; e[7] = n23; e[8] = n33;
    return this;
  }
  identity() { return this.set(1, 0, 0, 0, 1, 0, 0, 0, 1); }
  copy(m) { this.elements = m.elements.slice(); return this; }
  clone() { return new Matrix3().copy(this); }
  setFromMatrix4(m) { const e = m.elements; return this.set(e[0], e[4], e[8], e[1], e[5], e[9], e[2], e[6], e[10]); }
  getNormalMatrix(m) { return this.setFromMatrix4(m).invert().transpose(); }
  transpose() { const e = this.elements; let t; t = e[1]; e[1] = e[3]; e[3] = t; t = e[2]; e[2] = e[6]; e[6] = t; t = e[5]; e[5] = e[7]; e[7] = t; return this; }
  determinant() { const e = this.elements; return e[0] * (e[4] * e[8] - e[7] * e[5]) - e[3] * (e[1] * e[8] - e[7] * e[2]) + e[6] * (e[1] * e[5] - e[4] * e[2]); }
  invert() {
    const e = this.elements, n11 = e[0], n21 = e[1], n31 = e[2], n12 = e[3], n22 = e[4], n32 = e[5], n13 = e[6], n23 = e[7], n33 = e[8];
    const t11 = n33 * n22 - n32 * n23, t12 = n32 * n13 - n33 * n12, t13 = n23 * n12 - n22 * n13;
    const det = n11 * t11 + n21 * t12 + n31 * t13;
    if (det === 0) return this.set(0, 0, 0, 0, 0, 0, 0, 0, 0);
    const d = 1 / det;
    e[0] = t11 * d; e[1] = (n31 * n23 - n33 * n21) * d; e[2] = (n32 * n21 - n31 * n22) * d;
    e[3] = t12 * d; e[4] = (n33 * n11 - n31 * n13) * d; e[5] = (n31 * n12 - n32 * n11) * d;
    e[6] = t13 * d; e[7] = (n21 * n13 - n23 * n11) * d; e[8] = (n22 * n11 - n21 * n12) * d;
    return this;
  }
  // texture transforms (Texture.updateMatrix)
  setUvTransform(tx, ty, sx, sy, rotation, cx, cy) {
    const c = Math.cos(rotation), s = Math.sin(rotation);
    return this.set(sx * c, sx * s, -sx * (c * cx + s * cy) + cx + tx, -sy * s, sy * c, -sy * (-s * cx + c * cy) + cy + ty, 0, 0, 1);
  }
}

export class Matrix4 {
  constructor() { this.elements = [1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1]; }
  get isMatrix4() { return true; }
  set(n11, n12, n13, n14, n21, n22, n23, n24, n31, n32, n33, n34, n41, n42, n43, n44) {
    const e = this.elements;
    e[0] = n11; e[4] = n12; e[8] = n13; e[12] = n14;
    e[1] = n21; e[5] = n22; e[9] = n23; e[13] = n24;
    e[2] = n31; e[6] = n32; e[10] = n33; e[14] = n34;
    e[3] = n41; e[7] = n42; e[11] = n43; e[15] = n44;
    return this;
  }
  identity() { return this.set(1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1); }
  copy(m) { const e = this.elements, s = m.elements; for (let i = 0; i < 16; i++) e[i] = s[i]; return this; }
  clone() { return new Matrix4().copy(this); }
  fromArray(a, o = 0) { for (let i = 0; i < 16; i++) this.elements[i] = a[i + o]; return this; }
  toArray(a = [], o = 0) { for (let i = 0; i < 16; i++) a[i + o] = this.elements[i]; return a; }
  equals(m) { return this.elements.every((v, i) => v === m.elements[i]); }
  multiply(m) { return this.multiplyMatrices(this, m); }
  premultiply(m) { return this.multiplyMatrices(m, this); }
  multiplyMatrices(a, b) {
    const ae = a.elements, be = b.elements, te = this.elements;
    const a11 = ae[0], a12 = ae[4], a13 = ae[8], a14 = ae[12], a21 = ae[1], a22 = ae[5], a23 = ae[9], a24 = ae[13];
    const a31 = ae[2], a32 = ae[6], a33 = ae[10], a34 = ae[14], a41 = ae[3], a42 = ae[7], a43 = ae[11], a44 = ae[15];
    const b11 = be[0], b12 = be[4], b13 = be[8], b14 = be[12], b21 = be[1], b22 = be[5], b23 = be[9], b24 = be[13];
    const b31 = be[2], b32 = be[6], b33 = be[10], b34 = be[14], b41 = be[3], b42 = be[7], b43 = be[11], b44 = be[15];
    te[0] = a11 * b11 + a12 * b21 + a13 * b31 + a14 * b41; te[4] = a11 * b12 + a12 * b22 + a13 * b32 + a14 * b42;
    te[8] = a11 * b13 + a12 * b23 + a13 * b33 + a14 * b43; te[12] = a11 * b14 + a12 * b24 + a13 * b34 + a14 * b44;
    te[1] = a21 * b11 + a22 * b21 + a23 * b31 + a24 * b41; te[5] = a21 * b12 + a22 * b22 + a23 * b32 + a24 * b42;
    te[9] = a21 * b13 + a22 * b23 + a23 * b33 + a24 * b43; te[13] = a21 * b14 + a22 * b24 + a23 * b34 + a24 * b44;
    te[2] = a31 * b11 + a32 * b21 + a33 * b31 + a34 * b41; te[6] = a31 * b12 + a32 * b22 + a33 * b32 + a34 * b42;
    te[10] = a31 * b13 + a32 * b23 + a33 * b33 + a34 * b43; te[14] = a31 * b14 + a32 * b24 + a33 * b34 + a34 * b44;
    te[3] = a41 * b11 + a42 * b21 + a43 * b31 + a44 * b41; te[7] = a41 * b12 + a42 * b22 + a43 * b32 + a44 * b42;
    te[11] = a41 * b13 + a42 * b23 + a43 * b33 + a44 * b43; te[15] = a41 * b14 + a42 * b24 + a43 * b34 + a44 * b44;
    return this;
  }
  multiplyScalar(s) { for (let i = 0; i < 16; i++) this.elements[i] *= s; return this; }
  determinant() {
    const e = this.elements;
    const n11 = e[0], n12 = e[4], n13 = e[8], n14 = e[12], n21 = e[1], n22 = e[5], n23 = e[9], n24 = e[13];
    const n31 = e[2], n32 = e[6], n33 = e[10], n34 = e[14], n41 = e[3], n42 = e[7], n43 = e[11], n44 = e[15];
    return n41 * (+n14 * n23 * n32 - n13 * n24 * n32 - n14 * n22 * n33 + n12 * n24 * n33 + n13 * n22 * n34 - n12 * n23 * n34)
      + n42 * (+n11 * n23 * n34 - n11 * n24 * n33 + n14 * n21 * n33 - n13 * n21 * n34 + n13 * n24 * n31 - n14 * n23 * n31)
      + n43 * (+n11 * n24 * n32 - n11 * n22 * n34 - n14 * n21 * n32 + n12 * n21 * n34 + n14 * n22 * n31 - n12 * n24 * n31)
      + n44 * (-n13 * n22 * n31 - n11 * n23 * n32 + n11 * n22 * n33 + n13 * n21 * n32 - n12 * n21 * n33 + n12 * n23 * n31);
  }
  transpose() {
    const e = this.elements; let t;
    t = e[1]; e[1] = e[4]; e[4] = t; t = e[2]; e[2] = e[8]; e[8] = t; t = e[6]; e[6] = e[9]; e[9] = t;
    t = e[3]; e[3] = e[12]; e[12] = t; t = e[7]; e[7] = e[13]; e[13] = t; t = e[11]; e[11] = e[14]; e[14] = t;
    return this;
  }
  invert() {
    const te = this.elements;
    const n11 = te[0], n21 = te[1], n31 = te[2], n41 = te[3], n12 = te[4], n22 = te[5], n32 = te[6], n42 = te[7];
    const n13 = te[8], n23 = te[9], n33 = te[10], n43 = te[11], n14 = te[12], n24 = te[13], n34 = te[14], n44 = te[15];
    const t11 = n23 * n34 * n42 - n24 * n33 * n42 + n24 * n32 * n43 - n22 * n34 * n43 - n23 * n32 * n44 + n22 * n33 * n44;
    const t12 = n14 * n33 * n42 - n13 * n34 * n42 - n14 * n32 * n43 + n12 * n34 * n43 + n13 * n32 * n44 - n12 * n33 * n44;
    const t13 = n13 * n24 * n42 - n14 * n23 * n42 + n14 * n22 * n43 - n12 * n24 * n43 - n13 * n22 * n44 + n12 * n23 * n44;
    const t14 = n14 * n23 * n32 - n13 * n24 * n32 - n14 * n22 * n33 + n12 * n24 * n33 + n13 * n22 * n34 - n12 * n23 * n34;
    const det = n11 * t11 + n21 * t12 + n31 * t13 + n41 * t14;
    if (det === 0) return this.set(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
    const d = 1 / det;
    te[0] = t11 * d;
    te[1] = (n24 * n33 * n41 - n23 * n34 * n41 - n24 * n31 * n43 + n21 * n34 * n43 + n23 * n31 * n44 - n21 * n33 * n44) * d;
    te[2] = (n22 * n34 * n41 - n24 * n32 * n41 + n24 * n31 * n42 - n21 * n34 * n42 - n22 * n31 * n44 + n21 * n32 * n44) * d;
    te[3] = (n23 * n32 * n41 - n22 * n33 * n41 - n23 * n31 * n42 + n21 * n33 * n42 + n22 * n31 * n43 - n21 * n32 * n43) * d;
    te[4] = t12 * d;
    te[5] = (n13 * n34 * n41 - n14 * n33 * n41 + n14 * n31 * n43 - n11 * n34 * n43 - n13 * n31 * n44 + n11 * n33 * n44) * d;
    te[6] = (n14 * n32 * n41 - n12 * n34 * n41 - n14 * n31 * n42 + n11 * n34 * n42 + n12 * n31 * n44 - n11 * n32 * n44) * d;
    te[7] = (n12 * n33 * n41 - n13 * n32 * n41 + n13 * n31 * n42 - n11 * n33 * n42 - n12 * n31 * n43 + n11 * n32 * n43) * d;
    te[8] = t13 * d;
    te[9] = (n14 * n23 * n41 - n13 * n24 * n41 - n14 * n21 * n43 + n11 * n24 * n43 + n13 * n21 * n44 - n11 * n23 * n44) * d;
    te[10] = (n12 * n24 * n41 - n14 * n22 * n41 + n14 * n21 * n42 - n11 * n24 * n42 - n12 * n21 * n44 + n11 * n22 * n44) * d;
    te[11] = (n13 * n22 * n41 - n12 * n23 * n41 - n13 * n21 * n42 + n11 * n23 * n42 + n12 * n21 * n43 - n11 * n22 * n43) * d;
    te[12] = t14 * d;
    te[13] = (n13 * n24 * n31 - n14 * n23 * n31 + n14 * n21 * n33 - n11 * n24 * n33 - n13 * n21 * n34 + n11 * n23 * n34) * d;
    te[14] = (n14 * n22 * n31 - n12 * n24 * n31 - n14 * n21 * n32 + n11 * n24 * n32 + n12 * n21 * n34 - n11 * n22 * n34) * d;
    te[15] = (n12 * n23 * n31 - n13 * n22 * n31 + n13 * n21 * n32 - n11 * n23 * n32 - n12 * n21 * n33 + n11 * n22 * n33) * d;
    return this;
  }
  setPosition(x, y, z) { const e = this.elements; if (x.isVector3) { y = x.y; z = x.z; x = x.x; } e[12] = x; e[13] = y; e[14] = z; return this; }
  makeTranslation(x, y, z) { if (x.isVector3) { y = x.y; z = x.z; x = x.x; } return this.set(1, 0, 0, x, 0, 1, 0, y, 0, 0, 1, z, 0, 0, 0, 1); }
  makeScale(x, y, z) { return this.set(x, 0, 0, 0, 0, y, 0, 0, 0, 0, z, 0, 0, 0, 0, 1); }
  makeRotationX(t) { const c = Math.cos(t), s = Math.sin(t); return this.set(1, 0, 0, 0, 0, c, -s, 0, 0, s, c, 0, 0, 0, 0, 1); }
  makeRotationY(t) { const c = Math.cos(t), s = Math.sin(t); return this.set(c, 0, s, 0, 0, 1, 0, 0, -s, 0, c, 0, 0, 0, 0, 1); }
  makeRotationZ(t) { const c = Math.cos(t), s = Math.sin(t); return this.set(c, -s, 0, 0, s, c, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1); }
  makeRotationAxis(axis, angle) {
    const c = Math.cos(angle), s = Math.sin(angle), t = 1 - c, x = axis.x, y = axis.y, z = axis.z, tx = t * x, ty = t * y;
    return this.set(tx * x + c, tx * y - s * z, tx * z + s * y, 0, tx * y + s * z, ty * y + c, ty * z - s * x, 0, tx * z - s * y, ty * z + s * x, t * z * z + c, 0, 0, 0, 0, 1);
  }
  makeRotationFromQuaternion(q) { return this.compose(new Vector3(0, 0, 0), q, new Vector3(1, 1, 1)); }
  makeRotationFromEuler(e) { return this.makeRotationFromQuaternion(new Quaternion().setFromEuler(e)); }
  makeBasis(x, y, z) { return this.set(x.x, y.x, z.x, 0, x.y, y.y, z.y, 0, x.z, y.z, z.z, 0, 0, 0, 0, 1); }
  extractBasis(x, y, z) { x.setFromMatrixColumn(this, 0); y.setFromMatrixColumn(this, 1); z.setFromMatrixColumn(this, 2); return this; }
  extractRotation(m) {
    const te = this.elements, me = m.elements;
    const sx = 1 / hypot3(me[0], me[1], me[2]), sy = 1 / hypot3(me[4], me[5], me[6]), sz = 1 / hypot3(me[8], me[9], me[10]);
    te[0] = me[0] * sx; te[1] = me[1] * sx; te[2] = me[2] * sx; te[3] = 0;
    te[4] = me[4] * sy; te[5] = me[5] * sy; te[6] = me[6] * sy; te[7] = 0;
    te[8] = me[8] * sz; te[9] = me[9] * sz; te[10] = me[10] * sz; te[11] = 0;
    te[12] = 0; te[13] = 0; te[14] = 0; te[15] = 1;
    return this;
  }
  lookAt(eye, target, up) {
    const z = new Vector3().subVectors(eye, target);
    if (z.lengthSq() === 0) z.z = 1;
    z.normalize();
    const x = new Vector3().crossVectors(up, z);
    if (x.lengthSq() === 0) { if (Math.abs(up.z) === 1) z.x += 0.0001; else z.z += 0.0001; z.normalize(); x.crossVectors(up, z); }
    x.normalize();
    const y = new Vector3().crossVectors(z, x);
    const te = this.elements;
    te[0] = x.x; te[4] = y.x; te[8] = z.x;
    te[1] = x.y; te[5] = y.y; te[9] = z.y;
    te[2] = x.z; te[6] = y.z; te[10] = z.z;
    return this;
  }
  compose(position, q, scale) {
    const te = this.elements, x = q.x, y = q.y, z = q.z, w = q.w;
    const x2 = x + x, y2 = y + y, z2 = z + z, xx = x * x2, xy = x * y2, xz = x * z2, yy = y * y2, yz = y * z2, zz = z * z2, wx = w * x2, wy = w * y2, wz = w * z2;
    const sx = scale.x, sy = scale.y, sz = scale.z;
    te[0] = (1 - (yy + zz)) * sx; te[1] = (xy + wz) * sx; te[2] = (xz - wy) * sx; te[3] = 0;
    te[4] = (xy - wz) * sy; te[5] = (1 - (xx + zz)) * sy; te[6] = (yz + wx) * sy; te[7] = 0;
    te[8] = (xz + wy) * sz; te[9] = (yz - wx) * sz; te[10] = (1 - (xx + yy)) * sz; te[11] = 0;
    te[12] = position.x; te[13] = position.y; te[14] = position.z; te[15] = 1;
    return this;
  }
  decompose(position, quaternion, scale) {
    const te = this.elements;
    let sx = hypot3(te[0], te[1], te[2]);
    const sy = hypot3(te[4], te[5], te[6]), sz = hypot3(te[8], te[9], te[10]);
    if (this.determinant() < 0) sx = -sx;
    position.set(te[12], te[13], te[14]);
    const m = this.clone(), me = m.elements;
    me[0] /= sx; me[1] /= sx; me[2] /= sx; me[4] /= sy; me[5] /= sy; me[6] /= sy; me[8] /= sz; me[9] /= sz; me[10] /= sz;
    quaternion.setFromRotationMatrix(m);
    scale.set(sx, sy, sz);
    return this;
  }
  makePerspective(left, right, top, bottom, near, far) {
    const te = this.elements;
    const x = (2 * near) / (right - left), y = (2 * near) / (top - bottom);
    const a = (right + left) / (right - left), b = (top + bottom) / (top - bottom);
    const c = -(far + near) / (far - near), d = (-2 * far * near) / (far - near);
    te[0] = x; te[4] = 0; te[8] = a; te[12] = 0;
    te[1] = 0; te[5] = y; te[9] = b; te[13] = 0;
    te[2] = 0; te[6] = 0; te[10] = c; te[14] = d;
    te[3] = 0; te[7] = 0; te[11] = -1; te[15] = 0;
    return this;
  }
  makeOrthographic(left, right, top, bottom, near, far) {
    const w = 1 / (right - left), h = 1 / (top - bottom), p = 1 / (far - near);
    return this.set(2 * w, 0, 0, -(right + left) * w, 0, 2 * h, 0, -(top + bottom) * h, 0, 0, -2 * p, -(far + near) * p, 0, 0, 0, 1);
  }
  getMaxScaleOnAxis() {
    const te = this.elements;
    return Math.sqrt(Math.max(te[0] * te[0] + te[1] * te[1] + te[2] * te[2], te[4] * te[4] + te[5] * te[5] + te[6] * te[6], te[8] * te[8] + te[9] * te[9] + te[10] * te[10]));
  }
}

export class Color {
  constructor(r, g, b) {
    this.r = 1; this.g = 1; this.b = 1;
    if (g === undefined && r !== undefined) this.set(r); else if (r !== undefined) this.setRGB(r, g, b);
  }
  get isColor() { return true; }
  set(v) {
    if (v && v.isColor) return this.copy(v);
    if (typeof v === 'number') return this.setHex(v);
    if (typeof v === 'string') return this.setStyle(v);
    return this;
  }
  // `space` 'srgb' converts from display values to linear; numbers and styles are display (sRGB) values
  setRGB(r, g, b, space = 'srgb-linear') {
    if (space === 'srgb') { this.r = srgbToLinear(r); this.g = srgbToLinear(g); this.b = srgbToLinear(b); }
    else { this.r = r; this.g = g; this.b = b; }
    return this;
  }
  setHex(hex) { return this.setRGB(((hex >> 16) & 255) / 255, ((hex >> 8) & 255) / 255, (hex & 255) / 255, 'srgb'); }
  setStyle(style) {
    let m;
    if ((m = /^#([0-9a-f]{6})$/i.exec(style))) return this.setHex(parseInt(m[1], 16));
    if ((m = /^#([0-9a-f]{3})$/i.exec(style))) return this.setHex(parseInt(m[1].split('').map((c) => c + c).join(''), 16));
    if ((m = /^rgba?\(\s*([\d.]+)\s*,\s*([\d.]+)\s*,\s*([\d.]+)/i.exec(style))) return this.setRGB(+m[1] / 255, +m[2] / 255, +m[3] / 255, 'srgb');
    return this;
  }
  setScalar(s) { this.r = this.g = this.b = s; return this; }
  copy(c) { this.r = c.r; this.g = c.g; this.b = c.b; return this; }
  clone() { return new Color().copy(this); }
  multiply(c) { this.r *= c.r; this.g *= c.g; this.b *= c.b; return this; }
  multiplyScalar(s) { this.r *= s; this.g *= s; this.b *= s; return this; }
  add(c) { this.r += c.r; this.g += c.g; this.b += c.b; return this; }
  lerp(c, t) { this.r += (c.r - this.r) * t; this.g += (c.g - this.g) * t; this.b += (c.b - this.b) * t; return this; }
  lerpColors(a, b, t) { this.r = a.r + (b.r - a.r) * t; this.g = a.g + (b.g - a.g) * t; this.b = a.b + (b.b - a.b) * t; return this; }
  equals(c) { return c.r === this.r && c.g === this.g && c.b === this.b; }
  getHex() { const s = this.clone().convertLinearToSRGB(); return (Math.round(clamp01(s.r) * 255) << 16) | (Math.round(clamp01(s.g) * 255) << 8) | Math.round(clamp01(s.b) * 255); }
  getHexString() { return this.getHex().toString(16).padStart(6, '0'); }
  getStyle() { const s = this.clone().convertLinearToSRGB(); return `rgb(${Math.round(s.r * 255)},${Math.round(s.g * 255)},${Math.round(s.b * 255)})`; }
  convertLinearToSRGB() { this.r = linearToSrgb(this.r); this.g = linearToSrgb(this.g); this.b = linearToSrgb(this.b); return this; }
  convertSRGBToLinear() { this.r = srgbToLinear(this.r); this.g = srgbToLinear(this.g); this.b = srgbToLinear(this.b); return this; }
  toArray(a = [], o = 0) { a[o] = this.r; a[o + 1] = this.g; a[o + 2] = this.b; return a; }
}
const clamp01 = (v) => Math.max(0, Math.min(1, v));
const srgbToLinear = (c) => (c < 0.04045 ? c * 0.0773993808 : Math.pow(c * 0.9478672986 + 0.0521327014, 2.4));
const linearToSrgb = (c) => (c < 0.0031308 ? c * 12.92 : 1.055 * Math.pow(c, 0.41666) - 0.055);

export class Sphere {
  constructor(center = new Vector3(), radius = -1) { this.center = center; this.radius = radius; }
  get isSphere() { return true; }
  set(c, r) { this.center.copy(c); this.radius = r; return this; }
  copy(s) { this.center.copy(s.center); this.radius = s.radius; return this; }
  clone() { return new Sphere().copy(this); }
  isEmpty() { return this.radius < 0; }
  applyMatrix4(m) { this.center.applyMatrix4(m); this.radius *= m.getMaxScaleOnAxis(); return this; }
  containsPoint(p) { return p.distanceToSquared(this.center) <= this.radius * this.radius; }
  intersectsSphere(s) { const r = this.radius + s.radius; return s.center.distanceToSquared(this.center) <= r * r; }
  setFromPoints(points) {
    const box = new Box3().setFromPoints(points);
    box.getCenter(this.center);
    let max = 0;
    for (const p of points) max = Math.max(max, this.center.distanceToSquared(p));
    this.radius = Math.sqrt(max);
    return this;
  }
}

export class Box3 {
  constructor(min = new Vector3(Infinity, Infinity, Infinity), max = new Vector3(-Infinity, -Infinity, -Infinity)) { this.min = min; this.max = max; }
  get isBox3() { return true; }
  set(min, max) { this.min.copy(min); this.max.copy(max); return this; }
  copy(b) { this.min.copy(b.min); this.max.copy(b.max); return this; }
  clone() { return new Box3().copy(this); }
  makeEmpty() { this.min.set(Infinity, Infinity, Infinity); this.max.set(-Infinity, -Infinity, -Infinity); return this; }
  isEmpty() { return this.max.x < this.min.x || this.max.y < this.min.y || this.max.z < this.min.z; }
  expandByPoint(p) { this.min.min(p); this.max.max(p); return this; }
  expandByScalar(s) { this.min.addScalar(-s); this.max.addScalar(s); return this; }
  setFromPoints(points) { this.makeEmpty(); for (const p of points) this.expandByPoint(p); return this; }
  setFromBufferAttribute(attr) {
    this.makeEmpty();
    const v = new Vector3();
    for (let i = 0; i < attr.count; i++) this.expandByPoint(v.fromBufferAttribute(attr, i));
    return this;
  }
  union(b) { this.min.min(b.min); this.max.max(b.max); return this; }
  getCenter(out) { return this.isEmpty() ? out.set(0, 0, 0) : out.addVectors(this.min, this.max).multiplyScalar(0.5); }
  getSize(out) { return this.isEmpty() ? out.set(0, 0, 0) : out.subVectors(this.max, this.min); }
  getBoundingSphere(s) { this.getCenter(s.center); s.radius = this.isEmpty() ? -1 : this.getSize(new Vector3()).length() * 0.5; return s; }
  containsPoint(p) { return p.x >= this.min.x && p.x <= this.max.x && p.y >= this.min.y && p.y <= this.max.y && p.z >= this.min.z && p.z <= this.max.z; }
  intersectsBox(b) { return !(b.max.x < this.min.x || b.min.x > this.max.x || b.max.y < this.min.y || b.min.y > this.max.y || b.max.z < this.min.z || b.min.z > this.max.z); }
  applyMatrix4(m) {
    if (this.isEmpty()) return this;
    const pts = [];
    for (let i = 0; i < 8; i++) pts.push(new Vector3(i & 1 ? this.max.x : this.min.x, i & 2 ? this.max.y : this.min.y, i & 4 ? this.max.z : this.min.z).applyMatrix4(m));
    return this.setFromPoints(pts);
  }
  setFromObject(object) {
    this.makeEmpty();
    object.updateWorldMatrix?.(true, true);
    object.traverse((o) => {
      if (!o.geometry?.attributes?.position) return;
      this.union(objectBounds(o).box.clone().applyMatrix4(o.matrixWorld));
    });
    return this;
  }
}

// The model-space bounds { box, sphere } of what a mesh draws. A GPU-skinned figure part (userData.gpuSkin,
// zone-viewer/figureanim.js) keeps its bind-pose vertices in geometry.position, so its geometry bounds are the bind
// pose's (a posed part can lie wholly outside them); its bounds come from the posed vertices (gpuSkin.positions),
// cached on that attribute until the pose changes (positions() clears .bounds).
export function objectBounds(o) {
  const g = o.geometry, sk = o.userData?.gpuSkin;
  const pos = sk?.positions && g?.attributes?.skinIndex ? sk.positions(g) : null;
  if (!pos) {
    if (!g.boundingBox) g.computeBoundingBox();
    if (!g.boundingSphere) g.computeBoundingSphere();
    const c = g.__bounds; // one answer object per geometry (picks and casts ask this per mesh per ray)
    if (c && c.box === g.boundingBox && c.sphere === g.boundingSphere) return c;
    return (g.__bounds = { box: g.boundingBox, sphere: g.boundingSphere });
  }
  if (!pos.bounds) {
    const b = new Box3().setFromBufferAttribute(pos), s = new Sphere();
    b.getCenter(s.center); s.radius = b.isEmpty() ? -1 : b.max.distanceTo(s.center);
    pos.bounds = { box: b, sphere: s };
  }
  return pos.bounds;
}

export class Plane {
  constructor(normal = new Vector3(1, 0, 0), constant = 0) { this.normal = normal; this.constant = constant; }
  get isPlane() { return true; }
  set(n, c) { this.normal.copy(n); this.constant = c; return this; }
  setComponents(x, y, z, w) { this.normal.set(x, y, z); this.constant = w; return this; }
  setFromNormalAndCoplanarPoint(n, p) { this.normal.copy(n); this.constant = -p.dot(this.normal); return this; }
  normalize() { const l = 1 / this.normal.length(); this.normal.multiplyScalar(l); this.constant *= l; return this; }
  distanceToPoint(p) { return this.normal.dot(p) + this.constant; }
  copy(p) { this.normal.copy(p.normal); this.constant = p.constant; return this; }
  clone() { return new Plane().copy(this); }
}

export class Frustum {
  constructor() { this.planes = [0, 1, 2, 3, 4, 5].map(() => new Plane()); }
  setFromProjectionMatrix(m) {
    const e = m.elements, p = this.planes;
    const me = (i) => e[i];
    p[0].setComponents(me(3) - me(0), me(7) - me(4), me(11) - me(8), me(15) - me(12)).normalize();
    p[1].setComponents(me(3) + me(0), me(7) + me(4), me(11) + me(8), me(15) + me(12)).normalize();
    p[2].setComponents(me(3) + me(1), me(7) + me(5), me(11) + me(9), me(15) + me(13)).normalize();
    p[3].setComponents(me(3) - me(1), me(7) - me(5), me(11) - me(9), me(15) - me(13)).normalize();
    p[4].setComponents(me(3) - me(2), me(7) - me(6), me(11) - me(10), me(15) - me(14)).normalize();
    p[5].setComponents(me(3) + me(2), me(7) + me(6), me(11) + me(10), me(15) + me(14)).normalize();
    return this;
  }
  intersectsSphere(s) {
    for (const p of this.planes) if (p.distanceToPoint(s.center) < -s.radius) return false;
    return true;
  }
  containsPoint(v) { return this.planes.every((p) => p.distanceToPoint(v) >= 0); }
}

// The slab test of Ray.intersectBox: the distance along the ray to the box, or null (per axis, in x, y, z order)
function rayBoxT(r, box) {
  let tmin = -Infinity, tmax = Infinity;
  for (let k = 0; k < 3; k++) {
    const key = k === 0 ? 'x' : k === 1 ? 'y' : 'z';
    const inv = 1 / r.direction[key];
    let t1 = (box.min[key] - r.origin[key]) * inv, t2 = (box.max[key] - r.origin[key]) * inv;
    if (t1 > t2) { const sw = t1; t1 = t2; t2 = sw; }
    tmin = Math.max(tmin, t1); tmax = Math.min(tmax, t2);
    if (tmin > tmax) return null;
  }
  if (tmax < 0) return null;
  return tmin >= 0 ? tmin : tmax;
}

export class Ray {
  constructor(origin = new Vector3(), direction = new Vector3(0, 0, -1)) { this.origin = origin; this.direction = direction; }
  set(o, d) { this.origin.copy(o); this.direction.copy(d); return this; }
  copy(r) { return this.set(r.origin, r.direction); }
  clone() { return new Ray().copy(this); }
  at(t, out) { return out.copy(this.origin).addScaledVector(this.direction, t); }
  applyMatrix4(m) { this.origin.applyMatrix4(m); this.direction.transformDirection(m); return this; }
  intersectsSphere(s) {
    // (scalars, no scratch vector: the casts test a sphere per collider)
    const o = this.origin, d = this.direction, vx = s.center.x - o.x, vy = s.center.y - o.y, vz = s.center.z - o.z;
    const t = vx * d.x + vy * d.y + vz * d.z;
    const vv = vx * vx + vy * vy + vz * vz;
    const d2 = vv - t * t;
    if (d2 > s.radius * s.radius) return false;
    if (t >= 0) return true;
    return vv <= s.radius * s.radius;
  }
  intersectBox(box, out) {
    const t = rayBoxT(this, box);
    return t === null ? null : this.at(t, out);
  }
  intersectsBox(box) { return rayBoxT(this, box) !== null; }
  intersectPlane(plane, out) {
    const denom = plane.normal.dot(this.direction);
    if (denom === 0) return plane.distanceToPoint(this.origin) === 0 ? out.copy(this.origin) : null;
    const t = -(this.origin.dot(plane.normal) + plane.constant) / denom;
    return t >= 0 ? this.at(t, out) : null;
  }
  // Moller-Trumbore; null when there is no hit (or it is back-facing and backfaceCulling is on)
  // (scratch vectors, not five new ones a triangle: collision rays test thousands of triangles a frame)
  intersectTriangle(a, b, c, backfaceCulling, out) {
    const e1 = TRI_E1.subVectors(b, a), e2 = TRI_E2.subVectors(c, a);
    const p = TRI_P.crossVectors(this.direction, e2);
    const det = e1.dot(p);
    if (backfaceCulling ? det < 1e-10 : Math.abs(det) < 1e-10) return null;
    const inv = 1 / det;
    const s = TRI_S.subVectors(this.origin, a);
    const u = s.dot(p) * inv;
    if (u < 0 || u > 1) return null;
    const q = TRI_Q.crossVectors(s, e1);
    const v = this.direction.dot(q) * inv;
    if (v < 0 || u + v > 1) return null;
    const t = e2.dot(q) * inv;
    if (t < 0) return null;
    return this.at(t, out);
  }
}
const TRI_E1 = new Vector3(), TRI_E2 = new Vector3(), TRI_P = new Vector3(), TRI_S = new Vector3(), TRI_Q = new Vector3();

// ---- the less common methods, kept apart from the hot paths above -----------------------------
Object.assign(Vector2.prototype, {
  subVectors(a, b) { this.x = a.x - b.x; this.y = a.y - b.y; return this; },
  addVectors(a, b) { this.x = a.x + b.x; this.y = a.y + b.y; return this; },
  setScalar(s) { this.x = this.y = s; return this; },
  lerp(v, t) { this.x += (v.x - this.x) * t; this.y += (v.y - this.y) * t; return this; },
  fromArray(a, o = 0) { this.x = a[o]; this.y = a[o + 1]; return this; },
  angle() { return Math.atan2(-this.y, -this.x) + Math.PI; },
  rotateAround(c, angle) {
    const cos = Math.cos(angle), sin = Math.sin(angle), x = this.x - c.x, y = this.y - c.y;
    this.x = x * cos - y * sin + c.x; this.y = x * sin + y * cos + c.y; return this;
  },
  distanceToSquared(v) { const dx = this.x - v.x, dy = this.y - v.y; return dx * dx + dy * dy; },
  negate() { this.x = -this.x; this.y = -this.y; return this; },
  multiply(v) { this.x *= v.x; this.y *= v.y; return this; },
  addScaledVector(v, s) { this.x += v.x * s; this.y += v.y * s; return this; },
});
Object.assign(Vector3.prototype, {
  divide(v) { this.x /= v.x; this.y /= v.y; this.z /= v.z; return this; },
  setY(y) { this.y = y; return this; },
  setX(x) { this.x = x; return this; },
  setZ(z) { this.z = z; return this; },
  manhattanDistanceTo(v) { return Math.abs(this.x - v.x) + Math.abs(this.y - v.y) + Math.abs(this.z - v.z); },
  angleTo(v) {
    const d = Math.sqrt(this.lengthSq() * v.lengthSq());
    return d === 0 ? Math.PI / 2 : Math.acos(MathUtils.clamp(this.dot(v) / d, -1, 1));
  },
  projectOnVector(v) { const d = v.lengthSq(); if (d === 0) return this.set(0, 0, 0); return this.copy(v).multiplyScalar(v.dot(this) / d); },
  projectOnPlane(n) { const t = this.clone().projectOnVector(n); return this.sub(t); },
  setFromSphericalCoords(r, phi, theta) { const s = Math.sin(phi) * r; return this.set(s * Math.sin(theta), Math.cos(phi) * r, s * Math.cos(theta)); },
  floor() { this.x = Math.floor(this.x); this.y = Math.floor(this.y); this.z = Math.floor(this.z); return this; },
  round() { this.x = Math.round(this.x); this.y = Math.round(this.y); this.z = Math.round(this.z); return this; },
  clamp(min, max) { this.x = MathUtils.clamp(this.x, min.x, max.x); this.y = MathUtils.clamp(this.y, min.y, max.y); this.z = MathUtils.clamp(this.z, min.z, max.z); return this; },
});
Object.assign(Quaternion.prototype, {
  conjugate() { return this.set(-this.x, -this.y, -this.z, this.w); },
  equals(q) { return q.x === this.x && q.y === this.y && q.z === this.z && q.w === this.w; },
  angleTo(q) { return 2 * Math.acos(Math.abs(MathUtils.clamp(this.dot(q), -1, 1))); },
  rotateTowards(q, step) { const a = this.angleTo(q); if (a === 0) return this; return this.slerp(q, Math.min(1, step / a)); },
  setFromUnitVectors(from, to) {
    let r = from.dot(to) + 1, x, y, z;
    if (r < 1e-8) {
      r = 0;
      if (Math.abs(from.x) > Math.abs(from.z)) { x = -from.y; y = from.x; z = 0; } else { x = 0; y = -from.z; z = from.y; }
    } else { x = from.y * to.z - from.z * to.y; y = from.z * to.x - from.x * to.z; z = from.x * to.y - from.y * to.x; }
    return this.set(x, y, z, r).normalize();
  },
});
Object.assign(Euler.prototype, {
  clone() { return new Euler(this._x, this._y, this._z, this.order); },
  toArray(a = [], o = 0) { a[o] = this._x; a[o + 1] = this._y; a[o + 2] = this._z; a[o + 3] = this.order; return a; },
  setFromRotationMatrix(m) { return this.setFromQuaternion(new Quaternion().setFromRotationMatrix(m)); },
});
Object.assign(Matrix4.prototype, {
  copyPosition(m) { const a = this.elements, b = m.elements; a[12] = b[12]; a[13] = b[13]; a[14] = b[14]; return this; },
  scale(v) { const e = this.elements; for (let i = 0; i < 4; i++) { e[i] *= v.x; e[i + 4] *= v.y; e[i + 8] *= v.z; } return this; },
});
Object.assign(Color.prototype, {
  getHSL(target) {
    const r = this.r, g = this.g, b = this.b; // linear, as three.js returns for its working space
    const max = Math.max(r, g, b), min = Math.min(r, g, b), l = (min + max) / 2;
    let h = 0, s = 0;
    if (min !== max) {
      const d = max - min;
      s = l <= 0.5 ? d / (max + min) : d / (2 - max - min);
      h = max === r ? (g - b) / d + (g < b ? 6 : 0) : max === g ? (b - r) / d + 2 : (r - g) / d + 4;
      h /= 6;
    }
    target.h = h; target.s = s; target.l = l;
    return target;
  },
  setHSL(h, s, l) {
    h = MathUtils.euclideanModulo(h, 1); s = MathUtils.clamp(s, 0, 1); l = MathUtils.clamp(l, 0, 1);
    if (s === 0) { this.r = this.g = this.b = l; return this; }
    const p = l <= 0.5 ? l * (1 + s) : l + s - l * s, q = 2 * l - p;
    const hue = (t) => { if (t < 0) t += 1; if (t > 1) t -= 1; if (t < 1 / 6) return q + (p - q) * 6 * t; if (t < 1 / 2) return p; if (t < 2 / 3) return q + (p - q) * 6 * (2 / 3 - t); return q; };
    this.r = hue(h + 1 / 3); this.g = hue(h); this.b = hue(h - 1 / 3);
    return this;
  },
  offsetHSL(h, s, l) { const c = this.getHSL({}); return this.setHSL(c.h + h, c.s + s, c.l + l); },
});
Object.assign(Box3.prototype, {
  setFromCenterAndSize(c, size) { const h = size.clone().multiplyScalar(0.5); this.min.copy(c).sub(h); this.max.copy(c).add(h); return this; },
  distanceToPoint(p) { return this.clampPoint(p, new Vector3()).distanceTo(p); },
  clampPoint(p, out) { return out.copy(p).clamp(this.min, this.max); },
  expandByObject(o) { return this.union(new Box3().setFromObject(o)); },
});
Object.assign(Frustum.prototype, {
  intersectsBox(box) {
    const v = new Vector3();
    for (const p of this.planes) {
      v.x = p.normal.x > 0 ? box.max.x : box.min.x; v.y = p.normal.y > 0 ? box.max.y : box.min.y; v.z = p.normal.z > 0 ? box.max.z : box.min.z;
      if (p.distanceToPoint(v) < 0) return false;
    }
    return true;
  },
  intersectsObject(o) {
    return this.intersectsSphere(objectBounds(o).sphere.clone().applyMatrix4(o.matrixWorld));
  },
});
Object.assign(Ray.prototype, {
  distanceToPoint(p) { const t = Math.max(0, p.clone().sub(this.origin).dot(this.direction)); return this.at(t, new Vector3()).distanceTo(p); },
});
Object.assign(MathUtils, {
  randFloat: (lo, hi) => lo + Math.random() * (hi - lo),
  randFloatSpread: (r) => r * (0.5 - Math.random()),
  randInt: (lo, hi) => lo + Math.floor(Math.random() * (hi - lo + 1)),
  mapLinear: (x, a1, a2, b1, b2) => b1 + ((x - a1) * (b2 - b1)) / (a2 - a1),
  inverseLerp: (x, y, v) => (x !== y ? (v - x) / (y - x) : 0),
  damp: (x, y, lambda, dt) => x + (y - x) * (1 - Math.exp(-lambda * dt)),
  pingpong: (x, length = 1) => length - Math.abs(MathUtils.euclideanModulo(x, length * 2) - length),
  isPowerOfTwo: (v) => (v & (v - 1)) === 0 && v !== 0,
});
