// The zone viewer's camera and edit controls: MapControls (orbit around a target on the ground, left drag
// pans along the ground, right drag turns, wheel dollies, eased) and TransformControls (a move/turn gizmo
// for the selected object), with the options, events and fields of three.js's controls of those names.
import { MathUtils, Plane, Quaternion, Vector2, Vector3 } from './math.js';
import {
  BufferGeometry, ConeGeometry, CylinderGeometry, EventDispatcher, Float32BufferAttribute, Group, Line, LineBasicMaterial,
  MOUSE, Mesh, MeshBasicMaterial, Object3D, PlaneGeometry, Raycaster, DoubleSide,
} from './scene.js';

const EPS = 1e-6;

export class MapControls extends EventDispatcher {
  constructor(camera, domElement) {
    super();
    this.object = camera;
    this.domElement = domElement;
    this.enabled = true;
    this.target = new Vector3();
    this.minDistance = 0; this.maxDistance = Infinity;
    this.minPolarAngle = 0; this.maxPolarAngle = Math.PI;
    this.minAzimuthAngle = -Infinity; this.maxAzimuthAngle = Infinity;
    this.enableDamping = false; this.dampingFactor = 0.05;
    this.enableZoom = true; this.zoomSpeed = 1;
    this.enableRotate = true; this.rotateSpeed = 1;
    this.enablePan = true; this.panSpeed = 1;
    this.screenSpacePanning = false;
    this.mouseButtons = { LEFT: MOUSE.PAN, MIDDLE: MOUSE.DOLLY, RIGHT: MOUSE.ROTATE };
    this.theta = 0; this.phi = 0; this.radius = 1;
    this.dTheta = 0; this.dPhi = 0; this.scale = 1;
    this.panOffset = new Vector3();
    this.state = -1;
    this.last = new Vector2();
    this.pointers = new Set();

    this.onDown = (e) => {
      if (!this.enabled) return;
      const action = e.button === 0 ? this.mouseButtons.LEFT : e.button === 1 ? this.mouseButtons.MIDDLE : e.button === 2 ? this.mouseButtons.RIGHT : null;
      if (action == null) return;
      if ((action === MOUSE.ROTATE && !this.enableRotate) || (action === MOUSE.PAN && !this.enablePan) || (action === MOUSE.DOLLY && !this.enableZoom)) return;
      // the action follows the button as three.js does: shift/ctrl/meta swap pan and turn
      let a = action;
      if ((e.ctrlKey || e.metaKey || e.shiftKey) && (a === MOUSE.PAN || a === MOUSE.ROTATE)) a = a === MOUSE.PAN ? MOUSE.ROTATE : MOUSE.PAN;
      this.state = a;
      this.last.set(e.clientX, e.clientY);
      this.pointers.add(e.pointerId);
      domElement.setPointerCapture?.(e.pointerId);
      this.dispatchEvent({ type: 'start' });
    };
    this.onMove = (e) => {
      if (!this.enabled || this.state < 0 || !this.pointers.has(e.pointerId)) return;
      const dx = e.clientX - this.last.x, dy = e.clientY - this.last.y;
      this.last.set(e.clientX, e.clientY);
      const h = domElement.clientHeight || 1;
      if (this.state === MOUSE.ROTATE) {
        this.dTheta -= ((2 * Math.PI * dx) / h) * this.rotateSpeed;
        this.dPhi -= ((2 * Math.PI * dy) / h) * this.rotateSpeed;
      } else if (this.state === MOUSE.PAN) this.pan(dx * this.panSpeed, dy * this.panSpeed);
      else if (this.state === MOUSE.DOLLY) { if (dy > 0) this.scale /= this.zoomScale(dy); else if (dy < 0) this.scale *= this.zoomScale(dy); }
      this.update();
    };
    this.onUp = (e) => {
      if (!this.pointers.delete(e.pointerId)) return;
      domElement.releasePointerCapture?.(e.pointerId);
      this.state = -1;
      this.dispatchEvent({ type: 'end' });
    };
    this.onWheel = (e) => {
      if (!this.enabled || !this.enableZoom || this.state >= 0) return;
      e.preventDefault();
      this.dispatchEvent({ type: 'start' });
      const d = e.deltaMode === 1 ? e.deltaY * 16 : e.deltaMode === 2 ? e.deltaY * 100 : e.deltaY;
      if (d < 0) this.scale *= this.zoomScale(d); else if (d > 0) this.scale /= this.zoomScale(d);
      this.update();
      this.dispatchEvent({ type: 'end' });
    };
    this.onContext = (e) => { if (this.enabled) e.preventDefault(); };
    domElement.addEventListener('pointerdown', this.onDown);
    domElement.addEventListener('pointermove', this.onMove);
    domElement.addEventListener('pointerup', this.onUp);
    domElement.addEventListener('pointercancel', this.onUp);
    domElement.addEventListener('wheel', this.onWheel, { passive: false });
    domElement.addEventListener('contextmenu', this.onContext);
    this.update();
  }

