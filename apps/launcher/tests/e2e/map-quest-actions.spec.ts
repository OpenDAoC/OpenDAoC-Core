import { expect, test, type Page } from "@playwright/test";
import { installLauncherMocks } from "./support";

const shotDir = process.env.QUEST_ACTIONS_SHOTS;
const shot = async (page: Page, name: string) => {
  if (shotDir)
    await page.screenshot({
      path: `${shotDir}/${name}.png`,
      clip: { x: 0, y: 0, width: 976, height: 641 },
    });
};

test("quest header keeps Link in chat and Abandon in one dropdown", async ({
  page,
}) => {
  test.setTimeout(90_000);
  await page.setViewportSize({ width: 976, height: 641 });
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
            id: 900002,
            name: "A Wolf in Wolf's Clothing",
            description:
              "Walk among the werewolf nobles of Myrkwood in a wolf-helm and come back with their tribute.",
            category: "Side Quests",
            storyline: "Realm Follies",
            zone: "Cotswold",
            zoneId: 1,
            playerHas: true,
            isComplete: false,
            isFinished: false,
            finishType: 1,
            currentStepId: 1,
            recommendedLevel: 20,
            steps: [
              {
                id: 1,
                description: "Talk to Sigvor to start the quest",
                current: 0,
                max: 1,
                isComplete: false,
              },
            ],
            markers: [],
            optionalRewards: [],
            finalRewards: [],
          },
        ],
      },
    }),
  );
  await page.goto("/btui/map?mock=1&btuiHost=cef", {
    waitUntil: "domcontentloaded",
  });
  await page.getByRole("button", { name: "Info", exact: true }).click();

  const toggle = page.getByRole("button", { name: "Quest actions" });
  await expect(toggle).toBeVisible();
  // The old standalone controls are gone from the panel.
  await expect(page.getByRole("button", { name: "Link in chat" })).toHaveCount(
    0,
  );
  await expect(page.getByText("Abandon", { exact: true })).toHaveCount(0);
  await shot(page, "quest-actions-closed");

  await toggle.click();
  const menu = page.getByRole("menu");
  await expect(menu.getByRole("menuitem")).toHaveText([
    "Link in chat",
    "Abandon",
  ]);
  await shot(page, "quest-actions-open");

  await menu.getByRole("menuitem", { name: "Abandon" }).click();
  await expect(menu).toHaveCount(0);
  await expect(page.getByText("Abandon Quest", { exact: true })).toBeVisible();
  await shot(page, "quest-actions-abandon-confirm");
});
