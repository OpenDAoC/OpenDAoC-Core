import { expect, test } from "@playwright/test";
import { installLauncherMocks } from "./support";

test.setTimeout(90_000);
test.use({ actionTimeout: 20_000 });

const snapshot = () => ({
  success: true,
  dummy: {
    id: "dummy-a",
    name: "Platedummy",
    level: 50,
    classId: "Armsman",
    className: "Armsman",
    realm: 1,
    armor: "Plate",
    health: 1628,
    maxHealth: 1628,
    mana: 0,
    maxMana: 0,
    endurance: 100,
    maxEndurance: 100,
    armorFactor: 100,
    absorption: 34,
    stats: {
      STR: 220,
      CON: 198,
      DEX: 185,
      QUI: 155,
      INT: 60,
      PIE: 60,
      EMP: 60,
      CHR: 60,
    },
    resists: {
      Crush: 26,
      Slash: 29,
      Thrust: 28,
      Body: 26,
      Cold: 26,
      Heat: 26,
      Energy: 26,
      Matter: 26,
      Spirit: 26,
    },
    damage: 0,
    hits: 0,
    kills: 3,
    dps: 0,
    resetRemainingMs: 0,
    canConfigure: true,
    lockReason: "",
  },
  armors: [
    "Cloth",
    "Leather",
    "Studded",
    "Chain",
    "Plate",
    "Reinforced",
    "Scale",
  ],
  classes: [
    { id: "Armsman", name: "Armsman", realm: 1 },
    { id: "Wizard", name: "Wizard", realm: 1 },
    { id: "Skald", name: "Skald", realm: 2 },
  ],
});

test("dummy panel shows live stats and applies armor, class, and reset actions", async ({
  page,
}) => {
  await installLauncherMocks(page);
  let response = snapshot();
  const readTimes: number[] = [];
  const changes: unknown[] = [];
  await page.route("http://localhost:5000/training-dummy**", async (route) => {
    if (route.request().method() === "POST") {
      const change = route.request().postDataJSON();
      changes.push(change);
      if (change.action === "armor") response.dummy.armor = change.value;
      if (change.action === "class") {
        response.dummy.classId = change.value;
        response.dummy.className = change.value;
        response.dummy.armor = "Cloth";
      }
      if (change.action === "reset") response.dummy.kills = 0;
    } else readTimes.push(Date.now());
    await route.fulfill({ json: response });
  });
  await page.goto("/btui/trainingdummy?mock=1&btuiHost=cef&dummyId=dummy-a", {
    waitUntil: "domcontentloaded",
  });
  await expect(
    page.getByRole("heading", { name: "Armsman", exact: true }),
  ).toBeVisible({ timeout: 30_000 });
  await expect(page.getByText("Resistances", { exact: true })).toBeVisible();
  await expect(page.getByText("Spirit", { exact: true })).toBeVisible();
  await expect(
    page.getByText("Ready to configure", { exact: true }),
  ).toBeVisible();
  const fits = await page
    .getByTestId("training-dummy-panel")
    .evaluate((el) =>
      [...el.querySelectorAll("main, aside")].every(
        (pane) => pane.scrollHeight <= pane.clientHeight,
      ),
    );
  expect(fits).toBe(true);
  await page.getByLabel("Dummy class").selectOption("Skald");
  await page.getByLabel("Class realm").selectOption("1");
  await expect(
    page.getByRole("button", { name: "Apply class" }),
  ).toBeDisabled();
  await page
    .getByTestId("training-dummy-panel")
    .screenshot({ path: "artifacts/training-dummy-panel.png" });
  const overflow = await page
    .getByTestId("training-dummy-panel")
    // Craft's frame art intentionally extends into its border. Check the
    // functional panes, rather than counting that decorative pseudo-element.
    .evaluate((el) =>
      [...el.querySelectorAll("main, aside")].some(
        (pane) => pane.scrollWidth > pane.clientWidth,
      ),
    );
  expect(overflow).toBe(false);
  await page.getByRole("button", { name: "Leather", exact: true }).click();
  await expect(
    page.getByRole("button", { name: "Leather", exact: true }),
  ).toHaveAttribute("aria-pressed", "true");
  expect(changes[0]).toEqual({
    dummyId: "dummy-a",
    action: "armor",
    value: "Leather",
  });
  await page.getByLabel("Dummy class").selectOption("Wizard");
  await page.getByRole("button", { name: "Apply class" }).click();
  await expect(
    page.getByRole("heading", { name: "Wizard", exact: true }),
  ).toBeVisible();
  await expect(
    page.getByRole("button", { name: "Cloth", exact: true }),
  ).toHaveAttribute("aria-pressed", "true");
  await page.getByRole("button", { name: "Reset practice" }).click();
  await expect(
    page.getByText("Practice results reset.", { exact: true }),
  ).toBeVisible();
  expect(changes).toHaveLength(3);
  await page.evaluate(() => {
    window.dispatchEvent(new Event("focus"));
    window.dispatchEvent(new Event("online"));
  });
  await expect
    .poll(() => readTimes.length, { timeout: 8000 })
    .toBeGreaterThanOrEqual(2);
  for (let i = 1; i < readTimes.length; i++) {
    // Allow small differences in network delivery versus browser request start.
    expect(readTimes[i] - readTimes[i - 1]).toBeGreaterThanOrEqual(4950);
  }
});

test("active fights lock controls and a stale selection hides dummy details", async ({
  page,
}) => {
  await installLauncherMocks(page);
  let stale = false;
  const response = snapshot();
  response.dummy.canConfigure = false;
  response.dummy.resetRemainingMs = 7000;
  response.dummy.lockReason =
    "Practice in progress. Stop attacking to unlock controls.";
  await page.route("http://localhost:5000/training-dummy**", (route) =>
    route.fulfill({
      json: stale
        ? {
            success: false,
            error:
              "Target this training dummy and stay within sight to view its controls.",
          }
        : response,
    }),
  );
  await page.goto("/btui/trainingdummy?mock=1&btuiHost=cef&dummyId=dummy-a", {
    waitUntil: "domcontentloaded",
  });
  await expect(page.getByText("Unlocks in 7s without damage")).toBeVisible({
    timeout: 20_000,
  });
  await expect(
    page.getByRole("button", { name: "Leather", exact: true }),
  ).toBeDisabled();
  await expect(
    page.getByRole("button", { name: "Reset practice" }),
  ).toBeDisabled();
  stale = true;
  await expect(
    page.getByRole("heading", { name: "Select your practice target" }),
  ).toBeVisible({ timeout: 8000 });
  await expect(
    page.getByRole("button", { name: "Leather", exact: true }),
  ).toHaveCount(0);
});

test("server rejection is shown without applying an optimistic armor change", async ({
  page,
}) => {
  await installLauncherMocks(page);
  await page.route("http://localhost:5000/training-dummy**", (route) =>
    route.fulfill({
      json:
        route.request().method() === "POST"
          ? { success: false, error: "A practice fight is in progress." }
          : snapshot(),
    }),
  );
  await page.goto("/btui/trainingdummy?mock=1&btuiHost=cef&dummyId=dummy-a", {
    waitUntil: "domcontentloaded",
  });
  await page.getByRole("button", { name: "Leather", exact: true }).click();
  await expect(page.getByRole("alert")).toHaveText(
    "A practice fight is in progress.",
  );
  await expect(
    page.getByRole("button", { name: "Plate", exact: true }),
  ).toHaveAttribute("aria-pressed", "true");
});
