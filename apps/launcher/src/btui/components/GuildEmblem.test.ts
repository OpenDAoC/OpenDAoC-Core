import { existsSync } from "node:fs";
import { resolve } from "node:path";
import { describe, expect, it } from "vitest";
import { getEmblemFilename } from "./GuildEmblem";

const emblemDir = resolve(__dirname, "../../../public/assets/emblems");

describe("guild emblem logos", () => {
  it("names a file that ships with the launcher for every logo id", () => {
    const missing: string[] = [];
    for (let logo = 1; logo <= 255; logo += 1) {
      const filename = getEmblemFilename(logo);
      if (filename && !existsSync(resolve(emblemDir, filename))) {
        missing.push(`${logo} -> ${filename}`);
      }
    }
    expect(missing).toEqual([]);
  });
});
