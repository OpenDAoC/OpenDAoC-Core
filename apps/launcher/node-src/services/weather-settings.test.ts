import assert from "node:assert/strict";
import { mkdtemp, readFile, rm, writeFile } from "node:fs/promises";
import os from "node:os";
import path from "node:path";
import test from "node:test";
import {
  mergeWeatherQualitySettings,
  writeWeatherQualitySettings,
} from "./weather-settings.ts";

test("mergeWeatherQualitySettings changes only quality", () => {
  const source = [
    "enabled on",
    "volume 0.35",
    "quality low",
    "debug on",
    "",
  ].join("\n");
  assert.equal(
    mergeWeatherQualitySettings(source, "high"),
    ["enabled on", "volume 0.35", "quality high", "debug on", ""].join("\n"),
  );
  assert.equal(
    mergeWeatherQualitySettings("enabled on\r\n", "low"),
    "enabled on\r\nquality low\r\n",
  );
});

test("writeWeatherQualitySettings writes beside a real game only on change", async () => {
  const folder = await mkdtemp(path.join(os.tmpdir(), "bt-weather-settings-"));
  try {
    assert.equal(await writeWeatherQualitySettings(folder, "low"), false);
    await writeFile(path.join(folder, "game1127.dll"), "");
    assert.equal(await writeWeatherQualitySettings(folder, "low"), true);
    const file = path.join(folder, "btmod-weather.txt");
    assert.equal(await readFile(file, "utf8"), "quality low\n");
    assert.equal(await writeWeatherQualitySettings(folder, "low"), false);
    assert.equal(await writeWeatherQualitySettings(folder, "high"), true);
    assert.equal(await readFile(file, "utf8"), "quality high\n");
  } finally {
    await rm(folder, { recursive: true, force: true });
  }
});
