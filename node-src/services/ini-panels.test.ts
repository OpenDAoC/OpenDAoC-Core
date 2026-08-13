import assert from "node:assert/strict";
import { mkdtemp, readFile, writeFile } from "node:fs/promises";
import os from "node:os";
import path from "node:path";
import test from "node:test";
import {
  applyPanelSnapshot,
  deletePanelSnapshot,
  extractPanelsSection,
  listPanelSnapshots,
  renamePanelSnapshot,
  replacePanelsSection,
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
