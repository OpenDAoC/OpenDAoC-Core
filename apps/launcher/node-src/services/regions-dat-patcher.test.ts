import assert from "node:assert/strict";
import { mkdir, mkdtemp, readFile, writeFile } from "node:fs/promises";
import os from "node:os";
import path from "node:path";
import test from "node:test";
import { patchCustomUiRegions } from "./regions-dat-patcher.ts";

const sampleRegions = [
  "; custom UI can call this anything\r\n",
  "[REGION001]\r\n",
  "zone_count=1\r\n",
  "zone0_number=0\r\n",
  "zone0_desc=not a realm name\r\n",
  "\r\n",
  "; arbitrary battleground label\r\n",
  "[region239]\r\n",
  "zone_count=1\r\n",
  "zone0_number=239\r\n",
  "zone0_desc=untrusted description\r\n",
  "\r\n",
  "[region100]\r\n",
  "zone_count=1\r\n",
  "zone0_number=100\r\n",
  "zone0_desc=another arbitrary description\r\n",
  "\r\n",
  "; another arbitrary label\r\n",
  "[region240]\r\n",
  "zone_count=1\r\n",
  "zone0_number=240\r\n",
  "zone0_desc=untrusted description\r\n",
  "\r\n",
  "[region200]\r\n",
  "zone_count=1\r\n",
  "zone0_number=200\r\n",
  "zone0_desc=third arbitrary description\r\n",
  "\r\n",
  "[region241]\r\n",
  "zone_count=1\r\n",
  "zone0_number=241\r\n",
  "zone0_desc=untrusted description\r\n",
  "\r\n",
  "[region999]\r\n",
  "zone_count=1\r\n",
  "zone0_number=999\r\n",
].join("");

test("patches every nested custom UI regions.dat by numeric sections", async () => {
  const root = await mkdtemp(path.join(os.tmpdir(), "bt-regions-patch-"));
  const regionsPath = path.join(
    root,
    "ui",
    "custom",
    "AnyUI",
    "Maps",
    "regions.DAT",
  );
  await mkdir(path.dirname(regionsPath), { recursive: true });
  await writeFile(regionsPath, Buffer.from(sampleRegions, "latin1"));

  const first = await patchCustomUiRegions(root);
  assert.deepEqual(first.scanned, [regionsPath]);
  assert.deepEqual(first.changed, [regionsPath]);

  const patched = await readFile(regionsPath, "latin1");
  assert.match(patched, /\[region239\]\r\nzone_count=1\r\nzone0_number=0/);
  assert.match(patched, /\[region240\]\r\nzone_count=1\r\nzone0_number=100/);
  assert.match(patched, /\[region241\]\r\nzone_count=1\r\nzone0_number=200/);
  assert.match(
    patched,
    /;\[region239\]\r\n;zone_count=1\r\n;zone0_number=239\r\n;zone0_desc=untrusted description/,
  );
  assert.match(
    patched,
    /;\[region240\]\r\n;zone_count=1\r\n;zone0_number=240\r\n;zone0_desc=untrusted description/,
  );
  assert.match(
    patched,
    /;\[region241\]\r\n;zone_count=1\r\n;zone0_number=241\r\n;zone0_desc=untrusted description/,
  );
  assert.match(patched, /\[region999\]\r\nzone_count=1\r\nzone0_number=999/);

  const second = await patchCustomUiRegions(root);
  assert.deepEqual(second.scanned, [regionsPath]);
  assert.deepEqual(second.changed, []);
  assert.equal(await readFile(regionsPath, "latin1"), patched);
});

test("does nothing when no custom UI directory exists", async () => {
  const root = await mkdtemp(path.join(os.tmpdir(), "bt-regions-empty-"));
  assert.deepEqual(await patchCustomUiRegions(root), {
    scanned: [],
    changed: [],
  });
});
