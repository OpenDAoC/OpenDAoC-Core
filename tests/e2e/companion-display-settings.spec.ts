import { expect, test } from "@playwright/test";
import { installLauncherMocks } from "./support";

test("interface settings expose companion display mode", async ({ page }) => {
  test.setTimeout(60_000);
  await installLauncherMocks(page);
  await page.addInitScript(() => {
    (
      window as typeof window & { __btuiWindowExtraData?: unknown }
    ).__btuiWindowExtraData = { category: "interface" };
  });
  await page.goto("/btui/ingamesettings?mock=1&btuiHost=cef");

  const location = page.getByLabel("BTUI location");
  await expect(location).toBeVisible({ timeout: 20_000 });
  await expect(location).toContainText("Inside DAoC");
  await expect(
    page.getByText("Experimental: Companion display currently has known bugs."),
  ).not.toBeVisible();

  await location.click();
  await page.getByRole("option", { name: "Companion display" }).click();

  await expect(
    page.getByText("Experimental: Companion display currently has known bugs."),
  ).toBeVisible();
  await expect(
    page.getByText("Changes apply on the next game launch."),
  ).toBeVisible();
});
