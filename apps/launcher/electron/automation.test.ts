import assert from "node:assert/strict";
import test from "node:test";
import { parseAutoplay, readLauncherAutomation } from "./automation.ts";

test("automation is off unless asked for", () => {
  assert.deepEqual(readLauncherAutomation({}), {
    headless: false,
    autoplay: null,
    quitWithGame: false,
    allowOtherClients: false,
  });
});

test("headless hides the launcher, quits with its game and runs beside other clients", () => {
  const automation = readLauncherAutomation({ BT_LAUNCHER_HEADLESS: "1" });
  assert.equal(automation.headless, true);
  assert.equal(automation.quitWithGame, true);
  assert.equal(automation.allowOtherClients, true);
  assert.equal(automation.autoplay, null);
});

test("autoplay without a character enters the realm as usual", () => {
  assert.deepEqual(parseAutoplay("1"), { character: null, realm: null });
  assert.deepEqual(parseAutoplay("true"), { character: null, realm: null });
});

test("autoplay with a character names it and its realm", () => {
  assert.deepEqual(parseAutoplay("Galplentest@2"), {
    character: "Galplentest",
    realm: 2,
  });
});

test("malformed or disabled autoplay is ignored", () => {
  assert.equal(parseAutoplay(""), null);
  assert.equal(parseAutoplay("0"), null);
  assert.equal(parseAutoplay("Bad Name@2"), null);
  assert.equal(parseAutoplay("Name@4"), null);
});
