import assert from "node:assert/strict";
import { mkdtemp, readFile, rm, stat, writeFile } from "node:fs/promises";
import os from "node:os";
import path from "node:path";
import test from "node:test";
import {
  defaultWeatherSound,
  mergeWeatherSoundSettings,
  normalizeWeatherSound,
  writeWeatherSoundSettings,
} from "./weather-sound.ts";

// What btmod writes the first time it runs (SaveSettings, before this change).
const BTMOD_FILE = [
  "# btmod weather effects. /weatherfx in game changes these.",
  "enabled on",
  "rain 1",
  "sound on",
  "volume 0.7",
  "fog 1",
  "preview off",
  "",
].join("\n");

test("normalizeWeatherSound defaults to half the old volume and clamps", () => {
  assert.deepEqual(normalizeWeatherSound(undefined), defaultWeatherSound);
  assert.deepEqual(defaultWeatherSound, {
    version: 2,
    master: 0.35,
    rain: 1,
    roof: 1,
    wind: 1,
    thunder: 1,
  });
  assert.deepEqual(
    normalizeWeatherSound({ master: 2, rain: -1, roof: "x", wind: 0.25 }),
    { version: 2, master: 1, rain: 0, roof: 1, wind: 0.25, thunder: 1 },
  );
});

test("normalizeWeatherSound moves the old default master volume once", () => {
  // Saved by the first Sounds tab: 0.7 there is the old default.
  const old = { master: 0.7, rain: 1, roof: 1, wind: 0.5, thunder: 1 };
  assert.deepEqual(normalizeWeatherSound(old), {
    ...old,
    version: 2,
    master: 0.35,
  });
  // Any other choice is kept, and 0.7 chosen after the move stays 0.7.
  assert.equal(normalizeWeatherSound({ master: 0.5 }).master, 0.5);
  assert.equal(normalizeWeatherSound({ version: 2, master: 0.7 }).master, 0.7);
  const migrated = normalizeWeatherSound(old);
  assert.deepEqual(normalizeWeatherSound(migrated), migrated);
});

test("merge replaces volume in place and adds the per-sound keys", () => {
  const merged = mergeWeatherSoundSettings(BTMOD_FILE, {
    ...defaultWeatherSound,
    master: 0.5,
    thunder: 0.3,
  });
  assert.equal(
    merged,
    [
      "# btmod weather effects. /weatherfx in game changes these.",
      "enabled on",
      "rain 1",
      "sound on",
      "volume 0.5",
      "fog 1",
      "preview off",
      "rain-volume 1",
      "roof-volume 1",
      "wind-volume 1",
      "thunder-volume 0.3",
      "",
    ].join("\n"),
  );
  // Merging again changes nothing, and keeps CRLF files CRLF.
  assert.equal(
    mergeWeatherSoundSettings(merged, {
      ...defaultWeatherSound,
      master: 0.5,
      thunder: 0.3,
    }),
    merged,
  );
  assert.ok(
    mergeWeatherSoundSettings(BTMOD_FILE.replace(/\n/g, "\r\n"), {
      ...defaultWeatherSound,
    }).endsWith("thunder-volume 1\r\n"),
  );
});

test("writeWeatherSoundSettings writes beside the game only on change", async () => {
  const folder = await mkdtemp(path.join(os.tmpdir(), "bt-weather-sound-"));
  try {
    const game = folder;
    // Not a game folder (no game1127.dll): nothing is written.
    assert.equal(
      await writeWeatherSoundSettings(game, defaultWeatherSound),
      false,
    );
    await writeFile(path.join(folder, "game1127.dll"), "");
    const file = path.join(folder, "btmod-weather.txt");
    assert.equal(
      await writeWeatherSoundSettings(game, defaultWeatherSound),
      true,
    );
    assert.match(await readFile(file, "utf8"), /^volume 0\.35$/m);
    await writeFile(file, BTMOD_FILE.replace("volume 0.7", "volume 0.4"));
    assert.equal(
      await writeWeatherSoundSettings(game, {
        ...defaultWeatherSound,
        wind: 0,
      }),
      true,
    );
    const text = await readFile(file, "utf8");
    assert.match(text, /^volume 0\.35$/m);
    assert.match(text, /^wind-volume 0$/m);
    assert.match(text, /^fog 1$/m);
    const before = (await stat(file)).mtimeMs;
    assert.equal(
      await writeWeatherSoundSettings(game, {
        ...defaultWeatherSound,
        wind: 0,
      }),
      false,
    );
    assert.equal((await stat(file)).mtimeMs, before);
    assert.equal(
      await writeWeatherSoundSettings("", defaultWeatherSound),
      false,
    );
  } finally {
    await rm(folder, { recursive: true, force: true });
  }
});

test("merge writes the storm effects detail only when given", () => {
  const low = mergeWeatherSoundSettings(BTMOD_FILE, defaultWeatherSound, "low");
  assert.match(low, /^quality low$/m);
  const high = mergeWeatherSoundSettings(low, defaultWeatherSound, "high");
  assert.match(high, /^quality high$/m);
  assert.doesNotMatch(high, /^quality low$/m);
  assert.equal(high.split("\n").length, low.split("\n").length);
  assert.doesNotMatch(
    mergeWeatherSoundSettings(BTMOD_FILE, defaultWeatherSound),
    /quality/,
  );
});
