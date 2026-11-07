import assert from "node:assert/strict";
import { test } from "node:test";
import {
  applyGameKeyboard,
  normalizeGameKeyboard,
  parseGameKeyboard,
} from "./game-keyboard.ts";

const USER_DAT = [
  "[keyboard]",
  "ModifiersBreakMoveKeys=0",
  "ForwardBreaksRunlock=0",
  "AltModifier=1",
  "CtrlModifier=0",
  "shift01=1",
  "key01=31",
  "key00=17",
  "usemmo=1",
  "",
  "[main]",
  "width=1920",
  "",
].join("\r\n");

test("parses bindings and options from user.dat", () => {
  const keyboard = parseGameKeyboard(USER_DAT);
  assert.equal(keyboard.bindings.length, 90);
  assert.deepEqual(keyboard.bindings[0], { key: 17, mods: 0 });
  assert.deepEqual(keyboard.bindings[1], { key: 31, mods: 1 });
  assert.deepEqual(keyboard.bindings[89], { key: 0, mods: 0 });
  assert.equal(keyboard.options.ctrlModifier, false);
  assert.equal(keyboard.options.altModifier, true);
});

test("rewrites only the keyboard section and keeps other keys", () => {
  const keyboard = parseGameKeyboard(USER_DAT);
  keyboard.bindings[0] = { key: 200, mods: 4 };
  keyboard.options.ctrlModifier = true;
  const text = applyGameKeyboard(USER_DAT, normalizeGameKeyboard(keyboard));
  assert.ok(text.includes("\r\n"));
  assert.ok(text.includes("usemmo=1"));
  assert.ok(text.includes("[main]\r\nwidth=1920"));
  assert.ok(text.includes("\r\n\r\n[main]"));
  const again = parseGameKeyboard(text);
  assert.deepEqual(again.bindings[0], { key: 200, mods: 4 });
  assert.equal(again.options.ctrlModifier, true);
  // Untouched empty slots stay 0 so the client can still fill its defaults.
  assert.deepEqual(again.bindings[5], { key: 0, mods: 0 });
  assert.equal(text.match(/^key00=/gm)?.length, 1);
});

test("creates the section when user.dat has none", () => {
  const keyboard = normalizeGameKeyboard(parseGameKeyboard(""));
  const text = applyGameKeyboard("[main]\nwidth=1\n", keyboard);
  assert.ok(text.startsWith("[keyboard]\n"));
  assert.ok(text.includes("[main]\nwidth=1"));
});

test("rejects a payload with the wrong number of bindings", () => {
  assert.throws(() => normalizeGameKeyboard({ bindings: [] }));
});
