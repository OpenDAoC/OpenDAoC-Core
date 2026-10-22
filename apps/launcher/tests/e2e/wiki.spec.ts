import { expect, test } from "@playwright/test";
import { installLauncherMocks } from "./support";

test("wiki searches body text and opens articles and wiki links inside the overlay", async ({
  page,
}, testInfo) => {
  test.setTimeout(120_000);
  await installLauncherMocks(page);
  const links = [
    { id: "potions", title: "Buff Potions", slug: "buff-potions" },
    { id: "alchemy", title: "Alchemy", slug: "alchemy" },
  ];
  await page.route("http://localhost:5000/wiki?**", async (route) => {
    const url = new URL(route.request().url());
    const selected = url.searchParams.get("page");
    const query = url.searchParams.get("q") ?? "";
    const body = selected
      ? {
          ...links.find((link) => link.id === selected),
          links,
          blocks: {
            [selected]: { type: "page", content: ["body", "link"] },
            body: {
              type: "text",
              properties: {
                title: [
                  [
                    selected === "potions"
                      ? "Buff potions last twenty minutes."
                      : "Alchemy makes potions.",
                  ],
                ],
              },
            },
            link: {
              type: "text",
              properties: {
                title: [["Read Alchemy", [["a", "/wiki/alchemy"]]]],
              },
            },
          },
        }
      : {
          results: links
            .filter(
              (link) =>
                !query ||
                query === "minutes" ||
                link.title.toLowerCase().includes(query.toLowerCase()),
            )
            .map((link) => ({
              ...link,
              snippet: "Buff potions last twenty minutes.",
              titleMatch: query !== "minutes",
            })),
          trending: [{ ...links[0], views: 4 }],
          indexing: false,
          loaded: 2,
          total: 2,
        };
    await route.fulfill({ json: body });
  });
  await page.goto("/btui/wiki?mock=1&btuiHost=cef");
  await expect(
    page.getByRole("heading", { name: /Trending wiki pages/ }),
  ).toBeVisible({ timeout: 60_000 });
  await page
    .getByRole("searchbox", { name: "Search the wiki" })
    .fill("minutes");
  await expect(
    page.getByText("Page content", { exact: true }).first(),
  ).toBeVisible();
  await page.screenshot({ path: testInfo.outputPath("wiki-search.png") });
  await page.getByRole("button", { name: /Buff Potions Page content/ }).click();
  await expect(
    page.getByRole("heading", { name: "Buff Potions", exact: true }),
  ).toBeVisible();
  await expect(
    page.getByText("Buff potions last twenty minutes.", { exact: true }),
  ).toBeVisible();
  await page.getByRole("link", { name: "Read Alchemy" }).click();
  await expect(
    page.getByRole("heading", { name: "Alchemy", exact: true }),
  ).toBeVisible();
  await page.getByRole("button", { name: "← Back", exact: true }).click();
  await expect(
    page.getByRole("heading", { name: "Buff Potions", exact: true }),
  ).toBeVisible();
  await page.screenshot({ path: testInfo.outputPath("wiki-article.png") });
  await page.getByRole("button", { name: "← Search", exact: true }).click();
  await expect(page.getByRole("searchbox")).toHaveValue("minutes");
});
