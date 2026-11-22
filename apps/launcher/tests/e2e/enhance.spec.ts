import { expect, test } from "@playwright/test";
import { installLauncherMocks, testPlayerInfo } from "./support";

test.use({ viewport: { width: 840, height: 572 } });
for (const [discipline, skill, itemName] of [
  ["Spellcrafting", 13, "Test Bow"],
  ["Alchemy", 4, "Test Bow"],
  ["Armorcrafting", 2, "Test Plate"],
  ["Weaponcrafting", 1, "Test Sword"],
] as const) {
  test(`companion Enhance exposes Refresh and applies ${discipline}`, async ({
    page,
  }, testInfo) => {
    test.setTimeout(90_000);
    await installLauncherMocks(page);
    await page.routeWebSocket("**", (socket) => socket.close());
    await page.route("**/*", async (route) => {
      const url = new URL(route.request().url());
      if (url.hostname === "127.0.0.1") return route.fallback();
      const body = url.pathname.endsWith("/player-info")
        ? testPlayerInfo
        : url.pathname.includes("inventory") || url.pathname.endsWith("/list")
          ? []
          : {};
      await route.fulfill({ json: body });
    });
    await page.addInitScript(() => {
      localStorage.setItem("Tab", JSON.stringify({ tab: "Enhance" }));
      localStorage.setItem("bt_icon_version", "old");
      const hostWindow = new Proxy(
        { label: "craft" },
        {
          get: (target, key) =>
            key === "label"
              ? target.label
              : async () => {
                  if (key === "scaleFactor") return 1;
                  if (key === "outerSize") return { width: 840, height: 572 };
                  if (key === "outerPosition") return { x: 0, y: 0 };
                  if (String(key).startsWith("on")) return () => {};
                },
        },
      );
      window.blackthorn = {
        app: {
          cefEnabled: () => false,
          platform: () => "windows",
          getVersion: async () => "test",
        },
        window: hostWindow,
        events: {
          listen: async (name: string, handler: (event: unknown) => void) => {
            const listener = (event: Event) =>
              handler({ event: name, payload: (event as CustomEvent).detail });
            window.addEventListener(name, listener);
            return () => window.removeEventListener(name, listener);
          },
          emit: async (name: string, payload: unknown) => {
            window.dispatchEvent(new CustomEvent(name, { detail: payload }));
          },
        },
        invoke: async (command: string, args: any) => {
          if (command === "get_token") return "test";
          if (command === "get_config") return {};
          if (command === "runtime_http_fetch") {
            const response = await fetch(args.url, args.options);
            return {
              url: args.url,
              status: response.status,
              statusText: response.statusText,
              headers: [...response.headers],
              body: await response.arrayBuffer(),
            };
          }
        },
      } as unknown as NonNullable<Window["blackthorn"]>;
    });
    const applied: unknown[] = [];
    await page.route("**/enhance/**", async (route) => {
      // The dev server's own modules (src/btui/enhance/...) match this glob too.
      if (new URL(route.request().url()).hostname === "127.0.0.1")
        return route.fallback();
      if (route.request().method() === "POST")
        applied.push(route.request().postDataJSON());
      const isBaseCraft =
        discipline === "Weaponcrafting" || discipline === "Armorcrafting";
      const preview = (routeSkill: number) =>
        routeSkill === skill
          ? {
              skill: routeSkill,
              resultText: "Test enhancement",
              preview: { barsNeeded: 0, barsCount: 0 },
            }
          : {
              skill: routeSkill,
              error:
                "Only a crafter whose main craft matches can add this enhancement.",
            };
      await route.fulfill({
        json: {
          success: true,
          primaryCraftSkill: skill,
          pendingRequests: [],
          outgoingRequests: [],
          players: [
            {
              name: testPlayerInfo.name,
              items: [
                {
                  objectId: "test-item",
                  name: itemName,
                  model: 471,
                  level: 40,
                  baseEnhancementPreview: isBaseCraft
                    ? preview(skill)
                    : undefined,
                  baseEnhancement: isBaseCraft
                    ? undefined
                    : {
                        enhancementType: 3,
                        enhancedBy: "Crafter",
                      },
                  spellcraftEnhancementPreview: preview(13),
                  alchemyEnhancementPreview: preview(4),
                },
              ],
            },
          ],
        },
      });
    });
    await page.goto("/btui/craft?mock=1&btuiHost=companion", {
      waitUntil: "domcontentloaded",
    });
    await page.getByRole("button", { name: new RegExp(itemName) }).click();
    await page.screenshot({
      path: testInfo.outputPath("companion-enhance.png"),
    });
    const refresh = page.getByRole("button", { name: /Refresh/ });
    await expect(refresh).toBeInViewport({ ratio: 1 });
    await expect(refresh).toBeVisible();
    // Trial clicks also check clipping and overlays in the actual Craft shell.
    await refresh.click({ trial: true, timeout: 10_000 });
    const enhance = page
      .getByRole("region", { name: new RegExp(`^${discipline}:`) })
      .getByRole("button", { name: "Enhance", exact: true });
    await expect(enhance).toBeInViewport({ ratio: 1 });
    await enhance.click();
    await expect
      .poll(() => applied)
      .toContainEqual({
        player: testPlayerInfo.name,
        itemId: "test-item",
        craftSkillValue: skill,
      });
  });
}