  zoomScale(delta) { return Math.pow(0.95, this.zoomSpeed * Math.abs(delta * 0.01)); }

  pan(dx, dy) {
    const cam = this.object, e = cam.matrix.elements;
    const dist = cam.position.distanceTo(this.target) * Math.tan(((cam.fov / 2) * Math.PI) / 180);
    const h = this.domElement.clientHeight || 1;
    const left = new Vector3(e[0], e[1], e[2]).multiplyScalar((-2 * dx * dist) / h);
    let up;
    if (this.screenSpacePanning) up = new Vector3(e[4], e[5], e[6]);
    else up = new Vector3(e[0], e[1], e[2]).cross(cam.up).negate(); // forward along the ground
    up.multiplyScalar((2 * dy * dist) / h);
    this.panOffset.add(left).add(up);
  }

  getDistance() { return this.object.position.distanceTo(this.target); }
  getPolarAngle() { return this.phi; }
  getAzimuthalAngle() { return this.theta; }

  update() {
    const cam = this.object;
    const offset = new Vector3().subVectors(cam.position, this.target);
    // spherical, y up
    this.radius = offset.length();
    if (this.radius < EPS) { this.theta = 0; this.phi = 0; }
    else { this.theta = Math.atan2(offset.x, offset.z); this.phi = Math.acos(MathUtils.clamp(offset.y / this.radius, -1, 1)); }
    const f = this.enableDamping ? this.dampingFactor : 1;
    this.theta += this.dTheta * f;
    this.phi += this.dPhi * f;
    this.theta = MathUtils.clamp(this.theta, this.minAzimuthAngle, this.maxAzimuthAngle);
    this.phi = MathUtils.clamp(this.phi, Math.max(EPS, this.minPolarAngle), Math.min(Math.PI - EPS, this.maxPolarAngle));
    this.target.addScaledVector(this.panOffset, f);
    this.radius = MathUtils.clamp(this.radius * this.scale, this.minDistance, this.maxDistance);
    const s = Math.sin(this.phi);
    offset.set(this.radius * s * Math.sin(this.theta), this.radius * Math.cos(this.phi), this.radius * s * Math.cos(this.theta));
    const before = cam.position.clone();
    cam.position.copy(this.target).add(offset);
    cam.lookAt(this.target);
    if (this.enableDamping) { this.dTheta *= 1 - this.dampingFactor; this.dPhi *= 1 - this.dampingFactor; this.panOffset.multiplyScalar(1 - this.dampingFactor); }
    else { this.dTheta = this.dPhi = 0; this.panOffset.set(0, 0, 0); }
    this.scale = 1;
    if (before.distanceToSquared(cam.position) > EPS) { this.dispatchEvent({ type: 'change' }); return true; }
    return false;
  }

  dispose() {
    const d = this.domElement;
    d.removeEventListener('pointerdown', this.onDown);
    d.removeEventListener('pointermove', this.onMove);
    d.removeEventListener('pointerup', this.onUp);
    d.removeEventListener('pointercancel', this.onUp);
    d.removeEventListener('wheel', this.onWheel);
    d.removeEventListener('contextmenu', this.onContext);
  }
}
export { MapControls as OrbitControls };

// ---- TransformControls ------------------------------------------------------------------------

