import { expect, test } from "@playwright/test";
import { installLauncherMocks } from "./support";

for (const width of [366, 1280]) {
  test(`chest comparisons fit a ${width}px viewport`, async ({ page }) => {
    test.setTimeout(60_000);
    await page.setViewportSize({ width, height: 600 });
    await installLauncherMocks(page);
    await page.routeWebSocket("**", (socket) => socket.close());
    const item = {
      id_nb: "chest-ring",
      objectId: "chest-ring",
      name: "Chest Ring",
      model: 101,
      item_type: 35,
      object_type: 0,
      level: 50,
      quality: 100,
      utility: 30,
      // Enough details to exercise scrolling when three cards stack.
      bonus1: 10,
      bonus1Type: 1,
      bonus2: 10,
      bonus2Type: 2,
      bonus3: 10,
      bonus3Type: 3,
      bonus4: 10,
      bonus4Type: 4,
      bonus5: 10,
      bonus5Type: 5,
      bonus6: 10,
      bonus6Type: 6,
    };
    await page.route("**/inventory/equipped", (route) =>
      route.fulfill({
        json: {
          items: [35, 36].map((slot) => ({
            ...item,
            objectId: `equipped-${slot}`,
            name: `Equipped Ring ${slot}`,
            slot,
          })),
        },
      }),
    );
    await page.addInitScript((item) => {
      (window as any).__btuiWindowExtraData = {
        chestId: "test-chest",
        chestName: "Treasure Chest",
        locked: false,
        alreadyLooted: false,
        items: [item],
      };
    }, item);
    // No geometry is supplied, exercising the in-window fallback also used
    // by desktop companions. In-game geometry uses the separate overlay.
    await page.goto("/btui/lootchest?btuiHost=cef", {
      waitUntil: "domcontentloaded",
    });
    const choice = page.getByRole("button", { name: /Chest Ring/ });
    await expect(choice).toBeVisible({ timeout: 20_000 });
    await choice.locator(".bg-cover").hover();
    const tooltip = page.getByRole("tooltip");
    await expect(
      tooltip.getByText("Equipped Ring 36", { exact: true }),
    ).toBeVisible();
    const cards = tooltip.locator(".grid > div");
    await expect(cards).toHaveCount(3);
    const bounds = await cards.evaluateAll((nodes) =>
      nodes.map((node) => {
        const rect = node.getBoundingClientRect();
        return { left: rect.left, right: rect.right, top: rect.top };
      }),
    );
    for (const card of bounds) {
      expect(card.left).toBeGreaterThanOrEqual(0);
      expect(card.right).toBeLessThanOrEqual(width);
    }
    if (width === 366) {
      expect(bounds[1].top).toBeGreaterThan(bounds[0].top);
      expect(bounds[2].top).toBeGreaterThan(bounds[1].top);
      const scroller = tooltip.locator(".overflow-y-auto");
      await scroller.hover();
      await page.mouse.wheel(0, 2000);
      await expect
        .poll(() => scroller.evaluate((node) => node.scrollTop))
        .toBeGreaterThan(0);
      await expect(
        tooltip.getByText("Hovered", { exact: true }),
      ).toBeInViewport();
    } else {
      expect(bounds[1].top).toBe(bounds[0].top);
      expect(bounds[2].top).toBe(bounds[0].top);
    }
  });
}
