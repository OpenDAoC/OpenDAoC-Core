// The edge list of D3DFILL_WIREFRAME: triangle (a, b, c) -> lines a-b, b-c, c-a (index = null: non-indexed triangles).
export function wireframeEdges(index, tris, out = new Uint32Array(tris * 6)) {
  for (let t = 0; t < tris; t++) {
    const a = index ? index[3 * t] : 3 * t, b = index ? index[3 * t + 1] : 3 * t + 1, c = index ? index[3 * t + 2] : 3 * t + 2;
    out.set([a, b, b, c, c, a], 6 * t);
  }
  return out;
}