const AXES = { X: new Vector3(1, 0, 0), Y: new Vector3(0, 1, 0), Z: new Vector3(0, 0, 1) };
const COLOURS = { X: 0xff3352, Y: 0x8adb00, Z: 0x2890ff, XY: 0x2890ff, YZ: 0xff3352, XZ: 0x8adb00 };

function handleMaterial(colour, opacity = 1) {
  return new MeshBasicMaterial({ color: colour, transparent: true, opacity, depthTest: false, depthWrite: false, side: DoubleSide, fog: false, toneMapped: false });
}
function lineMaterial(colour) {
  return new LineBasicMaterial({ color: colour, transparent: true, depthTest: false, depthWrite: false, fog: false, toneMapped: false });
}

function buildTranslate() {
  const g = new Group(), pick = new Group();
  for (const k of ['X', 'Y', 'Z']) {
    const dir = AXES[k];
    const shaft = new Mesh(new CylinderGeometry(0.0075, 0.0075, 0.5, 6), handleMaterial(COLOURS[k]));
    const tip = new Mesh(new ConeGeometry(0.04, 0.1, 12), handleMaterial(COLOURS[k]));
    const hit = new Mesh(new CylinderGeometry(0.2, 0, 0.6, 4), handleMaterial(0xffffff, 0));
    shaft.position.y = 0.25; tip.position.y = 0.55; hit.position.y = 0.3;
    for (const [m, into] of [[shaft, g], [tip, g], [hit, pick]]) {
      const holder = new Group();
      holder.add(m);
      if (k === 'X') holder.rotation.set(0, 0, -Math.PI / 2);
      if (k === 'Z') holder.rotation.set(Math.PI / 2, 0, 0);
      holder.userData.axis = k;
      m.userData.axis = k;
      into.add(holder);
    }
  }
  for (const k of ['XY', 'YZ', 'XZ']) {
    const sq = new Mesh(new PlaneGeometry(0.15, 0.15), handleMaterial(COLOURS[k], 0.5));
    const hit = new Mesh(new PlaneGeometry(0.2, 0.2), handleMaterial(0xffffff, 0));
    for (const m of [sq, hit]) {
      if (k === 'XY') m.position.set(0.15, 0.15, 0);
      if (k === 'YZ') { m.position.set(0, 0.15, 0.15); m.rotation.set(0, Math.PI / 2, 0); }
      if (k === 'XZ') { m.position.set(0.15, 0, 0.15); m.rotation.set(-Math.PI / 2, 0, 0); }
      m.userData.axis = k;
    }
    g.add(sq); pick.add(hit);
  }
  return { g, pick };
}

function ring(radius, segments, axis) {
  const pts = [];
  for (let i = 0; i <= segments; i++) {
    const a = (i / segments) * Math.PI * 2, c = Math.cos(a) * radius, s = Math.sin(a) * radius;
    pts.push(axis === 'X' ? [0, c, s] : axis === 'Y' ? [c, 0, s] : [c, s, 0]);
  }
  const geo = new BufferGeometry();
  geo.setAttribute('position', new Float32BufferAttribute(pts.flat(), 3));
  return geo;
}

function buildRotate() {
  const g = new Group(), pick = new Group();
  for (const k of ['X', 'Y', 'Z']) {
    const line = new Line(ring(0.5, 64, k), lineMaterial(COLOURS[k]));
    line.userData.axis = k;
    g.add(line);
    // a flat band around the ring for picking
    const band = new Mesh(new CylinderGeometry(0.5, 0.5, 0.12, 32, 1, true), handleMaterial(0xffffff, 0));
    if (k === 'X') band.rotation.set(0, 0, Math.PI / 2);
    if (k === 'Z') band.rotation.set(Math.PI / 2, 0, 0);
    band.userData.axis = k;
    pick.add(band);
  }
  return { g, pick };
}

