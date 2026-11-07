// A WebGL2 state cache for the renderer's context: GL calls whose effect is already in place are not sent.
// It is installed on the context object itself (its methods are replaced by caching ones), so every user of the
// context - the renderer's passes, skinned batches, effect batches - goes through it and the cache always knows the
// real state. Cached: the current program; each uniform's value (per program, while that program is current); the
// vertex array binding and, per vertex array, its attribute arrays (enable, pointer, divisor) and element buffer; the
// ARRAY_BUFFER binding; the active texture unit and each unit's TEXTURE_2D; capabilities (enable / disable), depth mask
// and func, cull face, front face, blend functions and the viewport. Everything else goes straight to GL.
//   gl.__glcache = { real: the context's own methods, looked up at each call (wrap these to count the calls that reach GL), enabled (set false
//   and every call goes through; either way the cache starts afresh), reset() (forget all: after state was changed
//   other than through this context object) }
// getUniformLocation hands out ONE location object per program and uniform (`a` and `a[0]` are the same), which is
// what a value is cached on; an array element's location (`a[3]`) is not cached and voids its array's value.
// Why: per draw the renderer sets ~30 uniforms and a VAO's attributes, most as the draw before (MEASURED 2026-10-12, a
// 200-NPC spell scene: 48,000 uniform and 26,000 attribute calls a frame; docs/game-parity.md 'Renderer performance').

const UNIFORM_SCALAR = ['uniform1i', 'uniform1f', 'uniform1ui'];
const UNIFORM_MULTI = { uniform2f: 2, uniform3f: 3, uniform4f: 4, uniform2i: 2, uniform3i: 3, uniform4i: 4, uniform2ui: 2, uniform3ui: 3, uniform4ui: 4 };
const UNIFORM_VECTOR = ['uniform1fv', 'uniform2fv', 'uniform3fv', 'uniform4fv', 'uniform1iv', 'uniform2iv', 'uniform3iv', 'uniform4iv', 'uniform1uiv', 'uniform2uiv', 'uniform3uiv', 'uniform4uiv'];
const UNIFORM_MATRIX = ['uniformMatrix2fv', 'uniformMatrix3fv', 'uniformMatrix4fv', 'uniformMatrix2x3fv', 'uniformMatrix2x4fv', 'uniformMatrix3x2fv', 'uniformMatrix3x4fv', 'uniformMatrix4x2fv', 'uniformMatrix4x3fv'];
const OTHERS = ['getUniformLocation', 'linkProgram', 'useProgram', 'bindVertexArray', 'deleteVertexArray', 'enableVertexAttribArray',
  'disableVertexAttribArray', 'vertexAttribPointer', 'vertexAttribIPointer', 'vertexAttribDivisor', 'bindBuffer', 'deleteBuffer', 'activeTexture',
  'bindTexture', 'deleteTexture', 'enable', 'disable', 'depthMask', 'depthFunc', 'cullFace', 'frontFace', 'blendFunc', 'blendFuncSeparate', 'viewport'];

