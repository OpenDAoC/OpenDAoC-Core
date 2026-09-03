import { expect, test } from "@playwright/test";
import { installLauncherMocks } from "./support";

test("launcher renders at desktop and compact sizes", async ({ page }) => {
  await installLauncherMocks(page);
  await page.goto("/");
  // The launcher route is the first test that loads the large, lazy Login
  // graph. A cold Vite transform on Windows can exceed Playwright's 5 s
  // assertion default even though the production bundle is already compiled.
  await expect(page.locator("#root")).not.toBeEmpty({ timeout: 20_000 });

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
