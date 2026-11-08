// Embedded NIF textures: an internal NiSourceTexture's NiPixelData (nif.js keeps its format, masks, palette, mipmap
// levels and bytes) as a texture. Gamebryo's NiPixelFormat: 0 RGB, 1 RGBA (masked channels, 16-32 bits), 2 PAL,
// 3 PALALPHA (8-bit indices into the NiPalette's RGBA entries), 4-6 DXT1/3/5. Rows are stored top row first, as
// the DDS / TGA effect textures are taken (assets.js decodeTexture: flipY false, D3D-style UVs).
import * as THREE from '../engine/three.js';

const DXT = { 4: [THREE.RGBA_S3TC_DXT1_Format, 8], 5: [THREE.RGBA_S3TC_DXT3_Format, 16], 6: [THREE.RGBA_S3TC_DXT5_Format, 16] };

// a channel mask's shift and width (an 8-bit value from it: (v & mask) >> shift scaled to 0-255)
function channel(mask) {
  if (!mask) return null;
  let shift = 0;
  while (!((mask >>> shift) & 1)) shift++;
  let bits = 0;
  while ((mask >>> (shift + bits)) & 1) bits++;
  return { mask: mask >>> 0, shift, max: 2 ** bits - 1 };
}

// One mipmap level's texels as RGBA bytes, or null for a layout we do not read.
/** @param {any} px @param {{ width: number, height: number, offset: number }} level @param {Uint8Array | null} [palette] */
export function decodePixelLevel(px, level, palette = null) {
  const { width, height, offset } = level;
  const n = width * height, out = new Uint8Array(n * 4), src = px.pixels;
  const f = px.pixelFormat;
  if (f === 2 || f === 3) {
    if (!palette) return null;
    for (let i = 0; i < n; i++) {
      const c = src[offset + i] * 4;
      out[i * 4] = palette[c]; out[i * 4 + 1] = palette[c + 1]; out[i * 4 + 2] = palette[c + 2];
      out[i * 4 + 3] = f === 3 ? palette[c + 3] : 255;
    }
    return out;
  }
  if (f !== 0 && f !== 1) return null;
  const bytes = px.bytesPerPixel || (px.bitsPerPixel ?? 32) / 8;
  if (bytes < 2 || bytes > 4) return null;
  const masks = px.masks ?? (bytes === 4 ? [0xff, 0xff00, 0xff0000, 0xff000000] : [0xff, 0xff00, 0xff0000, 0]);
  const ch = masks.map(channel);
  for (let i = 0; i < n; i++) {
    const p = offset + i * bytes;
    let v = src[p] | (src[p + 1] << 8);
    if (bytes > 2) v |= src[p + 2] << 16;
    if (bytes > 3) v = (v | (src[p + 3] << 24)) >>> 0;
    for (let k = 0; k < 4; k++) {
      const c = ch[k];
      out[i * 4 + k] = c ? Math.round((((v & c.mask) >>> c.shift) * 255) / c.max) : 255;
    }
    if (f === 0) out[i * 4 + 3] = 255;
  }
  return out;
}

// The texture of an NiPixelData block (null when its layout is not one we read). block(ref): the NIF's block of a
// ref (its NiPalette), or an array of the blocks.
export function pixelDataTexture(px, block = []) {
  const blockOf = typeof block === 'function' ? block : (i) => block[i];
  if (!px?.pixels || !px.mipmaps?.length) return null;
  const dxt = DXT[px.pixelFormat];
  const levels = [];
  for (const lv of px.mipmaps) {
    if (!lv.width || !lv.height) break;
    if (dxt) {
      const size = Math.max(1, Math.ceil(lv.width / 4)) * Math.max(1, Math.ceil(lv.height / 4)) * dxt[1];
      if (lv.offset + size > px.pixels.length) break;
      levels.push({ data: px.pixels.subarray(lv.offset, lv.offset + size), width: lv.width, height: lv.height });
    } else {
      const palette = blockOf(px.palette)?.entries ?? null;
      const data = decodePixelLevel(px, lv, palette);
      if (!data) break;
      levels.push({ data, width: lv.width, height: lv.height });
    }
  }
  if (!levels.length) return null;
  // a full chain (down to 1x1) mipmaps; a partial one is taken as its top level alone
  const full = levels.length > 1 && levels[levels.length - 1].width === 1 && levels[levels.length - 1].height === 1;
  const used = full ? levels : levels.slice(0, 1);
  const tex = new THREE.CompressedTexture(used, used[0].width, used[0].height, dxt ? dxt[0] : THREE.RGBAFormat);
  tex.minFilter = full ? THREE.LinearMipmapLinearFilter : THREE.LinearFilter;
  tex.magFilter = THREE.LinearFilter;
  tex.flipY = false;
  tex.wrapS = tex.wrapT = THREE.RepeatWrapping;
  tex.colorSpace = THREE.SRGBColorSpace;
  tex.anisotropy = 4;
  tex.needsUpdate = true;
  return tex;
}

// An internal NiSourceTexture's texture, made once per source block (shared by the shapes using it; null when it has
// no readable pixels).
const made = new WeakMap();
export function embeddedTexture(source, block) {
  if (!source || source.external !== false) return null;
  if (!made.has(source)) {
    const blockOf = typeof block === 'function' ? block : (i) => block[i];
    made.set(source, pixelDataTexture(blockOf(source.pixelData), blockOf));
  }
  return made.get(source);
}
