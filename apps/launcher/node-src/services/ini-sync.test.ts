import assert from "node:assert/strict";
import { mkdir, mkdtemp, readFile, rm, writeFile } from "node:fs/promises";
import os from "node:os";
import path from "node:path";
import test from "node:test";
import { copyIniSections } from "./ini-copy.ts";
import {
  listIniHistory,
  readIniHistoryVersion,
  recordIniHistory,
} from "./ini-history.ts";
import { decodeShareCode, encodeShareCode } from "./ini-share.ts";
import {
  IniSettingsWatcher,
  addIniGroup,
  loadIniGroups,
  saveIniGroups,
} from "./ini-sync.ts";

const ini = (panels: string, chat: string, bar: string) =>
  [
    "[Panels]",
    `Compass=${panels}`,
    "[Quickbar]",
    `Hotkey_0=${bar}`,
    "[Chat]",
    `Tab0=${chat}`,
    "",
  ].join("\r\n");

async function fixture(t: test.TestContext) {
  const root = await mkdtemp(path.join(os.tmpdir(), "bt-ini-sync-"));
  t.after(() => rm(root, { recursive: true, force: true }));
  const dirs = {
    iniDirectory: path.join(root, "ini"),
    historyDirectory: path.join(root, "history"),
    groupsFile: path.join(root, "groups.json"),
  };
  await mkdir(dirs.iniDirectory, { recursive: true });
  const file = (name: string) => path.join(dirs.iniDirectory, `${name}-5.ini`);
  const write = (name: string, text: string) => writeFile(file(name), text);
  const read = (name: string) => readFile(file(name), "utf8");
  await write("Hero", ini("1,1", "Main", "hero-spell"));
  await write("Scout", ini("2,2", "Old", "scout-shot"));
  await write("Mage", ini("3,3", "Old", "mage-bolt"));
  return { root, dirs, write, read };
}

test("history keeps each different version once, newest first", async (t) => {
  const { dirs } = await fixture(t);
  const at = (s: number) => new Date(Date.UTC(2026, 10, 23, 10, 0, s));
  const record = (text: string, s: number) =>
    recordIniHistory({
      historyDirectory: dirs.historyDirectory,
      character: "Hero",
      text,
      now: at(s),
      kept: 3,
    });
  assert.ok(await record("[Panels]\nA=1\n", 1));
  assert.equal(await record("[Panels]\nA=1\n", 2), null, "same text twice");
  assert.ok(await record("[Panels]\nA=2\n", 3));
  assert.ok(await record("[Panels]\nA=3\n", 4));
  assert.ok(await record("[Panels]\nA=4\n", 5));
  assert.equal(await record("", 6), null, "an empty file is not a version");
  const versions = await listIniHistory(dirs.historyDirectory, "Hero");
  assert.equal(versions.length, 3);
  assert.equal(
    await readIniHistoryVersion(dirs.historyDirectory, "Hero", versions[0]!.id),
    "[Panels]\nA=4\n",
  );
  assert.equal(versions[0]!.savedAtMs, at(5).getTime());
  await assert.rejects(
    readIniHistoryVersion(dirs.historyDirectory, "Hero", "../../x"),
    /invalid/,
  );
});

test("an earlier version can be copied back onto the same character", async (t) => {
  const { root, dirs, write, read } = await fixture(t);
  const before = await read("Hero");
  const id = await recordIniHistory({
    historyDirectory: dirs.historyDirectory,
    character: "Hero",
    text: before,
  });
  // The game reset the layout.
  await write("Hero", ini("0,0", "Main", "hero-spell"));
  const result = await copyIniSections({
    iniDirectory: dirs.iniDirectory,
    snapshotDirectory: path.join(root, "snapshots"),
    backupDirectory: path.join(root, "backups"),
    historyDirectory: dirs.historyDirectory,
    source: { kind: "history", name: "Hero", version: id! },
    sections: ["Panels"],
    targets: ["Hero"],
  });
  assert.deepEqual(
    result.copied.map((c) => c.name),
    ["Hero"],
  );
  assert.equal(await read("Hero"), before);
});