export class TransformControls extends EventDispatcher {
  constructor(camera, domElement) {
    super();
    this.camera = camera;
    this.domElement = domElement;
    this.object = undefined;
    this.enabled = true;
    this.mode = 'translate';
    this.space = 'world';
    this.size = 1;
    this.axis = null;
    this.dragging = false;
    this.showX = this.showY = this.showZ = true;
    this.translationSnap = null;
    this.rotationSnap = null;
    this.raycaster = new Raycaster();

    const helper = new Object3D();
    helper.userData.transformControls = this;
    this.parts = { translate: buildTranslate(), rotate: buildRotate() };
    for (const p of Object.values(this.parts)) { helper.add(p.g); p.pick.visible = false; helper.add(p.pick); }
    helper.traverse((o) => { o.renderOrder = 1e6; });
    const self = this;
    const baseUpdate = helper.updateMatrixWorld.bind(helper);
    helper.updateMatrixWorld = function (force) { self.layout(); baseUpdate(force); };
    this.helper = helper;

    this.onHover = (e) => { if (this.enabled && !this.dragging && this.object) this.hover(this.pointer(e)); };
    this.onDown = (e) => {
      if (!this.enabled || !this.object || e.button !== 0) return;
      const p = this.pointer(e);
      this.hover(p);
      if (!this.axis) return;
      this.beginDrag(p);
      domElement.setPointerCapture?.(e.pointerId);
    };
    this.onMove = (e) => { if (this.enabled && this.dragging) this.drag(this.pointer(e)); };
    this.onUp = (e) => {
      if (!this.dragging || e.button !== 0) return;
      domElement.releasePointerCapture?.(e.pointerId);
      this.dragging = false;
      this.dispatchEvent({ type: 'mouseUp', mode: this.mode });
      this.dispatchEvent({ type: 'dragging-changed', value: false });
    };
    domElement.addEventListener('pointerdown', this.onDown);
    domElement.addEventListener('pointermove', this.onHover);
    domElement.addEventListener('pointermove', this.onMove);
    domElement.addEventListener('pointerup', this.onUp);
    domElement.style.touchAction = 'none';
  }

  getHelper() { return this.helper; }
  attach(o) { this.object = o; this.helper.visible = true; return this; }
  detach() { this.object = undefined; this.axis = null; this.helper.visible = false; return this; }
  setMode(m) { this.mode = m; }
  setSpace(s) { this.space = s; }
  setSize(s) { this.size = s; }
  setTranslationSnap(s) { this.translationSnap = s; }
  setRotationSnap(s) { this.rotationSnap = s; }
  getMode() { return this.mode; }
  getRaycaster() { return this.raycaster; }

  pointer(e) {
    const r = this.domElement.getBoundingClientRect();
    return new Vector2(((e.clientX - r.left) / r.width) * 2 - 1, -((e.clientY - r.top) / r.height) * 2 + 1);
  }

  shown(axis) { return [...axis].every((c) => this[`show${c}`]); }

  // Put the gizmo on the object at a constant size on screen, showing the current mode's handles.
  layout() {
    const h = this.helper, o = this.object;
    if (!o) return;
    o.updateWorldMatrix(true, false);
    h.position.setFromMatrixPosition(o.matrixWorld);
    if (this.space === 'local') o.getWorldQuaternion(h.quaternion); else h.quaternion.set(0, 0, 0, 1);
    const cam = this.camera;
    const camPos = new Vector3().setFromMatrixPosition(cam.matrixWorld);
    const factor = (h.position.distanceTo(camPos) * Math.min((1.9 * Math.tan((Math.PI * cam.fov) / 360)) / (cam.zoom || 1), 7)) / 4;
    h.scale.setScalar(factor * this.size);
    for (const [mode, p] of Object.entries(this.parts)) {
      p.g.visible = mode === this.mode;
      p.g.traverse((m) => {
        const ax = m.userData.axis;
        if (!ax || !m.material) return;
        m.visible = this.shown(ax);
        const lit = this.axis === ax || (this.axis && ax.length === 1 && this.axis.includes(ax) && mode === 'translate');
        m.material.color.setHex(lit ? 0xffff00 : COLOURS[ax]);
      });
    }
  }

  hover(p) {
    this.helper.updateMatrixWorld(true);
    this.raycaster.setFromCamera(p, this.camera);
    const pick = this.parts[this.mode].pick;
    pick.visible = true;
    const hits = this.raycaster.intersectObject(pick, true).filter((h) => h.object.userData.axis && this.shown(h.object.userData.axis));
    pick.visible = false;
    this.axis = hits[0]?.object.userData.axis ?? null;
  }

