// The engine's texture decoders: DDS (DXT1/3/5 blocks passed through for the GPU, or 24/32-bit pixels
// expanded to RGBA) and TGA (all of truecolour, greyscale and palette, plain or run-length, any origin,
// returned as RGBA rows top row first). Same results as three.js's DDSLoader and TGALoader.
import { RGBAFormat, RGB_S3TC_DXT1_Format, RGBA_S3TC_DXT3_Format, RGBA_S3TC_DXT5_Format } from './scene.js';

const fourCC = (s) => s.charCodeAt(0) | (s.charCodeAt(1) << 8) | (s.charCodeAt(2) << 16) | (s.charCodeAt(3) << 24);
const DXT1 = fourCC('DXT1'), DXT3 = fourCC('DXT3'), DXT5 = fourCC('DXT5');

export function parseDDS(buffer, loadMipmaps = true) {
  const dds = { mipmaps: [], width: 0, height: 0, format: null, mipmapCount: 1 };
  const h = new Int32Array(buffer, 0, 31);
  if (h[0] !== 0x20534444) throw new Error('not a DDS file');
  let blockBytes = 0, pixelBytes = 0;
  const cc = h[21];
  if (cc === DXT1) { blockBytes = 8; dds.format = RGB_S3TC_DXT1_Format; }
  else if (cc === DXT3) { blockBytes = 16; dds.format = RGBA_S3TC_DXT3_Format; }
  else if (cc === DXT5) { blockBytes = 16; dds.format = RGBA_S3TC_DXT5_Format; }
  else if (h[22] === 32 && h[23] & 0xff0000 && h[24] & 0xff00 && h[25] & 0xff && h[26] & 0xff000000) { pixelBytes = 4; dds.format = RGBAFormat; }
  else if (h[22] === 24 && h[23] & 0xff0000 && h[24] & 0xff00 && h[25] & 0xff) { pixelBytes = 3; dds.format = RGBAFormat; }
  else throw new Error(`unsupported DDS format ${String.fromCharCode(cc & 255, (cc >> 8) & 255, (cc >> 16) & 255, (cc >>> 24) & 255)}`);
  if (h[2] & 0x20000 && loadMipmaps) dds.mipmapCount = Math.max(1, h[7]);
  dds.width = h[4];
  dds.height = h[3];
  let offset = h[1] + 4, w = dds.width, ht = dds.height;
  for (let i = 0; i < dds.mipmapCount; i++) {
    let data, length;
    if (pixelBytes) {
      // BGR(A) to RGBA
      length = w * ht * pixelBytes;
      const src = new Uint8Array(buffer, offset, length);
      data = new Uint8Array(w * ht * 4);
      for (let s = 0, d = 0; d < data.length; s += pixelBytes, d += 4) {
        data[d] = src[s + 2]; data[d + 1] = src[s + 1]; data[d + 2] = src[s]; data[d + 3] = pixelBytes === 4 ? src[s + 3] : 255;
      }
    } else {
      length = (Math.max(4, w) / 4) * (Math.max(4, ht) / 4) * blockBytes;
      data = new Uint8Array(buffer, offset, length);
    }
    dds.mipmaps.push({ data, width: w, height: ht });
    offset += length;
    w = Math.max(w >> 1, 1);
    ht = Math.max(ht >> 1, 1);
  }
  return dds;
}

export function parseTGA(buffer) {
  const b = new Uint8Array(buffer);
  if (b.length < 18) throw new Error('TGA too short');
  const type = b[2], width = b[12] | (b[13] << 8), height = b[14] | (b[15] << 8), bits = b[16], flags = b[17];
  const mapLength = b[5] | (b[6] << 8), mapBits = b[7];
  const rle = type === 9 || type === 10 || type === 11, palette = type === 1 || type === 9, grey = type === 3 || type === 11;
  if (![1, 2, 3, 9, 10, 11].includes(type)) throw new Error(`unsupported TGA type ${type}`);
  if (width <= 0 || height <= 0 || ![8, 16, 24, 32].includes(bits)) throw new Error('bad TGA header');
  let offset = 18 + b[0];
  let map = null;
  if (palette) {
    if (mapBits !== 24 || mapLength > 256) throw new Error('unsupported TGA palette');
    map = b.subarray(offset, (offset += mapLength * 3));
  }
  const px = bits >> 3, total = width * height * px;
  let src;
  if (rle) {
    src = new Uint8Array(total);
    let at = 0;
    while (at < total) {
      const c = b[offset++], count = (c & 0x7f) + 1;
      if (c & 0x80) {
        const run = b.subarray(offset, offset + px);
        offset += px;
        for (let i = 0; i < count; i++) src.set(run, at + i * px);
        at += px * count;
      } else {
        const n = count * px;
        src.set(b.subarray(offset, offset + n), at);
        offset += n;
        at += n;
      }
    }
  } else src = b.subarray(offset, offset + total);

  // origin: bit 4 right-to-left, bit 5 top-to-bottom
  const origin = (flags & 0x30) >> 4;
  const right = origin === 1 || origin === 3, top = origin === 2 || origin === 3;
  const out = new Uint8Array(width * height * 4);
  let i = 0;
  for (let row = 0; row < height; row++) {
    const y = top ? row : height - 1 - row;
    for (let col = 0; col < width; col++, i += px) {
      const x = right ? width - 1 - col : col, o = (x + width * y) * 4;
      if (palette) { const c = src[i] * 3; out[o] = map[c + 2]; out[o + 1] = map[c + 1]; out[o + 2] = map[c]; out[o + 3] = 255; }
      else if (grey) { out[o] = out[o + 1] = out[o + 2] = src[i]; out[o + 3] = px === 2 ? src[i + 1] : 255; }
      else if (px === 2) {
        const c = src[i] | (src[i + 1] << 8);
        out[o] = (c & 0x7c00) >> 7; out[o + 1] = (c & 0x03e0) >> 2; out[o + 2] = (c & 0x001f) << 3; out[o + 3] = c & 0x8000 ? 0 : 255;
      } else { out[o] = src[i + 2]; out[o + 1] = src[i + 1]; out[o + 2] = src[i]; out[o + 3] = px === 4 ? src[i + 3] : 255; }
    }
  }
  return { data: out, width, height, flipY: true, generateMipmaps: true };
}
