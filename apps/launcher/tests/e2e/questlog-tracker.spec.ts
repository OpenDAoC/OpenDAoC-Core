import { expect, test } from "@playwright/test";
import { installLauncherMocks } from "./support";

const quest = (
  id: number,
  name: string,
  extra: Record<string, unknown> = {},
) => ({
  id,
  name,
  description: "",
  category: "Side Quests",
  zone: "Cotswold",
  zoneId: 1,
  playerHas: true,
  isComplete: false,
  isFinished: false,
  finishType: 1,
  currentStepId: 1,
  recommendedLevel: 12,
  markers: [],
  optionalRewards: [],
  finalRewards: [],
  steps: [
    {
      id: id * 10 + 1,
      description: "Slay forest wolves",
      current: 3,
      max: 8,
      isComplete: false,
    },
    {
      id: id * 10 + 2,
      description: "Return to Elvar Ironhand",
      current: 0,
      max: 1,
      isComplete: false,
    },
  ],
  ...extra,
});

test("/questsview tracker lists quests, opens one in BTMap and has settings", async ({
  page,
  context,
}) => {
  test.setTimeout(90_000);
  await installLauncherMocks(page);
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
          quest(910001, "Wolves of Cotswold"),
          quest(910002, "The Lost Shipment", { isComplete: true }),
          quest(910003, "Bandit Trouble"),
        ],
      },
    }),
  );
  await page.setViewportSize({ width: 300, height: 520 });
  await page.goto("/btui/questlog?mock=1", { waitUntil: "domcontentloaded" });

  const title = page.getByRole("button", { name: /Wolves of Cotswold/ });
  await expect(title).toBeVisible();
  await expect(page.getByText("Ready to turn in")).toBeVisible();
  await expect(page.getByText("Slay forest wolves").first()).toBeVisible();

  // Only the header, quest names, settings and the resize corner are hit areas.
  const hitAreas = await page.locator("[data-bt-hit-area]").count();
  expect(hitAreas).toBe(5);

  // The name opens BTMap on that quest.
  const [mapPage] = await Promise.all([
    context.waitForEvent("page"),
    title.click(),
  ]);
  expect(mapPage.url()).toContain("/btui/map?sharedQuestId=910001");
  await mapPage.close();

  // Settings: hide objectives beyond the first and drop the progress bars.
  await page.getByRole("button", { name: "Quest tracker settings" }).click();
  await expect(page.getByText("Quests shown")).toBeVisible();
  await page.getByLabel("Show every objective").uncheck();
  await page.getByLabel("Show quests ready to turn in").uncheck();
  await page.getByRole("button", { name: "Done" }).click();
  await expect(page.getByText("Ready to turn in")).toHaveCount(0);
  await expect(page.getByText("Return to Elvar Ironhand")).toHaveCount(0);
});

// The in-game bridge crops a window to the opaque pixels of a frame and only
// measures again when the frame changes size. A tracker reloaded at its old
// size used to paint a header-only first frame (quests still loading), and the
// crop from it cut the tracker to its header for good.
test("in game the tracker marks both frame corners before its quests load", async ({
  page,
}) => {
  test.setTimeout(90_000);
  await installLauncherMocks(page);
  await page.routeWebSocket("**", (socket) => socket.close());
  await page.route("**/*", (route) => {
    const url = new URL(route.request().url());
    return url.hostname === "127.0.0.1" || url.hostname === "localhost"
      ? route.fallback()
      : route.fulfill({ body: "" });
  });
  // Never answer: the page has to mark its corners with nothing to list.
  await page.route("http://localhost:5000/quests/get", () => undefined);

  await page.goto("/btui/questlog?mock=1&btuiHost=cef", {
    waitUntil: "domcontentloaded",
  });
  await expect(page.locator(".quest-log-header")).toBeVisible();

  const corners = await page.evaluate(() => {
    const canvas = Array.from(document.querySelectorAll("canvas")).find(
      (element) => element.style.position === "fixed",
    );
    const context = canvas?.getContext("2d");
    if (!canvas || !context) return null;
    const alpha = (x: number, y: number) =>
      context.getImageData(x, y, 1, 1).data[3];
    return {
      topLeft: alpha(0, 0),
      bottomRight: alpha(canvas.width - 1, canvas.height - 1),
    };
  });
  expect(corners).not.toBeNull();
  expect(corners!.topLeft).toBeGreaterThanOrEqual(8);
  expect(corners!.bottomRight).toBeGreaterThanOrEqual(8);
});

