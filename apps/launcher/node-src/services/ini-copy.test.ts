import assert from "node:assert/strict";
import { mkdtemp, readFile, readdir, rm, writeFile } from "node:fs/promises";
import os from "node:os";
import path from "node:path";
import test from "node:test";
import {
  copyIniSections,
  listIniCharacters,
  listIniCopyBackups,
  mergeSections,
  undoIniCopy,
} from "./ini-copy.ts";
import { snapshotCharacterPanels } from "./ini-panels.ts";

const hero = [
  "[Panels]",
  "Version=1",
  "Chat0=10,20,300,200",
  "[Quickbar]",
  "Hotkey_0=10,1,Hero Spell,1",
  "[Macros]",
  "Macro_0=stick,/stick",
  "[Chat]",
  "Tab0=Main",
  "[Camera]",
  "Mode=2",
  "",
].join("\r\n");

const scout = [
  "[Panels]",
  "Version=1",
  "Chat0=500,500,100,100",
  "[Quickbar]",
  "Hotkey_0=10,1,Scout Shot,1",
  "[Chat]",
  "Tab0=Old",
  "",
].join("\r\n");

async function fixture(t: test.TestContext) {
  const root = await mkdtemp(path.join(os.tmpdir(), "bt-ini-copy-"));
  t.after(() => rm(root, { recursive: true, force: true }));
  const ini = path.join(root, "ini");
  const dirs = {
    iniDirectory: ini,
    snapshotDirectory: path.join(root, "snapshots"),
    backupDirectory: path.join(root, "backups"),
  };
  await import("node:fs/promises").then((fs) =>
    fs.mkdir(ini, { recursive: true }),
  );
  await writeFile(path.join(ini, "Hero-5.ini"), hero);
  await writeFile(path.join(ini, "Scout-5.ini"), scout);
  await writeFile(path.join(ini, "Mage-5.ini"), "[Panels]\nVersion=1\n");
  await writeFile(path.join(ini, "Hero-181.ign"), "ignored");
  const read = (name: string) =>
    readFile(path.join(ini, `${name}-5.ini`), "utf8");
  return { root, ini, dirs, read };
}

test("copies only the chosen sections and keeps the target's own", async (t) => {
  const { dirs, read } = await fixture(t);
  const result = await copyIniSections({
    ...dirs,
    source: { kind: "character", name: "Hero" },
    sections: ["Panels", "Chat", "Camera"],
    targets: ["Scout"],
  });
  assert.deepEqual(result.copied, [
    { name: "Scout", sections: ["Panels", "Chat", "Camera"] },
  ]);
  assert.deepEqual(result.failed, []);
  assert.equal(
    await read("Scout"),
    [
      "[Panels]",
      "Version=1",
      "Chat0=10,20,300,200",
      "[Quickbar]",
      "Hotkey_0=10,1,Scout Shot,1",
      "[Chat]",
      "Tab0=Main",
      "[Camera]",
      "Mode=2",
      "",
    ].join("\r\n"),
    "the scout keeps its quickbar and gets the hero's layout, chat and camera",
  );
  assert.equal(await read("Hero"), hero, "the source is never written");
});

test("reports sections the source lacks and copies to several characters", async (t) => {
  const { dirs, read } = await fixture(t);
  const result = await copyIniSections({
    ...dirs,
    source: { kind: "character", name: "Scout" },
    sections: ["Panels", "Macros"],
    targets: ["Hero", "Mage", "scout", "Mage"],
  });
  assert.deepEqual(
    result.copied.map((c) => c.name),
    ["Hero", "Mage"],
    "the source and repeats are dropped",
  );
  assert.deepEqual(result.missing, ["Macros"]);
  assert.match(await read("Hero"), /Macro_0=stick/, "hero keeps its macros");
  assert.match(await read("Mage"), /Chat0=500,500,100,100/);
});

test("a target without a settings file fails on its own", async (t) => {
  const { dirs } = await fixture(t);
  const result = await copyIniSections({
    ...dirs,
    source: { kind: "character", name: "Hero" },
    sections: ["Panels"],
    targets: ["Nobody", "Scout"],
  });
  assert.deepEqual(
    result.copied.map((c) => c.name),
    ["Scout"],
  );
  assert.equal(result.failed[0]?.name, "Nobody");
  assert.match(result.failed[0]?.error ?? "", /log in once/);
});

