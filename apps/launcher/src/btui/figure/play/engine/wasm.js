// Loads the engine's WebAssembly core (built from wasm/engine/index.ts by `npm run build:wasm`) and
// gives JavaScript a small interface to it: buffers in its linear memory and the exported functions.
// Views of the memory are re-made after it grows (growing detaches the old ones).

let instance = null;
let loading = null;

// The core if it has loaded, else null (code that can run either way checks this each time).
export const engineCore = () => instance;

// `source`: the .wasm bytes or a URL. In the browser the bundled file is used.
export async function loadEngineWasm(source) {
  if (instance) return instance;
  loading ??= (async () => {
    let bytes = source;
    if (!bytes) {
      const b64 = (await import('./engine-bytes.js')).default;
      bytes = Uint8Array.from(atob(b64), (ch) => ch.charCodeAt(0));
    } else if (typeof bytes === 'string') bytes = await (await fetch(bytes)).arrayBuffer();
    const { instance: wasm } = await WebAssembly.instantiate(bytes, {
      env: { abort(msg, file, line, col) { throw new Error(`engine.wasm abort at ${line}:${col}`); } },
    });
    instance = new EngineCore(wasm.exports);
    return instance;
  })();
  return loading;
}

export class EngineCore {
  constructor(exports) {
    this.x = exports;
    this.memory = exports.memory;
  }

  // Views over the whole memory, made again only after it grew (its buffer is then a new one): a view a call made
  // one object per frame per caller for the garbage collector.
  views() {
    const b = this.memory.buffer;
    if (this.viewBuffer !== b) { this.viewBuffer = b; this.vf32 = new Float32Array(b); this.vu32 = new Uint32Array(b); this.vu8 = new Uint8Array(b); }
    return this;
  }
  get f32() { return this.views().vf32; }
  get u32() { return this.views().vu32; }
  get u8() { return this.views().vu8; }

  alloc(bytes) {
    // raw heap blocks: not garbage collected, freed with free()
    return this.x.alloc(bytes);
  }

  free(ptr) {
    if (ptr) this.x.free(ptr);
  }

  // A float buffer: { ptr, length, view() } where view() is a Float32Array over it (re-made after the memory grew).
  floats(length, from = null) {
    const ptr = this.alloc(length * 4);
    let at = null, v = null;
    const buf = { ptr, length, view: () => { const b = this.memory.buffer; if (b !== at) { at = b; v = new Float32Array(b, ptr, length); } return v; } };
    if (from) buf.view().set(from);
    return buf;
  }
}

// The layout skinBones reads: per bone a u32 count, then (u32 vertex, f32 weight) pairs.
export function packInfluences(core, bones, inverseTotal) {
  let words = 0;
  for (const b of bones) words += 1 + b.vertices.length * 2;
  const ptr = core.alloc(words * 4);
  const u = core.u32, f = core.f32;
  let i = ptr >> 2;
  for (const b of bones) {
    u[i++] = b.vertices.length;
    for (let k = 0; k < b.vertices.length; k++) {
      const v = b.vertices[k];
      u[i++] = v;
      f[i++] = b.weights[k] * inverseTotal[v];
    }
  }
  return ptr;
}
