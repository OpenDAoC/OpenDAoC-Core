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

test("BT menu context actions work in the CEF host", async ({ page }) => {
  await installLauncherMocks(page);
  await page.addInitScript(() => {
    const calls = {
      requestedWindows: [] as Array<{ url: string; forceShow: boolean }>,
      visibility: [] as boolean[],
    };
    Object.assign(window, { __btMenuTestCalls: calls });
    window.btuiHost!.requestWindow = (url: string, forceShow: boolean) => {
      calls.requestedWindows.push({ url, forceShow });
      return true;
    };
    window.btuiHost!.setVisible = (visible: boolean) => {
      calls.visibility.push(visible);
      return true;
    };
  });

  await page.goto("/btui/menu?mock=1&btuiHost=cef&variant=bt");
  const menu = page.getByLabel("Blackthorn menu");

  await page.getByRole("button", { name: "Items" }).click();
  await expect
    .poll(() =>
      page.evaluate(
        () =>
          (
            window as typeof window & {
              __btMenuTestCalls: {
                requestedWindows: Array<{ url: string; forceShow: boolean }>;
              };
            }
          ).__btMenuTestCalls.requestedWindows,
      ),
    )
    .toContainEqual({
      url: expect.stringContaining("/btui/itemdatabase"),
      forceShow: true,
    });

  await menu.click({ button: "right", position: { x: 300, y: 40 } });
  await page.getByRole("button", { name: "Close" }).click();
  await expect(page.getByRole("button", { name: "Close" })).toBeHidden();

  await menu.click({ button: "right", position: { x: 300, y: 40 } });
  await page.getByRole("button", { name: "Settings" }).click();
  await expect
    .poll(() =>
      page.evaluate(() =>
        (
          window as typeof window & {
            __btMenuTestCalls: {
              requestedWindows: Array<{ url: string; forceShow: boolean }>;
            };
          }
        ).__btMenuTestCalls.requestedWindows.map(({ url }) => url),
      ),
    )
    .toContainEqual(expect.stringContaining("/btui/ingamesettings"));

  await menu.click({ button: "right", position: { x: 300, y: 40 } });
  await page.getByRole("button", { name: "Hide menu" }).click();
  await expect
    .poll(() =>
      page.evaluate(
        () =>
          (
            window as typeof window & {
              __btMenuTestCalls: { visibility: boolean[] };
            }
          ).__btMenuTestCalls.visibility,
      ),
    )
    .toContain(false);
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
