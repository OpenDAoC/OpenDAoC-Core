import { expect, test } from "@playwright/test";
import { installLauncherMocks } from "./support";

for (const category of ["Side Quests", "Mob Tasks"]) {
  test(`${category} completion stays reachable when BTMap is resized`, async ({
    page,
  }) => {
    test.setTimeout(90_000);
    await installLauncherMocks(page);
    await page.addInitScript(() =>
      localStorage.setItem("bt_icon_version", "old"),
    );
    await page.routeWebSocket("**", (socket) => socket.close());
    await page.route("**/*", (route) => {
      const url = new URL(route.request().url());
      return url.hostname === "127.0.0.1" || url.hostname === "localhost"
        ? route.fallback()
        : route.fulfill({ body: "" });
    });
    await page.route("http://localhost:5000/quests/get", (route) =>
      route.fulfill({
        json: {
          quests: [
            {
              id: 900001,
              name: "Resize regression quest",
              description: "A completed quest with rewards ready to collect.",
              category,
              zone: "Cotswold",
              zoneId: 1,
              playerHas: true,
              isComplete: true,
              isFinished: false,
              finishType: 1,
              currentStepId: 1,
              recommendedLevel: 50,
              steps: [
                {
                  id: 1,
                  description: "Complete the objective",
                  current: 1,
                  max: 1,
                  isComplete: true,
                },
              ],
              markers: [],
              optionalRewards: [],
              finalRewards: Array.from({ length: 30 }, (_, i) => ({
                id: `reward-${i}`,
                name: `Reward ${i}`,
                icon: 1,
                model: 1,
                itemType: 0,
              })),
            },
          ],
        },
      }),
    );
    await page.goto("/btui/map?mock=1&btuiHost=cef", {
      waitUntil: "domcontentloaded",
    });
    await page.getByRole("button", { name: "Info", exact: true }).click();
    const finish = page.getByRole("button", {
      name: "Finish Quest",
      exact: true,
    });
    await expect(finish).toBeVisible();

    for (const scale of [1, 0.5, 0.75, 1.5, 1]) {
      await page.setViewportSize({
        width: Math.round(976 * scale),
        height: Math.round(641 * scale),
      });
      await expect(finish).toBeInViewport({ ratio: 1 });
      const textLayout = await finish.evaluate((button) => {
        const range = document.createRange();
        range.selectNodeContents(button);
        return {
          lineRects: range.getClientRects().length,
          whiteSpace: getComputedStyle(button).whiteSpace,
        };
      });
      expect(textLayout.whiteSpace).toBe("nowrap");
      expect(textLayout.lineRects).toBe(1);
      await finish.click({ trial: true });
    }
    await page.getByText("Reward 29", { exact: true }).scrollIntoViewIfNeeded();
    await expect(page.getByText("Reward 29", { exact: true })).toBeInViewport({
      ratio: 1,
    });
    const completion = page.waitForRequest((request) =>
      request.url().endsWith("/quests/finish"),
    );
    await finish.click();
    expect((await completion).postDataJSON()).toEqual({
      questId: 900001,
      selectedOptionalRewards: [],
      newSystem: true,
    });
  });
}
