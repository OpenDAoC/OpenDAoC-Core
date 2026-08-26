import assert from "node:assert/strict";
import { mkdir, mkdtemp, readFile, writeFile } from "node:fs/promises";
import os from "node:os";
import path from "node:path";
import test from "node:test";
import {
  applyPanelSnapshot,
  deletePanelSnapshot,
  extractPanelsSection,
  getNewCharacterPanelDefaultStatus,
  listPanelSnapshots,
  renamePanelSnapshot,
  replacePanelsSection,
  restoreNewCharacterPanelDefault,
  saveNewCharacterPanelDefault,
  snapshotCharacterPanels,
} from "./ini-panels.ts";

const heroIni =
  "[Panels]\r\nVersion=1\r\nQuickbar=10,20,1\r\n[Quickbar]\r\nHotkey_0=spell\r\n[Macros]\r\nMacro_0=f,/stick\r\n";

test("panel section extraction and replacement preserve every other INI section", () => {
  assert.equal(
    extractPanelsSection(heroIni),
    "[Panels]\r\nVersion=1\r\nQuickbar=10,20,1",
  );
  assert.equal(
    replacePanelsSection(heroIni, "[Panels]\nVersion=1\nQuickbar=99,88,1\n"),
    "[Panels]\r\nVersion=1\r\nQuickbar=99,88,1\r\n[Quickbar]\r\nHotkey_0=spell\r\n[Macros]\r\nMacro_0=f,/stick\r\n",
  );
  assert.throws(() => extractPanelsSection("[Quickbar]\nValue=1"), /Panels/);
});

test("panel snapshots can be captured, listed, and applied to another character", async () => {
  const root = await mkdtemp(path.join(os.tmpdir(), "bt-panels-"));
  const snapshots = path.join(root, "snapshots");
  await writeFile(path.join(root, "Hero-5.ini"), heroIni);
  await writeFile(
    path.join(root, "Scout-5.ini"),
    "[Panels]\nVersion=1\nQuickbar=1,2,1\n[Quickbar]\nHotkey_0=scout\n",
  );
  const created = await snapshotCharacterPanels({
    iniDirectory: root,
    snapshotDirectory: snapshots,
    characterName: "Hero",
    now: new Date("2026-08-13T12:34:56.789Z"),
  });
  assert.equal(created.name, "2026-08-13_12-34-56.789_Hero.panels.ini");
  assert.equal(created.displayName, "Hero");
  assert.equal(
    (await listPanelSnapshots(snapshots))[0]?.sourceCharacter,
    "Hero",
  );
  await applyPanelSnapshot({
    iniDirectory: root,
    snapshotDirectory: snapshots,
    characterName: "Scout",
    snapshotName: created.name,
  });
  const scout = await readFile(path.join(root, "Scout-5.ini"), "utf8");
  assert.match(scout, /Quickbar=10,20,1/u);
  assert.match(scout, /Hotkey_0=scout/u);
  await assert.rejects(
    () =>
      applyPanelSnapshot({
        iniDirectory: root,
        snapshotDirectory: snapshots,
        characterName: "Scout",
        snapshotName: "../escape.panels.ini",
      }),
    /invalid/,
  );
});

test("panel snapshots can be renamed and deleted without changing their source", async () => {
  const root = await mkdtemp(path.join(os.tmpdir(), "bt-panels-manage-"));
  const snapshots = path.join(root, "snapshots");
  await writeFile(path.join(root, "Hero-5.ini"), heroIni);
  const created = await snapshotCharacterPanels({
    iniDirectory: root,
    snapshotDirectory: snapshots,
    characterName: "Hero",
    now: new Date("2026-08-13T12:34:56.789Z"),
  });

  await renamePanelSnapshot({
    snapshotDirectory: snapshots,
    snapshotName: created.name,
    displayName: "Raid layout",
  });
  const renamed = (await listPanelSnapshots(snapshots))[0];
  assert.equal(renamed?.displayName, "Raid layout");
  assert.equal(renamed?.sourceCharacter, "Hero");
  await assert.rejects(
    () =>
      renamePanelSnapshot({
        snapshotDirectory: snapshots,
        snapshotName: created.name,
        displayName: "   ",
      }),
    /between 1 and 64/u,
  );

  await deletePanelSnapshot({
    snapshotDirectory: snapshots,
    snapshotName: created.name,
  });
  assert.deepEqual(await listPanelSnapshots(snapshots), []);
});

