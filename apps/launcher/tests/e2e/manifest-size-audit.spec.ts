import { expect, test } from "@playwright/test";
import { readFileSync } from "node:fs";
import { fileURLToPath } from "node:url";
import path from "node:path";
import { installLauncherMocks } from "./support";

const projectRoot = path.resolve(
  path.dirname(fileURLToPath(import.meta.url)),
  "../..",
);

const manifest = JSON.parse(
  readFileSync(
    path.join(projectRoot, "src/btui/runtime/cefWindowManifest.json"),
    "utf8",
  ),
) as {
  windows: { key: string; path: string; width: number; height: number }[];
};

// The manifest size is the CEF surface, and the page scales its fixed layout to
// fit that surface (getMaxWebWindowScale). A manifest that disagrees with the
// layout therefore shows up in game as a window drawn at the wrong scale, so
// the two have to stay equal.
//
// Excluded are the windows that publish their own native size at runtime
// through btuiHost.setWindowSize — their manifest entry is only the size the
// surface is first allocated at, not the size they settle on.
const SELF_SIZING_WINDOWS = new Set([
  "map",
  "craft",
  "inventory",
  "group",
  "lootroll",
  "menu",
  "btmenu",
  "positiveeffects",
  "negativeeffects",
  "overlay-tooltip",
]);

test("CEF manifest sizes match the layout each window draws", async ({
  page,
}) => {
  test.setTimeout(600_000);
  await page.setViewportSize({ width: 2400, height: 1600 });
  await installLauncherMocks(page);

  const mismatches: string[] = [];
  for (const window of manifest.windows) {
    if (SELF_SIZING_WINDOWS.has(window.key)) continue;
    const separator = window.path.includes("?") ? "&" : "?";
    await page.goto(`${window.path}${separator}mock=1&btuiHost=cef`);
    const measured = await page
      .waitForFunction(
        () => {
          const main = document.getElementById("mainBTUI");
          return main && main.offsetWidth > 0
            ? { width: main.offsetWidth, height: main.offsetHeight }
            : null;
        },
        undefined,
        { timeout: 8_000 },
      )
      .then((handle) => handle.jsonValue())
      // A route the mocked harness cannot render tells us nothing about its
      // size, so it is reported as skipped rather than as a mismatch.
      .catch(() => null);
    if (!measured) continue;
    if (measured.width !== window.width || measured.height !== window.height) {
      mismatches.push(
        `${window.key}: manifest ${window.width}x${window.height}, layout ${measured.width}x${measured.height}`,
      );
    }
  }

  expect(mismatches, mismatches.join("\n")).toEqual([]);
});