test("rejects bad names, no settings and no targets", async (t) => {
  const { dirs } = await fixture(t);
  await assert.rejects(
    copyIniSections({
      ...dirs,
      source: { kind: "character", name: "Hero" },
      sections: ["Panels"],
      targets: ["../../evil"],
    }),
    /invalid/,
  );
  await assert.rejects(
    copyIniSections({
      ...dirs,
      source: { kind: "character", name: "Hero" },
      sections: [],
      targets: ["Scout"],
    }),
    /at least one/,
  );
  await assert.rejects(
    copyIniSections({
      ...dirs,
      source: { kind: "character", name: "Hero" },
      sections: ["Panels"],
      targets: ["Hero"],
    }),
    /character to copy to/,
  );
  await assert.rejects(
    copyIniSections({
      ...dirs,
      source: { kind: "character", name: "Hero" },
      sections: ["NotThere"],
      targets: ["Scout"],
    }),
    /none of the chosen/,
  );
});

test("undo puts back only the copied sections", async (t) => {
  const { dirs, ini, read } = await fixture(t);
  const result = await copyIniSections({
    ...dirs,
    source: { kind: "character", name: "Hero" },
    sections: ["Panels", "Camera"],
    targets: ["Scout", "Mage"],
    now: new Date("2026-11-23T10:00:00.000Z"),
  });
  const backups = await listIniCopyBackups(dirs.backupDirectory);
  assert.equal(backups.length, 1);
  assert.deepEqual(backups[0]?.targets, ["Scout", "Mage"]);
  // Played on after the copy: the quickbar change must survive the undo.
  const played = (await read("Scout")).replace("Scout Shot", "New Shot");
  await writeFile(path.join(ini, "Scout-5.ini"), played);

  const restored = await undoIniCopy({
    iniDirectory: dirs.iniDirectory,
    backupDirectory: dirs.backupDirectory,
    backupId: result.backupId,
  });
  assert.deepEqual(restored, ["Scout", "Mage"]);
  assert.equal(await read("Scout"), scout.replace("Scout Shot", "New Shot"));
  assert.equal(await read("Mage"), "[Panels]\nVersion=1\n");
  assert.deepEqual(await listIniCopyBackups(dirs.backupDirectory), []);
  await assert.rejects(
    undoIniCopy({
      iniDirectory: dirs.iniDirectory,
      backupDirectory: dirs.backupDirectory,
      backupId: result.backupId,
    }),
    /no longer be undone/,
  );
});

test("copies from a saved preset", async (t) => {
  const { dirs, read } = await fixture(t);
  const preset = await snapshotCharacterPanels({
    iniDirectory: dirs.iniDirectory,
    snapshotDirectory: dirs.snapshotDirectory,
    characterName: "Hero",
    sections: ["Panels", "Chat", "Missing"],
    displayName: "Raid layout",
  });
  assert.deepEqual(preset.sections, ["Panels", "Chat"]);
  assert.equal(preset.displayName, "Raid layout");
  // Hero changes after the preset was saved.
  await writeFile(
    path.join(dirs.iniDirectory, "Hero-5.ini"),
    hero.replace("Chat0=10,20,300,200", "Chat0=1,1,1,1"),
  );
  await copyIniSections({
    ...dirs,
    source: { kind: "snapshot", name: preset.name },
    sections: ["Panels", "Chat"],
    targets: ["Mage"],
  });
  assert.match(await read("Mage"), /Chat0=10,20,300,200/);
  assert.match(await read("Mage"), /\[Chat\]\r?\nTab0=Main/);
});

test("lists characters most recently played first, with their sections", async (t) => {
  const { ini } = await fixture(t);
  const { utimes } = await import("node:fs/promises");
  await utimes(path.join(ini, "Mage-5.ini"), new Date(), new Date(3_000_000));
  await utimes(path.join(ini, "Hero-5.ini"), new Date(), new Date(2_000_000));
  await utimes(path.join(ini, "Scout-5.ini"), new Date(), new Date(1_000_000));
  const characters = await listIniCharacters(ini);
  assert.deepEqual(
    characters.map((c) => c.name),
    ["Mage", "Hero", "Scout"],
  );
  assert.deepEqual(characters[1]?.sections, [
    "Panels",
    "Quickbar",
    "Macros",
    "Chat",
    "Camera",
  ]);
  assert.deepEqual(await listIniCharacters(path.join(ini, "missing")), []);
});

test("old backups are pruned", async (t) => {
  const { dirs } = await fixture(t);
  for (let i = 0; i < 23; i++)
    await copyIniSections({
      ...dirs,
      source: { kind: "character", name: "Hero" },
      sections: ["Panels"],
      targets: ["Scout"],
      now: new Date(Date.UTC(2026, 10, 1, 0, 0, i)),
    });
  const left = await readdir(dirs.backupDirectory);
  assert.equal(left.length, 20);
  assert.ok(!left.includes("2026-11-01_00-00-00.000"));
});

test("merging a section is stable, so writing it twice changes nothing", () => {
  const sections = new Map([["Chat", "[Chat]\nTab0=Main"]]);
  const once = mergeSections(scout, sections);
  assert.equal(mergeSections(once, sections), once);
});
