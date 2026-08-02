import { expect, test } from "@playwright/test";
import { readFileSync } from "node:fs";
import { fileURLToPath } from "node:url";
import path from "node:path";
import { installLauncherMocks } from "./support";

const projectRoot = path.resolve(
  path.dirname(fileURLToPath(import.meta.url)),
  "../..",
);
const mainSource = readFileSync(path.join(projectRoot, "src/main.tsx"), "utf8");
const btuiRoutes = [...mainSource.matchAll(/path:\s*"(\/btui\/[^\"]+)"/g)]
  .map((match) => match[1])
  .filter((route, index, routes) => routes.indexOf(route) === index);

test("discovers the complete BTUI route registry", () => {
  expect(btuiRoutes.length).toBeGreaterThan(35);
});

for (const route of btuiRoutes) {
  test(`${route} loads without an uncaught browser error`, async ({ page }) => {
    const pageErrors: string[] = [];
    page.on("pageerror", (error) => pageErrors.push(error.message));
    await installLauncherMocks(page);
    await page.goto(`${route}?mock=1&btuiHost=cef`, {
      waitUntil: "domcontentloaded",
    });
    await expect(page.locator("#root")).toBeAttached();
    await page.waitForTimeout(250);
    expect(pageErrors, pageErrors.join("\n")).toEqual([]);
  });
}