  dragPlane() {
    const at = this.helper.position, axis = this.axis;
    const eye = new Vector3().setFromMatrixPosition(this.camera.matrixWorld).sub(at).normalize();
    let normal;
    if (this.mode === 'rotate') normal = AXES[axis].clone();
    else if (axis.length === 2) normal = AXES['XYZ'.replace(axis[0], '').replace(axis[1], '')].clone();
    else {
      // the plane through the axis that faces the camera best
      const a = AXES[axis];
      normal = eye.clone().sub(a.clone().multiplyScalar(eye.dot(a)));
      if (normal.lengthSq() < EPS) normal = AXES[axis === 'Y' ? 'X' : 'Y'].clone();
      normal.normalize();
    }
    if (this.space === 'local' && this.object) normal.applyQuaternion(this.helper.quaternion);
    return new Plane().setFromNormalAndCoplanarPoint(normal, at);
  }

  hit(p) {
    this.raycaster.setFromCamera(p, this.camera);
    return this.raycaster.ray.intersectPlane(this.plane, new Vector3());
  }

  beginDrag(p) {
    this.plane = this.dragPlane();
    const start = this.hit(p);
    if (!start) return;
    this.start = start;
    this.startPosition = this.object.position.clone();
    this.startQuaternion = this.object.quaternion.clone();
    this.startWorld = this.helper.position.clone();
    this.dragging = true;
    this.dispatchEvent({ type: 'dragging-changed', value: true });
    this.dispatchEvent({ type: 'mouseDown', mode: this.mode });
  }

  drag(p) {
    const now = this.hit(p);
    if (!now) return;
    const o = this.object, axis = this.axis;
    if (this.mode === 'translate') {
      const offset = now.clone().sub(this.start);
      const q = this.space === 'local' ? this.helper.quaternion : new Quaternion();
      // keep only the movement along the chosen axes
      const local = offset.clone().applyQuaternion(q.clone().invert());
      if (!axis.includes('X')) local.x = 0;
      if (!axis.includes('Y')) local.y = 0;
      if (!axis.includes('Z')) local.z = 0;
      local.applyQuaternion(q);
      // into the parent's space
      if (o.parent) {
        const toParent = new Quaternion();
        o.parent.updateWorldMatrix(true, false);
        o.parent.matrixWorld.decompose(new Vector3(), toParent, new Vector3());
        const s = new Vector3().setFromMatrixScale(o.parent.matrixWorld);
        local.applyQuaternion(toParent.invert()).divide(s);
      }
      o.position.copy(this.startPosition).add(local);
      const snap = this.translationSnap;
      if (snap) for (const c of 'XYZ') if (axis.includes(c)) { const k = c.toLowerCase(); o.position[k] = Math.round(o.position[k] / snap) * snap; }
    } else {
      const centre = this.startWorld, n = this.plane.normal;
      const a = this.start.clone().sub(centre), b = now.clone().sub(centre);
      let angle = Math.atan2(a.clone().cross(b).dot(n), a.dot(b));
      if (this.rotationSnap) angle = Math.round(angle / this.rotationSnap) * this.rotationSnap;
      const turn = new Quaternion().setFromAxisAngle(n, angle);
      if (this.space === 'local') o.quaternion.copy(this.startQuaternion).multiply(new Quaternion().setFromAxisAngle(AXES[axis], angle));
      else o.quaternion.copy(turn).multiply(this.startQuaternion);
    }
    this.dispatchEvent({ type: 'change' });
    this.dispatchEvent({ type: 'objectChange' });
  }

  reset() {
    if (!this.dragging || !this.object) return;
    this.object.position.copy(this.startPosition);
    this.object.quaternion.copy(this.startQuaternion);
    this.dispatchEvent({ type: 'change' });
    this.dispatchEvent({ type: 'objectChange' });
  }

  dispose() {
    const d = this.domElement;
    d.removeEventListener('pointerdown', this.onDown);
    d.removeEventListener('pointermove', this.onHover);
    d.removeEventListener('pointermove', this.onMove);
    d.removeEventListener('pointerup', this.onUp);
    this.helper.traverse((o) => { o.geometry?.dispose?.(); o.material?.dispose?.(); });
  }
}
