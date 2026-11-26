import { expect, test } from "@playwright/test";
import { execFileSync } from "node:child_process";
import { installLauncherMocks } from "./support";

// Opt-in integration run using the exploration-bestiary seed character already in game.
test("live Kiki named discovery and Tome bestiary", async ({ page }) => {
  test.skip(!process.env.BT_ATLAS_KIKI_TOKEN);
  test.setTimeout(120000);
  const base = process.env.BT_ATLAS_KIKI_API!;
  const headers = {
    BT: process.env.BT_ATLAS_KIKI_TOKEN!,
    "content-type": "application/json",
  };
  const read = async () =>
    (
      await fetch(base + "/map/exploration-polygons", {
        method: "POST",
        headers,
        body: JSON.stringify({ zoneId: 1 }),
      })
    ).json();
  const action = (name: string) =>
    execFileSync(
      process.execPath,
      [
        process.env.BT_ATLAS_KIKI_CLI!,
        "seed",
        "do",
        "exploration-bestiary",
        "exploration-bestiary",
        name,
      ],
      { encoding: "utf8" },
    );
  const before = await read();
  expect(before.tomeUnlocked).toBe(false);
  expect(before.bestiary).toBeNull();
  await installLauncherMocks(page);
  await page.addInitScript(() =>
    localStorage.setItem("bt_icon_version", "old"),
  );
  await page.routeWebSocket("**", (socket) => socket.close());
  await page.route("http://localhost:5000/**", async (route) => {
    const req = route.request();
    const url = new URL(req.url());
    const response = await fetch(base + url.pathname + url.search, {
      method: req.method(),
      headers,
      body: req.postData() ?? undefined,
    });
    await route.fulfill({
      status: response.status,
      contentType: "application/json",
      body: await response.text(),
    });
  });
  await page.route("**/*", (route) =>
    ["localhost", "127.0.0.1"].includes(new URL(route.request().url()).hostname)
      ? route.fallback()
      : route.fulfill({ body: "" }),
  );
  await page.goto("/btui/map?mock=1&btuiHost=cef", {
    waitUntil: "domcontentloaded",
  });
  await page
    .getByRole("button", { name: /Exploration/ })
    .click({ timeout: 60000 });
  await expect(page.getByText(/Undiscovered nameds/)).toBeVisible();
  const unavailable = page
    .getByText("Undiscovered quests")
    .locator("..")
    .locator("strong");
  await expect
    .poll(async () => Number(await unavailable.textContent()))
    .toBeGreaterThan(0);
  const visibleQuestPins = await page.getByAltText("Quest available").count();
  action("Record a named kill");
  const killed = await read();
  expect(killed.tome.current).toBe(before.tome.current + 1);
  await page.getByRole("button", { name: "Bestiary" }).click();
  await expect(page.getByText(/Unlock this zone/)).toBeVisible();
  action("Use zone Tome");
  const after = await read();
  expect(after.tomeUnlocked).toBe(true);
  expect(after.namedMarkers.length).toBeGreaterThan(1);
  expect(after.missingNamedAreas).toHaveLength(0);
  const mob = after.bestiary.find(
    (m: any) => m.habitats.length && m.drops.length,
  );
  expect(mob).toBeTruthy();
  await page.evaluate(() =>
    document.dispatchEvent(new Event("visibilitychange")),
  );
  await expect
    .poll(() => page.getByAltText("Quest available").count())
    .toBeGreaterThan(visibleQuestPins);
  await expect
    .poll(() => page.getByAltText("Named monster").count())
    .toBeGreaterThan(0);
  await page.getByLabel("Creature").selectOption(mob.name);
  await expect(page.locator("[data-bestiary-heatmap]")).toBeVisible();
  await page.getByRole("button", { name: mob.drops[0], exact: true }).click();
  await expect(page.getByRole("heading", { name: /Dropped by/ })).toBeVisible();
});
