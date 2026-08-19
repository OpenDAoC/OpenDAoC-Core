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

  for (const [label, route] of [
    ["Inventory", "/btui/inventory"],
    ["Craft", "/btui/craft"],
    ["Group", "/btui/group"],
    ["Map", "/btui/map"],
    ["Items", "/btui/itemdatabase"],
  ] as const) {
    await page.getByRole("button", { name: label }).click();
    await expect
      .poll(() =>
        page.evaluate(() =>
          (
            window as typeof window & {
              __btMenuTestCalls: {
                requestedWindows: Array<{
                  url: string;
                  forceShow: boolean;
                }>;
              };
            }
          ).__btMenuTestCalls.requestedWindows.map(({ url }) => url),
        ),
      )
      .toContainEqual(expect.stringContaining(route));
  }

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

test("companion BT menu keeps buttons clickable while probing Shift-drag", async ({
  page,
}) => {
  await installLauncherMocks(page);
  await page.addInitScript(() => {
    const calls: Array<{ command: string; args?: Record<string, unknown> }> =
      [];
    const position = { x: 120, y: 80 };
    const runtimeWindow = {
      label: "btmenu",
      close: async () => {},
      destroy: async () => {},
      minimize: async () => {},
      maximize: async () => {},
      unmaximize: async () => {},
      toggleMaximize: async () => {},
      startDragging: async () => {},
      show: async () => {},
      hide: async () => {},
      setFocus: async () => {},
      isFocused: async () => false,
      setSize: async () => {},
      setPosition: async (x: number, y: number) => {
        position.x = x;
        position.y = y;
      },
      setIgnoreCursorEvents: async () => {},
      scaleFactor: async () => 1,
      outerPosition: async () => position,
      outerSize: async () => ({ width: 320, height: 76 }),
      onCloseRequested: async () => () => {},
      onMoved: async () => () => {},
      onResized: async () => () => {},
      onFocusChanged: async () => () => {},
    };

    Object.assign(window, {
      __btCompanionMenuCalls: calls,
      __btCompanionNativeDrag: false,
      blackthorn: {
        invoke: async (command: string, args?: Record<string, unknown>) => {
          calls.push({ command, args });
          if (command === "get_token") return "launcher-test-token";
          if (command === "get_btui_window_backend") return "companion";
          if (command === "get_daoc_active") return false;
          if (command === "get_btui_active") return false;
          if (command === "start_shift_drag") {
            return Boolean(
              (
                window as typeof window & {
                  __btCompanionNativeDrag: boolean;
                }
              ).__btCompanionNativeDrag,
            );
          }
          if (command === "runtime_fs_read_text") return "{}";
          if (command === "runtime_http_fetch") {
            return {
              url: "",
              status: 200,
              statusText: "OK",
              headers: [],
              body: new TextEncoder().encode("[]").buffer,
            };
          }
          return true;
        },
        events: {
          listen: async () => () => {},
          emit: async () => {},
        },
        window: runtimeWindow,
        app: {
          getVersion: async () => "test",
          cefEnabled: () => false,
          platform: () => "windows",
        },
        shell: { openExternal: async () => {} },
        updater: {
          check: async () => ({ status: "not-available" }),
          download: async () => ({ status: "not-available" }),
          install: async () => {},
          getState: async () => ({ status: "idle" }),
          onEvent: () => () => {},
        },
      },
    });
  });

  await page.goto("/btui/menu?btuiHost=companion&variant=bt");
  await expect(page.getByRole("button", { name: "Inventory" })).toBeVisible();

  // A normal button press, including a Shift-click without movement, must not
  // enter the drag IPC path. With the native probe returning false, it follows
  // the normal button path.
  await page.getByRole("button", { name: "Inventory" }).click({
    modifiers: ["Shift"],
  });
  await expect
    .poll(() =>
      page.evaluate(
        () =>
          (
            window as typeof window & {
              __btCompanionMenuCalls: Array<{
                command: string;
                args?: Record<string, unknown>;
              }>;
            }
          ).__btCompanionMenuCalls,
      ),
    )
    .toEqual(
      expect.arrayContaining([
        {
          command: "open_webview_window",
          args: { dto: { WindowName: "Inventory" } },
        },
      ]),
    );
  expect(
    await page.evaluate(() =>
      (
        window as typeof window & {
          __btCompanionMenuCalls: Array<{ command: string }>;
        }
      ).__btCompanionMenuCalls.some(
        ({ command }) => command === "start_shift_drag",
      ),
    ),
  ).toBe(false);

  // Once the pointer actually moves while held, the native side claims the
  // gesture and the menu must move without opening the button under the press.
  await page.evaluate(() => {
    const testWindow = window as typeof window & {
      __btCompanionMenuCalls: Array<unknown>;
      __btCompanionNativeDrag: boolean;
    };
    testWindow.__btCompanionMenuCalls.length = 0;
    testWindow.__btCompanionNativeDrag = true;
  });
  const mapButton = page.getByRole("button", { name: "Map" });
  const mapBox = await mapButton.boundingBox();
  expect(mapBox).not.toBeNull();
  await page.mouse.move(
    (mapBox?.x ?? 0) + (mapBox?.width ?? 0) / 2,
    (mapBox?.y ?? 0) + (mapBox?.height ?? 0) / 2,
  );
  await page.keyboard.down("Shift");
  await page.mouse.down();
  await page.mouse.move(
    (mapBox?.x ?? 0) + (mapBox?.width ?? 0) / 2 + 12,
    (mapBox?.y ?? 0) + (mapBox?.height ?? 0) / 2 + 8,
  );
  await page.mouse.up();
  await page.keyboard.up("Shift");
  await expect
    .poll(() =>
      page.evaluate(
        () =>
          (
            window as typeof window & {
              __btCompanionMenuCalls: Array<{
                command: string;
                args?: Record<string, unknown>;
              }>;
            }
          ).__btCompanionMenuCalls,
      ),
    )
    .toEqual(expect.arrayContaining([{ command: "start_shift_drag" }]));
  expect(
    await page.evaluate(() =>
      (
        window as typeof window & {
          __btCompanionMenuCalls: Array<{ command: string }>;
        }
      ).__btCompanionMenuCalls.some(
        ({ command }) => command === "open_webview_window",
      ),
    ),
  ).toBe(false);

  // The textual Mini Menu is a separate route from the icon strip above. It
  // must use the same companion input contract, otherwise its Inventory/Craft/
  // Group/Map buttons regress independently.
  await page.goto("/btui/minimenu?btuiHost=companion");
  await expect(page.getByRole("button", { name: "Inventory" })).toBeVisible();
  await page.getByRole("button", { name: "Inventory" }).click();
  await expect
    .poll(() =>
      page.evaluate(
        () =>
          (
            window as typeof window & {
              __btCompanionMenuCalls: Array<{
                command: string;
                args?: Record<string, unknown>;
              }>;
            }
          ).__btCompanionMenuCalls,
      ),
    )
    .toEqual(
      expect.arrayContaining([
        {
          command: "open_webview_window",
          args: { dto: { WindowName: "Inventory" } },
        },
      ]),
    );

  await page.evaluate(() => {
    const testWindow = window as typeof window & {
      __btCompanionMenuCalls: Array<unknown>;
      __btCompanionNativeDrag: boolean;
    };
    testWindow.__btCompanionMenuCalls.length = 0;
    testWindow.__btCompanionNativeDrag = true;
  });
  const craftButton = page.getByRole("button", { name: "Craft" });
  const craftBox = await craftButton.boundingBox();
  expect(craftBox).not.toBeNull();
  await page.mouse.move(
    (craftBox?.x ?? 0) + (craftBox?.width ?? 0) / 2,
    (craftBox?.y ?? 0) + (craftBox?.height ?? 0) / 2,
  );
  await page.keyboard.down("Shift");
  await page.mouse.down();
  await page.mouse.move(
    (craftBox?.x ?? 0) + (craftBox?.width ?? 0) / 2 + 12,
    (craftBox?.y ?? 0) + (craftBox?.height ?? 0) / 2 + 8,
  );
  await page.mouse.up();
  await page.keyboard.up("Shift");
  await expect
    .poll(() =>
      page.evaluate(
        () =>
          (
            window as typeof window & {
              __btCompanionMenuCalls: Array<{ command: string }>;
            }
          ).__btCompanionMenuCalls,
      ),
    )
    .toEqual(expect.arrayContaining([{ command: "start_shift_drag" }]));
  expect(
    await page.evaluate(() =>
      (
        window as typeof window & {
          __btCompanionMenuCalls: Array<{ command: string }>;
        }
      ).__btCompanionMenuCalls.some(
        ({ command }) => command === "open_webview_window",
      ),
    ),
  ).toBe(false);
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
