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
    // The Items button toggles the Item Database (its alias has toggle: true),
    // so it asks for the window without forcing it shown.
    .toContainEqual({
      url: expect.stringContaining("/btui/itemdatabase"),
      forceShow: false,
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

test("companion status effects own their Shift-drag gesture", async ({
  page,
}) => {
  await installLauncherMocks(page);
  await page.addInitScript(() => {
    const calls: string[] = [];
    const invoke = async (command: string) => {
      calls.push(command);
      if (command === "get_daoc_active") return false;
      if (command === "get_btui_active") return false;
      if (command === "set_current_window_opacity") return false;
      if (command === "outerPosition") return { x: 0, y: 0 };
      if (command === "outerSize") return { width: 32, height: 32 };
      if (command === "scaleFactor") return 1;
      return true;
    };
    const windowBridge = new Proxy(
      { label: "negativeeffects" },
      {
        get(target, property: string) {
          if (property === "label") return target.label;
          return (..._args: unknown[]) => Promise.resolve(undefined);
        },
      },
    );
    Object.defineProperty(window, "blackthorn", {
      configurable: true,
      value: {
        invoke,
        events: {
          listen: async () => () => {},
          emit: async () => {},
        },
        window: windowBridge,
        app: {
          cefEnabled: () => false,
          platform: () => "windows",
        },
      },
    });
    Object.assign(window, { __statusEffectDragCalls: calls });
  });

  await page.goto(
    "/btui/negativeeffects?mock=1&btuiHost=companion&label=negativeeffects",
  );
  const surface = page.locator("[data-btui-shift-drag-surface]");
  // The dev server compiles this route's module graph on demand, which on a
  // cold worker takes longer than the default expect timeout.
  await expect(surface).toBeAttached({ timeout: 20_000 });
  await page.evaluate(() => {
    (
      window as typeof window & { __statusEffectDragCalls: string[] }
    ).__statusEffectDragCalls.splice(0);
  });

  await surface.dispatchEvent("mousedown", {
    button: "left",
    buttons: 1,
    modifiers: ["Shift"],
  });
  await expect
    .poll(() =>
      page.evaluate(
        () =>
          (window as typeof window & { __statusEffectDragCalls: string[] })
            .__statusEffectDragCalls,
      ),
    )
    .toContain("start_shift_drag");
  expect(
    await page.evaluate(
      () =>
        (window as typeof window & { __statusEffectDragCalls: string[] })
          .__statusEffectDragCalls,
    ),
  ).not.toContain("start_window_drag");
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