test("share codes round trip and carry only settings", () => {
  const sections = new Map([
    ["Panels", "[Panels]\r\nCompass=1,1\r\nnot a setting\r\n[Evil]\r\n"],
    ["Chat", "[Chat]\nTab0=Main"],
    ["../bad", "[x]\na=1"],
  ]);
  const code = encodeShareCode({ from: "Hero", sections });
  assert.match(code, /^BTUI1\.[A-Za-z0-9_-]+$/u);
  const back = decodeShareCode(`  ${code.slice(0, 20)}\n${code.slice(20)}  `);
  assert.equal(back.from, "Hero");
  assert.deepEqual([...back.sections.keys()], ["Panels", "Chat"]);
  assert.equal(back.sections.get("Panels"), "[Panels]\nCompass=1,1");
  assert.throws(() => decodeShareCode("hello"), /not a Blackthorn/);
  assert.throws(() => decodeShareCode("BTUI1.AAAA"), /damaged/);
});

test("groups merge when they share a character, and one takes new characters", () => {
  let { groups } = addIniGroup([], {
    members: ["Hero", "Scout"],
    sections: ["Panels"],
    includeNew: true,
  });
  ({ groups } = addIniGroup(groups, {
    members: ["Alt", "Other"],
    sections: ["Chat"],
    includeNew: false,
  }));
  const merged = addIniGroup(groups, {
    members: ["Scout", "Mage"],
    sections: ["Chat"],
    includeNew: false,
  });
  assert.equal(merged.groups.length, 2);
  assert.deepEqual(merged.group.members, ["Scout", "Mage", "Hero"]);
  assert.deepEqual(merged.group.sections, ["Chat", "Panels"]);
  assert.equal(merged.group.includeNew, true);
  assert.throws(
    () =>
      addIniGroup([], {
        members: ["Hero", "hero"],
        sections: ["Panels"],
        includeNew: false,
      }),
    /two characters/,
  );
});

test("a saved change is shared with the group, and only once", async (t) => {
  const { dirs, write, read } = await fixture(t);
  const { groups } = addIniGroup([], {
    members: ["Hero", "Scout", "Mage"],
    sections: ["Panels", "Chat"],
    includeNew: false,
  });
  await saveIniGroups(dirs.groupsFile, groups);
  const watcher = new IniSettingsWatcher(dirs);

  // Hero logs out after moving the compass and renaming a chat tab.
  await write("Hero", ini("9,9", "Raid", "hero-spell"));
  const events = await watcher.handleChange("Hero");
  assert.deepEqual(
    events.find((e) => e.kind === "shared"),
    {
      kind: "shared",
      character: "Hero",
      to: ["Scout", "Mage"],
      sections: ["Panels", "Chat"],
    },
  );
  assert.equal(
    await read("Scout"),
    ini("9,9", "Raid", "scout-shot"),
    "quickbar untouched",
  );
  assert.equal(await read("Mage"), ini("9,9", "Raid", "mage-bolt"));
  // The watcher's own writes are not shared again.
  const echo = await watcher.handleChange("Scout");
  assert.equal(echo.filter((e) => e.kind === "shared").length, 0);
  const [saved] = await loadIniGroups(dirs.groupsFile);
  assert.equal(saved?.lastSync?.from, "Hero");

  // Scout was logged in all along and writes its old layout at logout.
  await write("Scout", ini("2,2", "Old", "scout-shot"));
  const stale = await watcher.handleChange("Scout");
  assert.equal(stale.find((e) => e.kind === "kept")?.character, "Scout");
  assert.equal(await read("Scout"), ini("9,9", "Raid", "scout-shot"));
  assert.equal(
    await read("Hero"),
    ini("9,9", "Raid", "hero-spell"),
    "nothing undone",
  );

  // A real change on Mage is shared back.
  await write("Mage", ini("5,5", "Raid", "mage-bolt"));
  await watcher.handleChange("Mage");
  assert.equal(await read("Hero"), ini("5,5", "Raid", "hero-spell"));
  assert.equal(await read("Scout"), ini("5,5", "Raid", "scout-shot"));

  // Every version, including the shared ones, is in the history.
  assert.ok((await listIniHistory(dirs.historyDirectory, "Scout")).length >= 2);
});