test("current panels can become the exact-resolution new-character default", async () => {
  const root = await mkdtemp(path.join(os.tmpdir(), "bt-panel-default-"));
  const gameDirectory = path.join(root, "game");
  const iniDirectory = path.join(root, "ini");
  await mkdir(gameDirectory, { recursive: true });
  await mkdir(iniDirectory, { recursive: true });
  const shipped =
    "[Panels-1920x1080]\r\nVersion=1\r\nStats=old\r\n[Quickbar]\r\nHotkey_0=shipped\r\n";
  await writeFile(path.join(gameDirectory, "default.ini"), shipped);
  await writeFile(path.join(iniDirectory, "Hero-5.ini"), heroIni);

  await saveNewCharacterPanelDefault({
    gameDirectory,
    iniDirectory,
    characterName: "Hero",
    width: 1920,
    height: 1080,
  });

  const updated = await readFile(
    path.join(gameDirectory, "default.ini"),
    "utf8",
  );
  assert.match(
    updated,
    /\[Panels-1920x1080\]\r\nVersion=1\r\nQuickbar=10,20,1/u,
  );
  assert.match(updated, /\[Quickbar\]\r\nHotkey_0=shipped/u);
  assert.equal(
    await readFile(
      path.join(gameDirectory, "default.ini.bt-launcher.bak"),
      "utf8",
    ),
    shipped,
  );
  assert.deepEqual(
    await getNewCharacterPanelDefaultStatus({
      gameDirectory,
      width: 1920,
      height: 1080,
    }),
    { width: 1920, height: 1080, customized: true, canRestore: true },
  );

  await writeFile(
    path.join(iniDirectory, "Hero-5.ini"),
    heroIni.replace("Quickbar=10,20,1", "Quickbar=30,40,1"),
  );
  await saveNewCharacterPanelDefault({
    gameDirectory,
    iniDirectory,
    characterName: "Hero",
    width: 1920,
    height: 1080,
  });
  assert.equal(
    await readFile(
      path.join(gameDirectory, "default.ini.bt-launcher.bak"),
      "utf8",
    ),
    shipped,
  );

  await restoreNewCharacterPanelDefault({
    gameDirectory,
    width: 1920,
    height: 1080,
  });
  assert.equal(
    await readFile(path.join(gameDirectory, "default.ini"), "utf8"),
    shipped,
  );
});

test("restore removes a custom exact-resolution section absent from the pristine backup", async () => {
  const root = await mkdtemp(path.join(os.tmpdir(), "bt-panel-default-new-"));
  const gameDirectory = path.join(root, "game");
  const iniDirectory = path.join(root, "ini");
  await mkdir(gameDirectory, { recursive: true });
  await mkdir(iniDirectory, { recursive: true });
  const shipped =
    "[Panels-1280x720]\nVersion=1\nStats=old\n[Quickbar]\nValue=1\n";
  await writeFile(path.join(gameDirectory, "default.ini"), shipped);
  await writeFile(path.join(iniDirectory, "Hero-5.ini"), heroIni);

  await saveNewCharacterPanelDefault({
    gameDirectory,
    iniDirectory,
    characterName: "Hero",
    width: 1536,
    height: 864,
  });
  assert.match(
    await readFile(path.join(gameDirectory, "default.ini"), "utf8"),
    /\[Panels-1536x864\]/u,
  );
  await restoreNewCharacterPanelDefault({
    gameDirectory,
    width: 1536,
    height: 864,
  });
  assert.equal(
    await readFile(path.join(gameDirectory, "default.ini"), "utf8"),
    shipped,
  );
});

test("a malformed existing backup is never overwritten and cannot be restored", async () => {
  const root = await mkdtemp(
    path.join(os.tmpdir(), "bt-panel-default-broken-"),
  );
  const gameDirectory = path.join(root, "game");
  const iniDirectory = path.join(root, "ini");
  await mkdir(gameDirectory, { recursive: true });
  await mkdir(iniDirectory, { recursive: true });
  await writeFile(
    path.join(gameDirectory, "default.ini"),
    "[Panels-1920x1080]\nVersion=1\nStats=old\n",
  );
  await writeFile(
    path.join(gameDirectory, "default.ini.bt-launcher.bak"),
    "not an ini",
  );
  await writeFile(path.join(iniDirectory, "Hero-5.ini"), heroIni);

  const status = await saveNewCharacterPanelDefault({
    gameDirectory,
    iniDirectory,
    characterName: "Hero",
    width: 1920,
    height: 1080,
  });
  assert.deepEqual(status, {
    width: 1920,
    height: 1080,
    customized: true,
    canRestore: false,
  });
  assert.equal(
    await readFile(
      path.join(gameDirectory, "default.ini.bt-launcher.bak"),
      "utf8",
    ),
    "not an ini",
  );
  await assert.rejects(
    () =>
      restoreNewCharacterPanelDefault({
        gameDirectory,
        width: 1920,
        height: 1080,
      }),
    /malformed/u,
  );
});