export function installGlStateCache(gl) {
  if (gl.__glcache) return gl.__glcache;
  const proto = Object.getPrototypeOf(gl);
  const real = {};
  for (const n of [...UNIFORM_SCALAR, ...Object.keys(UNIFORM_MULTI), ...UNIFORM_VECTOR, ...UNIFORM_MATRIX, ...OTHERS]) if (typeof proto[n] === 'function') real[n] = proto[n];
  const C = { real, reset: null };
  let on = true;
  Object.defineProperty(C, 'enabled', { get: () => on, set: (v) => { on = !!v; C.reset(); }, enumerable: true });

  // ---- state (undefined = not known: never skipped) ----
  let epoch = 0, program, vao, arrayBuffer, unit, tex2d, caps, depthMask, depthFunc, cullFace, frontFace, blend, viewport, vaoDefault;
  const newVaoState = () => ({ epoch, en: [], ptr: [], div: [], elem: undefined });
  C.reset = () => {
    epoch++; // every uniform value and vertex array state cached so far is void
    program = undefined; vao = undefined; arrayBuffer = undefined; unit = undefined; tex2d = [];
    caps = new Map(); depthMask = undefined; depthFunc = undefined; cullFace = undefined; frontFace = undefined;
    blend = [undefined, undefined, undefined, undefined]; viewport = [undefined, undefined, undefined, undefined];
    vaoDefault = newVaoState();
  };
  C.reset();
  // the bound vertex array's state; when the binding is not known, a scratch state that remembers nothing
  const vs = () => {
    if (vao === undefined) return newVaoState();
    if (vao === null) return vaoDefault;
    let s = vao.__gls;
    if (!s || s.epoch !== epoch) vao.__gls = s = newVaoState();
    return s;
  };

  // ---- programs and locations ----
  gl.getUniformLocation = function (p, name) {
    if (!p) return real.getUniformLocation.call(gl, p, name);
    const m = /^(.*)\[(\d+)\]$/.exec(name);
    const key = m && m[2] === '0' ? m[1] : name;
    const map = (p.__glLocs ??= new Map());
    if (map.has(key)) return map.get(key);
    const l = real.getUniformLocation.call(gl, p, name);
    if (l) {
      l.__p = p;
      l.__e = -1;
      if (m && m[2] !== '0') { l.__nocache = true; l.__base = gl.getUniformLocation(p, m[1]); }
    }
    map.set(key, l);
    return l;
  };
  gl.linkProgram = function (p) {
    // a (re)link resets the program's uniforms and voids its locations
    if (p) p.__glLocs = new Map();
    if (p === program) program = undefined;
    return real.linkProgram.call(gl, p);
  };
  gl.useProgram = function (p) {
    if (on && p === program) return;
    program = p;
    real.useProgram.call(gl, p);
  };

  // ---- uniforms ----
  // A value is cached on its location only while the location's program is the current one: with another program a
  // uniform call is a GL error that sets nothing.
  const cacheable = (l) => on && l.__p === program && program !== undefined && !l.__nocache;
  const forget = (l) => { l.__e = -1; if (l.__base) l.__base.__e = -1; };
  // The last value sent to a location while the cache is on (a number, [x, y, z, w] or the vector / matrix data as a
  // Float64Array), or undefined when it is not known (never sent, sent with the cache off, or voided).
  C.value = (l) => (on && l && l.__e === epoch ? (l.__k === 2 ? l.__c : l.__k === 1 ? l.__a : l.__v) : undefined);
  for (const n of UNIFORM_SCALAR) {
    if (!real[n]) continue;
    gl[n] = function (l, v) {
      if (l == null) return real[n].call(gl, l, v);
      if (cacheable(l)) { if (l.__e === epoch && l.__k === 0 && l.__v === v) return; l.__e = epoch; l.__v = v; l.__k = 0; } else forget(l);
      real[n].call(gl, l, v);
    };
  }
  for (const [n, k] of Object.entries(UNIFORM_MULTI)) {
    if (!real[n]) continue;
    gl[n] = function (l, x, y, z, w) {
      if (l == null) return real[n].call(gl, l, x, y, z, w);
      if (cacheable(l)) {
        const a = l.__a;
        if (a && l.__e === epoch && l.__k === 1 && a[0] === x && a[1] === y && a[2] === z && a[3] === w) return;
        if (a) { a[0] = x; a[1] = y; a[2] = z; a[3] = w; } else l.__a = [x, y, z, w];
        l.__e = epoch; l.__k = 1;
      } else forget(l);
      if (k === 2) real[n].call(gl, l, x, y); else if (k === 3) real[n].call(gl, l, x, y, z); else real[n].call(gl, l, x, y, z, w);
    };
  }
  // vectors and matrices: element by element against a copy of the last data sent
  const same = (l, d) => {
    const c = l.__c;
    if (l.__e !== epoch || l.__k !== 2 || !c || c.length !== d.length) return false;
    for (let i = 0; i < c.length; i++) if (c[i] !== d[i]) return false;
    return true;
  };
  const keep = (l, d) => {
    let c = l.__c;
    if (!c || c.length !== d.length) l.__c = c = new Float64Array(d.length);
    for (let i = 0; i < d.length; i++) c[i] = d[i];
    l.__e = epoch; l.__k = 2;
  };
  for (const n of UNIFORM_VECTOR) {
    if (!real[n]) continue;
    gl[n] = function (l, d, off, len) {
      if (l == null) return real[n].apply(gl, arguments);
      if (arguments.length === 2 && cacheable(l) && d && d.length !== undefined) { if (same(l, d)) return; keep(l, d); } else forget(l);
      real[n].apply(gl, arguments);
    };
  }
  for (const n of UNIFORM_MATRIX) {
    if (!real[n]) continue;
    gl[n] = function (l, t, d, off, len) {
      if (l == null) return real[n].apply(gl, arguments);
      if (arguments.length === 3 && !t && cacheable(l) && d && d.length !== undefined) { if (same(l, d)) return; keep(l, d); } else forget(l);
      real[n].apply(gl, arguments);
    };
  }

  // ---- vertex arrays and buffers ----
  gl.bindVertexArray = function (v) {
    if (on && v === vao) return;
    vao = v;
    real.bindVertexArray.call(gl, v);
  };
  gl.deleteVertexArray = function (v) {
    if (v && v === vao) vao = null; // deleting the bound vertex array binds the default one
    return real.deleteVertexArray.call(gl, v);
  };
  gl.enableVertexAttribArray = function (i) {
    const s = vs();
    if (on && s.en[i] === true) return;
    s.en[i] = true;
    real.enableVertexAttribArray.call(gl, i);
  };
  gl.disableVertexAttribArray = function (i) {
    const s = vs();
    if (on && s.en[i] === false) return;
    s.en[i] = false;
    real.disableVertexAttribArray.call(gl, i);
  };
  // vertexAttribPointer(i, size, type, normalized, stride, offset) / vertexAttribIPointer(i, size, type, stride, offset):
  // the pointer takes the ARRAY_BUFFER bound at the time
  const pointer = (integer) => function (i, size, type, a, b, c) {
    const s = vs(), p = s.ptr[i];
    if (on && p && arrayBuffer !== undefined && p.buf === arrayBuffer && p.integer === integer && p.size === size && p.type === type && p.a === a && p.b === b && p.c === c) return;
    if (p) { p.buf = arrayBuffer; p.integer = integer; p.size = size; p.type = type; p.a = a; p.b = b; p.c = c; }
    else s.ptr[i] = { buf: arrayBuffer, integer, size, type, a, b, c };
    if (integer) real.vertexAttribIPointer.call(gl, i, size, type, a, b);
    else real.vertexAttribPointer.call(gl, i, size, type, a, b, c);
  };
  gl.vertexAttribPointer = pointer(false);
  if (real.vertexAttribIPointer) gl.vertexAttribIPointer = pointer(true);
  gl.vertexAttribDivisor = function (i, d) {
    const s = vs();
    if (on && s.div[i] === d) return;
    s.div[i] = d;
    real.vertexAttribDivisor.call(gl, i, d);
  };
  gl.bindBuffer = function (target, b) {
    if (target === gl.ARRAY_BUFFER) {
      if (on && b === arrayBuffer) return;
      arrayBuffer = b;
    } else if (target === gl.ELEMENT_ARRAY_BUFFER) {
      const s = vs(); // the element buffer belongs to the bound vertex array
      if (on && s.elem === b) return;
      s.elem = b;
    }
    real.bindBuffer.call(gl, target, b);
  };
  gl.deleteBuffer = function (b) {
    if (b) {
      if (b === arrayBuffer) arrayBuffer = null;
      const s = vs();
      if (s.elem === b) s.elem = null;
      for (const p of s.ptr) if (p && p.buf === b) p.buf = undefined;
    }
    return real.deleteBuffer.call(gl, b);
  };

  // ---- textures ----
  gl.activeTexture = function (u) {
    if (on && u === unit) return;
    unit = u;
    real.activeTexture.call(gl, u);
  };
  gl.bindTexture = function (target, t) {
    if (target === gl.TEXTURE_2D && unit !== undefined) {
      const k = unit - gl.TEXTURE0;
      if (on && tex2d[k] === t) return;
      tex2d[k] = t;
    }
    real.bindTexture.call(gl, target, t);
  };
  gl.deleteTexture = function (t) {
    if (t) for (let k = 0; k < tex2d.length; k++) if (tex2d[k] === t) tex2d[k] = null;
    return real.deleteTexture.call(gl, t);
  };

  // ---- fixed-function state ----
  gl.enable = function (cap) {
    if (on && caps.get(cap) === true) return;
    caps.set(cap, true);
    real.enable.call(gl, cap);
  };
  gl.disable = function (cap) {
    if (on && caps.get(cap) === false) return;
    caps.set(cap, false);
    real.disable.call(gl, cap);
  };
  gl.depthMask = function (m) {
    m = !!m;
    if (on && m === depthMask) return;
    depthMask = m;
    real.depthMask.call(gl, m);
  };
  gl.depthFunc = function (f) {
    if (on && f === depthFunc) return;
    depthFunc = f;
    real.depthFunc.call(gl, f);
  };
  gl.cullFace = function (f) {
    if (on && f === cullFace) return;
    cullFace = f;
    real.cullFace.call(gl, f);
  };
  gl.frontFace = function (f) {
    if (on && f === frontFace) return;
    frontFace = f;
    real.frontFace.call(gl, f);
  };
  gl.blendFuncSeparate = function (a, b, c, d) {
    if (on && blend[0] === a && blend[1] === b && blend[2] === c && blend[3] === d) return;
    blend[0] = a; blend[1] = b; blend[2] = c; blend[3] = d;
    real.blendFuncSeparate.call(gl, a, b, c, d);
  };
  gl.blendFunc = function (a, b) {
    if (on && blend[0] === a && blend[1] === b && blend[2] === a && blend[3] === b) return;
    blend[0] = a; blend[1] = b; blend[2] = a; blend[3] = b;
    real.blendFunc.call(gl, a, b);
  };
  gl.viewport = function (x, y, w, h) {
    const v = viewport;
    if (on && v[0] === x && v[1] === y && v[2] === w && v[3] === h) return;
    v[0] = x; v[1] = y; v[2] = w; v[3] = h;
    real.viewport.call(gl, x, y, w, h);
  };

  // a lost or restored context has none of the old state
  gl.canvas?.addEventListener?.('webglcontextlost', () => C.reset());
  gl.canvas?.addEventListener?.('webglcontextrestored', () => C.reset());
  gl.__glcache = C;
  return C;
}
