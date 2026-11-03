import assert from "node:assert/strict";
import { mkdir, mkdtemp, readFile, writeFile } from "node:fs/promises";
import os from "node:os";
import path from "node:path";
import test from "node:test";
import { patchCustomUiRegions } from "./regions-dat-patcher.ts";

const realmwarFiles = [
  "realmwar_alb.xml",
  "realmwar_hib.xml",
  "realmwar_mid.xml",
] as const;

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
  const atlantisUi = path.join(root, "ui", "atlantis");
  const regionsPath = path.join(
    root,
    "ui",
    "custom",
    "AnyUI",
    "Maps",
    "regions.DAT",
  );
  await mkdir(path.dirname(regionsPath), { recursive: true });
  await mkdir(atlantisUi, { recursive: true });
  await writeFile(regionsPath, Buffer.from(sampleRegions, "latin1"));
  for (const fileName of realmwarFiles)
    await writeFile(path.join(atlantisUi, fileName), `Atlantis ${fileName}`);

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
  for (const fileName of realmwarFiles)
    assert.equal(
      await readFile(path.join(root, "ui", "custom", fileName), "utf8"),
      `Atlantis ${fileName}`,
    );
});

test("does nothing when no custom UI directory exists", async () => {
  const root = await mkdtemp(path.join(os.tmpdir(), "bt-regions-empty-"));
  assert.deepEqual(await patchCustomUiRegions(root), {
    scanned: [],
    changed: [],
  });
});

test("patches BYSAN UI regions and synchronizes realm-war files from Atlantis", async () => {
  const root = await mkdtemp(path.join(os.tmpdir(), "bt-bysan-patch-"));
  const customUi = path.join(root, "ui", "custom");
  const atlantisUi = path.join(root, "ui", "atlantis");
  const regions = path.join(customUi, "Maps", "regions.dat");
  await mkdir(path.dirname(regions), { recursive: true });
  await mkdir(atlantisUi, { recursive: true });
  await writeFile(path.join(customUi, "bysanUI.exe"), "BYSAN");
  await writeFile(
    regions,
    "[region001]\r\nzone_count=1\r\nzone0_number=1\r\n[region239]\r\nzone_count=1\r\nzone0_number=239\r\n",
  );
  for (const fileName of realmwarFiles)
    await writeFile(path.join(atlantisUi, fileName), `Atlantis ${fileName}`);

  const first = await patchCustomUiRegions(root);
  assert.deepEqual(first.scanned, [regions]);
  assert.deepEqual(first.changed, [regions]);
  assert.match(await readFile(regions, "utf8"), /\[region239\]/);
  assert.match(await readFile(regions, "utf8"), /\[region246\]/);
  assert.match(await readFile(regions, "utf8"), /\[region248\]/);
  assert.match(await readFile(regions, "utf8"), /\[region276\]/);
  assert.match(await readFile(regions, "utf8"), /\[region277\]/);
  for (const fileName of realmwarFiles)
    assert.equal(
      await readFile(path.join(customUi, fileName), "utf8"),
      `Atlantis ${fileName}`,
    );

  const second = await patchCustomUiRegions(root);
  assert.deepEqual(second, { scanned: [regions], changed: [] });
});

test("patches Bobs UI regions and installs bundled realm-war files", async () => {
  const root = await mkdtemp(path.join(os.tmpdir(), "bt-bobs-patch-"));
  const bundle = path.join(root, "realmwar-bundle");
  const customUi = path.join(root, "ui", "custom");
  const regions = path.join(customUi, "Maps", "regions.dat");
  await mkdir(path.join(customUi, "Options", "- Bobs UI -"), {
    recursive: true,
  });
  await mkdir(bundle, { recursive: true });
  await mkdir(path.dirname(regions), { recursive: true });
  await writeFile(regions, "[region246]\r\n");
  for (const fileName of realmwarFiles)
    await writeFile(path.join(bundle, fileName), `Bundled ${fileName}`);

  const result = await patchCustomUiRegions(root, undefined, {
    realmwarXmlDirectory: bundle,
  });
  assert.deepEqual(result.scanned, [regions]);
  assert.deepEqual(result.changed, [regions]);
  for (const fileName of realmwarFiles)
    assert.equal(
      await readFile(path.join(customUi, fileName), "utf8"),
      `Bundled ${fileName}`,
    );
  assert.match(await readFile(regions, "utf8"), /\[region277\]/);
});
