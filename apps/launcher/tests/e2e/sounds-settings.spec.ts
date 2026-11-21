import { expect, test } from "@playwright/test";
import { installLauncherMocks } from "./support";

// SOUNDS_SCREENSHOT=<file.png> also saves a picture of the tab.
test("sounds settings show the weather volume sliders", async ({ page }) => {
  test.setTimeout(60_000);
  await installLauncherMocks(page);
  await page.addInitScript(() => {
    (
      window as typeof window & { __btuiWindowExtraData?: unknown }
    ).__btuiWindowExtraData = { category: "sounds" };
  });
  await page.goto("/btui/ingamesettings?mock=1&btuiHost=cef");

  const sliders = page.getByRole("slider");
  await expect(sliders).toHaveCount(5, { timeout: 20_000 });
  await expect(page.getByText("Weather", { exact: true })).toBeVisible();
  for (const title of [
    "Master volume",
    "Rain",
    "Rain on the roof",
    "Wind",
    "Thunder",
  ])
    await expect(page.getByText(title, { exact: true })).toBeVisible();
  // Defaults keep the weather sound as it was: master 70%, each sound 100%.
  await expect(sliders.nth(0)).toHaveValue("0.7");
  for (let i = 1; i < 5; ++i) await expect(sliders.nth(i)).toHaveValue("1");

  const shot = process.env.SOUNDS_SCREENSHOT;
  if (shot) await page.screenshot({ path: shot });

  await sliders.nth(4).fill("0.4");
  await expect(page.getByText("40%")).toBeVisible();
});
