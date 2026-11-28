import assert from "node:assert/strict";
import { mkdtemp, readFile, rm, writeFile } from "node:fs/promises";
import os from "node:os";
import path from "node:path";
import test from "node:test";
import {
  mergeWeatherSettings,
  writeWeatherSettings,
} from "./weather-settings.ts";

test("mergeWeatherSettings changes only quality and snow-enabled", () => {
  const source = [
    "enabled on",
    "volume 0.35",
    "snow 1",
    "quality low",
    "snow-enabled on",
    "debug on",
    "",
  ].join("\n");
  assert.equal(
    mergeWeatherSettings(source, { quality: "high", snow: false }),
    [
      "enabled on",
      "volume 0.35",
      "snow 1",
      "quality high",
      "snow-enabled off",
      "debug on",
      "",
    ].join("\n"),
  );
  assert.equal(
    mergeWeatherSettings("enabled on\r\n", { quality: "low", snow: true }),
    "enabled on\r\nquality low\r\nsnow-enabled on\r\n",
  );
});

test("writeWeatherSettings writes beside a real game only on change", async () => {
  const folder = await mkdtemp(path.join(os.tmpdir(), "bt-weather-settings-"));
  const low = { quality: "low", snow: true } as const;
  try {
    assert.equal(await writeWeatherSettings(folder, low), false);
    await writeFile(path.join(folder, "game1127.dll"), "");
    assert.equal(await writeWeatherSettings(folder, low), true);
    const file = path.join(folder, "btmod-weather.txt");
    assert.equal(
      await readFile(file, "utf8"),
      "quality low\nsnow-enabled on\n",
    );
    assert.equal(await writeWeatherSettings(folder, low), false);
    assert.equal(
      await writeWeatherSettings(folder, { quality: "high", snow: false }),
      true,
    );
    assert.equal(
      await readFile(file, "utf8"),
      "quality high\nsnow-enabled off\n",
    );
  } finally {
    await rm(folder, { recursive: true, force: true });
  }
});
