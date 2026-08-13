import { expect, test } from "@playwright/test";
import { installLauncherMocks } from "./support";

test("launcher renders at desktop and compact sizes", async ({ page }) => {
  await installLauncherMocks(page);
  await page.goto("/");
  await expect(page.locator("#root")).not.toBeEmpty();

  await page.setViewportSize({ width: 760, height: 560 });
  await expect(page.locator("#root")).not.toBeEmpty();
});

test("a stale token produces a controlled HTTP error", async ({ page }) => {
  await installLauncherMocks(page);
  await page.route("http://localhost:5000/player-info", (route) =>
    route.fulfill({
      status: 401,
      contentType: "text/plain",
      body: "Unauthorized",
    }),
  );
  await page.goto("/btui/character?mock=1&btuiHost=cef");
  await expect(page.locator("#root")).toBeAttached();
});
