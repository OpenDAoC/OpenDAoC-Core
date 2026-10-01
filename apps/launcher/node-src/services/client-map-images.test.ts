import assert from "node:assert/strict";
import { test } from "node:test";
import { mkdtemp, mkdir, writeFile, rm } from "node:fs/promises";
import os from "node:os";
import path from "node:path";
import { ClientMapImages, decodeMapDds } from "./client-map-images.ts";

function fixture(format = "DXT1") {
  const data = Buffer.alloc(format === "DXT1" ? 136 : 144);
  data.write("DDS ");
  data.writeUInt32LE(124, 4);
  data.writeUInt32LE(4, 12);
  data.writeUInt32LE(4, 16);
  data.write(format, 84);
  const offset = data.length - 8;
  data.writeUInt16LE(0xf800, offset); // Red
  data.writeUInt16LE(0x001f, offset + 2); // Blue
  data.writeUInt32LE(0xe4e4e4e4, offset + 4); // Palette 0, 1, 2, 3 in each row.
  return data;
}

for (const format of ["DXT1", "DXT3", "DXT5"]) {
  test(`${format} maps preserve dimensions, orientation and color palette`, () => {
    const bmp = decodeMapDds(fixture(format));
    assert.equal(bmp.toString("ascii", 0, 2), "BM");
    assert.equal(bmp.readInt32LE(18), 4);
    assert.equal(bmp.readInt32LE(22), -4);
    assert.deepEqual(
      [...bmp.subarray(54, 66)],
      [0, 0, 255, 255, 0, 0, 85, 0, 170, 170, 0, 85],
    );
  });
}

test("malformed, oversized and truncated maps are rejected", () => {
  assert.throws(() => decodeMapDds(Buffer.alloc(128)));
  assert.throws(() => decodeMapDds(fixture().subarray(0, 130)));
  const oversized = fixture();
  oversized.writeUInt32LE(65535, 12);
  assert.throws(() => decodeMapDds(oversized));
  assert.throws(() => decodeMapDds(fixture("DX10")));
});

test("reads only zone maps from the selected client and refreshes changed files", async () => {
  const gamePath = await mkdtemp(path.join(os.tmpdir(), "bt-client-maps-"));
  try {
    await mkdir(path.join(gamePath, "ui", "maps"), { recursive: true });
    const file = path.join(gamePath, "ui", "maps", "z007.dds");
    await writeFile(file, fixture());
    const maps = new ClientMapImages();
    const first = await maps.load(gamePath, 7);
    assert.ok(first?.startsWith("data:image/bmp;base64,"));
    assert.equal(await maps.load(gamePath, 7), first);
    assert.equal(await maps.load(gamePath, 8), null);
    await writeFile(file, Buffer.alloc(1));
    assert.equal(await maps.load(gamePath, 7), null);
    await assert.rejects(maps.load(gamePath, -1));
    await assert.rejects(maps.load(gamePath, NaN));
  } finally {
    await rm(gamePath, { recursive: true, force: true });
  }
});
