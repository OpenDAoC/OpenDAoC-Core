import { expect, test } from "@playwright/test";
import { installLauncherMocks } from "./support";

test("Exploration fog and Tome bestiary", async ({ page }) => {
  test.setTimeout(90000);
  await installLauncherMocks(page);
  await page.addInitScript(() =>
    localStorage.setItem("bt_icon_version", "old"),
  );
  await page.routeWebSocket("**", (socket) => socket.close());
  await page.route("**/quests/catalog", (route) =>
    route.fulfill({
      json: {
        quests: [12000, 50000].map((x, i) => ({
          id: 9100 + i,
          name: "Field quest " + i,
          category: "Epic",
          description: "Speak to the scout.",
          recommendedLevel: 50,
          steps: [],
          markers: [
            {
              id: "quest_" + i,
              name: "Field quest " + i,
              zoneId: 1,
              type: "QuestAccept",
              x,
              y: 12000,
              z: 0,
            },
          ],
        })),
      },
    }),
  );
  let unlocked = false;
  const habitats = [{ x: 20480, y: 20480 }];
  await page.route("**/map/exploration-polygons", (route) =>
    route.fulfill({
      json: {
        success: true,
        tomeUnlocked: unlocked,
        polygons: [
          {
            npcId: "area-a",
            name: "Hills",
            points: [],
            cx: 20000,
            cy: 20000,
            progress: { missing: [{ type: "Named", name: "Watcher" }] },
            tooltip: { quests: {}, monsters: {} },
          },
        ],
        bestiary: unlocked
          ? [
              { name: "Water beetle", habitats, drops: ["Amber"] },
              { name: "Marsh beetle", habitats, drops: ["Amber"] },
              { name: "Pond skater", habitats, drops: [] },
            ]
          : null,
      },
    }),
  );
  await page.route("**/*", (route) =>
    ["localhost", "127.0.0.1"].includes(new URL(route.request().url()).hostname)
      ? route.fallback()
      : route.fulfill({ body: "" }),
  );
  await page.goto("/btui/map?mock=1&btuiHost=cef", {
    waitUntil: "domcontentloaded",
  });
  // The white discovery-hint mist is gone, and so is its toggle.
  await page
    .getByRole("button", { name: /Exploration/ })
    .click({ timeout: 60000 });
  await expect(page.locator("[data-fog-bank]")).toHaveCount(0);
  await expect(page.getByRole("button", { name: "Discovery fog" })).toHaveCount(
    0,
  );
  await expect(
    page.getByText("Undiscovered nameds").locator("..").getByText("1"),
  ).toBeVisible();
  const questCount = page.getByText("Undiscovered quests").locator("..");
  await expect(questCount).toContainText("2");
  await expect(page.getByAltText("Quest available")).toHaveCount(0);
  await page.evaluate(() =>
    window.dispatchEvent(
      new CustomEvent("btwebsocketmessage", {
        detail: {
          Type: 12,
          Data: [
            {
              id: "player",
              type: "MainPlayer",
              name: "Test Hero",
              zoneId: 1,
              x: 12000,
              y: 12000,
              z: 0,
            },
          ],
        },
      }),
    ),
  );
  await expect(questCount).toContainText("1");
  await expect(page.getByAltText("Quest available")).toHaveCount(1);
  await page.getByRole("button", { name: "Bestiary" }).click();
  await expect(page.getByText(/Unlock this zone/)).toBeVisible();
  unlocked = true;
  await page.evaluate(() =>
    document.dispatchEvent(new Event("visibilitychange")),
  );
  await expect(page.getByAltText("Quest available")).toHaveCount(2);
  await page.getByLabel("Creature").selectOption("Water beetle");
  await expect(page.locator("[data-bestiary-heatmap]")).toBeVisible();
  await page.getByRole("button", { name: "Amber", exact: true }).click();
  await page.getByRole("button", { name: "Marsh beetle", exact: true }).click();
  await expect(page.getByLabel("Creature")).toHaveValue("Marsh beetle");
  await page.getByLabel("Creature").selectOption("Pond skater");
  await expect(page.getByText("No recorded drops.")).toBeVisible();
});
