import assert from "node:assert/strict";
import test from "node:test";
import { join, normalize } from "../src/runtime/path.ts";

test("compatibility paths preserve POSIX roots", async () => {
  assert.equal(
    await join("/appimage-root", "camelot.exe"),
    "/appimage-root/camelot.exe",
  );
  assert.equal(await normalize("/games/blackthorn/../daoc"), "/games/daoc");
});

test("compatibility paths retain relative and Windows behavior", async () => {
  assert.equal(await join("games", "daoc"), "games/daoc");
  assert.equal(
    await join("C:\\Blackthorn", "camelot.exe"),
    "C:/Blackthorn/camelot.exe",
  );
});