// The in-game surface cannot grow past what it was allocated, so a long list
// used to ask for a size it never got and lose its bottom. It now stops at the
// player's max height and scrolls, by mouse wheel over the header.
test("in game a long tracker stops at its max height and scrolls", async ({
  page,
}) => {
  test.setTimeout(90_000);
  await installLauncherMocks(page);
  await page.routeWebSocket("**", (socket) => socket.close());
  await page.route("**/*", (route) => {
    const url = new URL(route.request().url());
    return url.hostname === "127.0.0.1" || url.hostname === "localhost"
      ? route.fallback()
      : route.fulfill({ body: "" });
  });
  const longQuest = (id: number) =>
    quest(id, `Long Quest ${id}`, {
      steps: [1, 2, 3, 4].map((n) => ({
        id: id * 10 + n,
        description: `Kill twelve of the enthralled silvier in Emain Macha ${n}`,
        current: 0,
        max: 12,
        isComplete: false,
      })),
    });
  await page.route("http://localhost:5000/quests/get", (route) =>
    route.fulfill({
      json: {
        quests: Array.from({ length: 10 }, (_, i) => longQuest(920001 + i)),
      },
    }),
  );
  await page.setViewportSize({ width: 300, height: 760 });
  await page.goto("/btui/questlog?mock=1&btuiHost=cef", {
    waitUntil: "domcontentloaded",
  });
  await expect(
    page.getByRole("button", { name: /Long Quest 920001/ }),
  ).toBeVisible();

  await page.getByRole("button", { name: "Quest tracker settings" }).click();
  await page
    .locator(".quest-log-settings input[type=range]")
    .first()
    .fill("10");
  await page.getByRole("button", { name: "Done" }).click();
  await expect(
    page.getByRole("button", { name: /Long Quest 920010/ }),
  ).toBeAttached();

  const overlay = page.locator(".quest-log-overlay");
  await expect
    .poll(async () => (await overlay.boundingBox())?.height ?? 0)
    .toBeLessThanOrEqual(500);
  const list = page.locator(".quest-log-list");
  const overflow = await list.evaluate(
    (element) => element.scrollHeight - element.clientHeight,
  );
  expect(overflow).toBeGreaterThan(100);

  const header = page.locator(".quest-log-header");
  const box = (await header.boundingBox())!;
  await page.mouse.move(box.x + 60, box.y + box.height / 2);
  await page.mouse.wheel(0, 200);
  await expect
    .poll(() => list.evaluate((element) => element.scrollTop))
    .toBeGreaterThan(0);

  // Quest names scrolled below the list take no clicks under it.
  const markedBelow = await page.evaluate(
    (bottom) => {
      const canvas = Array.from(document.querySelectorAll("canvas")).find(
        (element) => element.style.position === "fixed",
      );
      const context = canvas?.getContext("2d");
      if (!canvas || !context) return -1;
      const ratio = canvas.height / window.innerHeight;
      let marked = 0;
      for (let y = Math.ceil(bottom * ratio) + 1; y < canvas.height - 1; y++)
        if (context.getImageData(canvas.width - 1, y, 1, 1).data[3] >= 8)
          marked++;
      return marked;
    },
    (await overlay.boundingBox())!.y + (await overlay.boundingBox())!.height,
  );
  expect(markedBelow).toBe(0);
});