test("a new character joins the group that takes new characters", async (t) => {
  const { dirs, write, read } = await fixture(t);
  const { groups } = addIniGroup([], {
    members: ["Hero", "Scout"],
    sections: ["Panels", "Chat"],
    includeNew: true,
  });
  await saveIniGroups(dirs.groupsFile, groups);
  const { utimes } = await import("node:fs/promises");
  await utimes(
    path.join(dirs.iniDirectory, "Hero-5.ini"),
    new Date(),
    new Date(Date.now() - 60_000),
  );
  // Scout was saved last, so starting lines Hero up with Scout first.
  const watcher = new IniSettingsWatcher({ ...dirs, debounceMs: 60_000 });
  await watcher.start();
  t.after(() => watcher.stop());
  await write("Newbie", ini("0,0", "Default", "newbie"));
  const events = await watcher.handleChange("Newbie");
  assert.equal(events.find((e) => e.kind === "joined")?.character, "Newbie");
  assert.equal(await read("Hero"), ini("2,2", "Old", "hero-spell"));
  assert.equal(await read("Newbie"), ini("2,2", "Old", "newbie"));
  const [saved] = await loadIniGroups(dirs.groupsFile);
  assert.deepEqual(saved?.members, ["Hero", "Scout", "Newbie"]);
});

test("at start a group is brought in line with its newest member", async (t) => {
  const { dirs, read } = await fixture(t);
  const { groups } = addIniGroup([], {
    members: ["Scout", "Mage"],
    sections: ["Panels"],
    includeNew: false,
  });
  await saveIniGroups(dirs.groupsFile, groups);
  const { utimes } = await import("node:fs/promises");
  await utimes(
    path.join(dirs.iniDirectory, "Scout-5.ini"),
    new Date(),
    new Date(Date.now() - 60_000),
  );
  const watcher = new IniSettingsWatcher(dirs);
  await watcher.catchUp();
  assert.equal(await read("Scout"), ini("3,3", "Old", "scout-shot"));
  assert.ok((await listIniHistory(dirs.historyDirectory, "Hero")).length === 1);
});

test("a member's reset UI is held back instead of reset for everyone", async (t) => {
  const { dirs, write, read } = await fixture(t);
  const big = (x: string) =>
    [
      "[Panels]",
      ...Array.from({ length: 12 }, (_, i) => `Window${i}=${x},${i}`),
      "[Chat]",
      "Tab0=Main",
      "",
    ].join("\r\n");
  await write("Hero", big("1"));
  await write("Scout", big("1"));
  const { groups } = addIniGroup([], {
    members: ["Hero", "Scout"],
    sections: ["Panels", "Chat"],
    includeNew: false,
  });
  await saveIniGroups(dirs.groupsFile, groups);
  const watcher = new IniSettingsWatcher(dirs);
  // The game lost Hero's INI and wrote its short default.
  await write("Hero", "[Panels]\r\nVersion=1\r\n[Chat]\r\nTab0=Main\r\n");
  const events = await watcher.handleChange("Hero");
  assert.deepEqual(
    events.find((e) => e.kind === "held"),
    { kind: "held", character: "Hero", sections: ["Panels"] },
  );
  assert.equal(await read("Scout"), big("1"));
  const [saved] = await loadIniGroups(dirs.groupsFile);
  assert.equal(saved?.held?.from, "Hero");
  // An ordinary change still goes through.
  await write("Hero", big("2"));
  await watcher.handleChange("Hero");
  assert.equal(await read("Scout"), big("2"));
});
