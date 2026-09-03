import { expect, test } from "@playwright/test";
import { installLauncherMocks } from "./support";

// A BTUI window is sized exactly to its frame and clips anything outside it, so
// a tooltip on a control in the corner has to slide fully back inside. See
// BT_TOOLTIP_ALIGN — rc-tooltip's stock config deliberately gives part of that
// slide back when the trigger is near the edge, which left the map's settings
// button (8px from the left) with a tooltip hanging off the window.
test("a tooltip on a corner control stays inside the window", async ({
  page,
}) => {
  await installLauncherMocks(page);
  await page.goto("/btui/map?mock=1&btuiHost=cef");

  // One-time icon style prompt covers the map until it is answered.
  await page.getByRole("button", { name: "Classic" }).click();

  const settings = page.getByRole("button", { name: "Map settings" });
  await settings.hover();

  const tip = page.locator(".rc-tooltip").first();
  await expect(tip).toBeVisible();

  const box = (await tip.boundingBox())!;
  const viewport = page.viewportSize()!;
  expect(box.width).toBeGreaterThan(0);
  expect(box.x).toBeGreaterThanOrEqual(0);
  expect(box.x + box.width).toBeLessThanOrEqual(viewport.width);
});
