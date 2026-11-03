import { readFile, stat } from "node:fs/promises";
import path from "node:path";

/** Decode the top mip of the client's DXT maps into a browser-readable BMP. */
export function decodeMapDds(data: Buffer): Buffer {
  if (
    data.length < 128 ||
    data.toString("ascii", 0, 4) !== "DDS " ||
    data.readUInt32LE(4) !== 124
  )
    throw new Error("Invalid DDS map");
  const height = data.readUInt32LE(12);
  const width = data.readUInt32LE(16);
  const format = data.toString("ascii", 84, 88);
  if (
    !width ||
    !height ||
    width > 4096 ||
    height > 4096 ||
    !["DXT1", "DXT3", "DXT5"].includes(format)
  )
    throw new Error("Unsupported DDS map format or dimensions");
  const blockSize = format === "DXT1" ? 8 : 16;
  const columns = Math.ceil(width / 4);
  const rows = Math.ceil(height / 4);
  if (data.length < 128 + columns * rows * blockSize)
    throw new Error("Truncated DDS map");
  const stride = Math.ceil((width * 3) / 4) * 4;
  const bmp = Buffer.alloc(54 + stride * height);
  bmp.write("BM");
  bmp.writeUInt32LE(bmp.length, 2);
  bmp.writeUInt32LE(54, 10);
  bmp.writeUInt32LE(40, 14);
  bmp.writeInt32LE(width, 18);
  bmp.writeInt32LE(-height, 22); // Top-down, matching the client map coordinates.
  bmp.writeUInt16LE(1, 26);
  bmp.writeUInt16LE(24, 28);
  bmp.writeUInt32LE(stride * height, 34);
  const rgb565 = (value: number) => [
    Math.round((((value >> 11) & 31) * 255) / 31),
    Math.round((((value >> 5) & 63) * 255) / 63),
    Math.round(((value & 31) * 255) / 31),
  ];
  for (let by = 0; by < rows; by++) {
    for (let bx = 0; bx < columns; bx++) {
      const offset = 128 + (by * columns + bx) * blockSize + (blockSize - 8);
      const c0 = data.readUInt16LE(offset);
      const c1 = data.readUInt16LE(offset + 2);
      const a = rgb565(c0);
      const b = rgb565(c1);
      const fourColors = c0 > c1 || format !== "DXT1";
      const colors = [
        a,
        b,
        a.map((v, i) =>
          fourColors
            ? Math.floor((2 * v + b[i]) / 3)
            : Math.floor((v + b[i]) / 2),
        ),
        a.map((v, i) => (fourColors ? Math.floor((v + 2 * b[i]) / 3) : 0)),
      ];
      const indices = data.readUInt32LE(offset + 4);
      for (let py = 0; py < 4; py++) {
        for (let px = 0; px < 4; px++) {
          const x = bx * 4 + px;
          const y = by * 4 + py;
          if (x >= width || y >= height) continue;
          const color = colors[(indices >>> (2 * (py * 4 + px))) & 3];
          const target = 54 + y * stride + x * 3;
          bmp[target] = color[2];
          bmp[target + 1] = color[1];
          bmp[target + 2] = color[0];
        }
      }
    }
  }
  return bmp;
}

export class ClientMapImages {
  private readonly cache = new Map<string, { stamp: string; image: string }>();
  private cacheBytes = 0;

  private evict(file: string): void {
    const cached = this.cache.get(file);
    if (cached) this.cacheBytes -= cached.image.length * 2;
    this.cache.delete(file);
  }

  async load(gamePath: string, zoneId: number): Promise<string | null> {
    if (!Number.isInteger(zoneId) || zoneId < 0 || zoneId > 65535)
      throw new Error("Invalid map zone ID");
    if (!gamePath) return null;
    const file = path.join(
      gamePath,
      "ui",
      "maps",
      `z${String(zoneId).padStart(3, "0")}.dds`,
    );
    try {
      const info = await stat(file);
      if (info.size > 32 * 1024 * 1024) return null;
      const stamp = `${info.mtimeMs}:${info.size}`;
      const cached = this.cache.get(file);
      if (cached?.stamp === stamp) return cached.image;
      this.evict(file);
      const image = `data:image/bmp;base64,${decodeMapDds(await readFile(file)).toString("base64")}`;
      // Bound memory even when browsing a large realm overview.
      const bytes = image.length * 2;
      const budget = 32 * 1024 * 1024;
      if (bytes <= budget) {
        while (this.cache.size >= 64 || this.cacheBytes + bytes > budget)
          this.evict(this.cache.keys().next().value!);
        this.cache.set(file, { stamp, image });
        this.cacheBytes += bytes;
      }
      return image;
    } catch {
      this.evict(file);
      return null;
    }
  }
}
