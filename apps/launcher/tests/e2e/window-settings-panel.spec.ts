import { expect, test } from "@playwright/test";
import { installLauncherMocks } from "./support";

/**
 * The settings panel's rows have to fit the surface it is drawn on.
 *
 * Its body is a flex column in a window of fixed height, and a flex column that
 * comes to more than it has does not scroll — it shrinks its items. So an
 * overflow of a few pixels shows up as text clipped somewhere in the panel
 * rather than as anything obviously wrong, and adding a row or a font size is
 * exactly the kind of change that causes one. This measures the layout instead
 * of trusting arithmetic about it.
 *
 * Measurements are in layout pixels (offsetHeight), not client rectangles: the
 * surface is drawn through a CSS transform, and a browser sizes it to the
 * viewport, so getBoundingClientRect here reports scaled values.
 */

const TARGET = {
  windowKey: "PositiveEffects",
  title: "Positive Effects",
  link: {
    label: "Effects Settings",
    windowName: "InGameSettings",
    extraData: { category: "effects" },
  },
};

const measurePanel = async (
  page: import("@playwright/test").Page,
  target: unknown,
) => {
  await page.setViewportSize({ width: 800, height: 800 });
  await installLauncherMocks(page);
  await page.addInitScript((payload) => {
    (
      window as unknown as { __btuiWindowExtraData: unknown }
    ).__btuiWindowExtraData = payload;
  }, target);
  await page.goto("/btui/window-settings?mock=1&btuiHost=cef");

  const column = page.locator("#mainBTUI .flex.h-full.flex-col").first();
  await expect(column).toBeVisible();

  return column.evaluate((element) => {
    const children = [...element.children] as HTMLElement[];
    const style = getComputedStyle(element);
    const padding =
      parseFloat(style.paddingTop) + parseFloat(style.paddingBottom);
    const gaps = parseFloat(style.rowGap) * (children.length - 1);
    const content = children.reduce(
      (sum, child) => sum + child.offsetHeight,
      0,
    );
    const title = children[0];
    return {
      available: element.clientHeight - padding,
      needed: content + gaps,
      overflow: element.scrollHeight - element.clientHeight,
      titleHeight: title.offsetHeight,
      titleScrollHeight: title.scrollHeight,
      titleText: (title.textContent ?? "").trim(),
    };
  });
};

test("the window settings panel fits the surface it is drawn on", async ({
  page,
}) => {
  // The tallest the panel gets: a target that also offers a way on to its own
  // richer settings, which is one extra row.
  const panel = await measurePanel(page, TARGET);

  expect(panel.needed).toBeLessThanOrEqual(panel.available);
  expect(panel.overflow).toBeLessThanOrEqual(0);
  // The title is the row that shows a squeeze first, and the one whose whole
  // job is to say which window is being configured.
  expect(panel.titleText).toBe(TARGET.title);
  expect(panel.titleHeight).toBeGreaterThanOrEqual(panel.titleScrollHeight);
});

test("the window settings panel fits a target with no settings link", async ({
  page,
}) => {
  const panel = await measurePanel(page, {
    windowKey: "Inventory",
    title: "Inventory",
  });

  expect(panel.needed).toBeLessThanOrEqual(panel.available);
  expect(panel.overflow).toBeLessThanOrEqual(0);
  expect(panel.titleText).toBe("Inventory");
});
