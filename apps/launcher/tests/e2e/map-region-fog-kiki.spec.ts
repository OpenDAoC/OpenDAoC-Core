import { expect, test } from "@playwright/test";
import { mkdirSync, readFileSync } from "node:fs";
import { installLauncherMocks } from "./support";

// Opt-in run against a live Kiki env with the zone-fog seed character in game:
//   BT_FOG_KIKI_API=http://127.0.0.1:<api port> BT_FOG_KIKI_TOKEN=<login token>
//   BT_FOG_ZONES=100,0,200 (default 100) MAP_FOG_SHOTS=<folder for screenshots>
test("live Kiki BT Map region fog", async ({ page }) => {
  test.skip(!process.env.BT_FOG_KIKI_TOKEN);
  test.setTimeout(180000);
  const base = process.env.BT_FOG_KIKI_API!;
  const headers = {
    BT: process.env.BT_FOG_KIKI_TOKEN!,
    "content-type": "application/json",
  };
  const zones = (process.env.BT_FOG_ZONES ?? "100").split(",").map(Number);
  const shots = process.env.MAP_FOG_SHOTS;
  const zoneNames: Record<number, string> = Object.fromEntries(
    JSON.parse(readFileSync("src/data/zone_data.json", "utf8")).map(
      (z: { ZoneID: number; ZoneName: string }) => [z.ZoneID, z.ZoneName],
    ),
  );
  if (shots) mkdirSync(shots, { recursive: true });

  page.on("console", (m) => {
    if (m.text().includes("[Map]")) console.log("browser:", m.text());
  });
  await installLauncherMocks(page);
  await page.addInitScript(() => {
    localStorage.setItem("bt_icon_version", "old");
  });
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
  await page.route("**/*", (route) => {
    const url = new URL(route.request().url());
    // Local app, plus the public zone map art so screenshots show the land under the fog.
    return ["localhost", "127.0.0.1"].includes(url.hostname) ||
      url.href.startsWith("https://blackthorn-daoc.com/maps/")
      ? route.fallback()
      : route.fulfill({ body: "" });
  });
  await page.goto("/btui/map?mock=1&btuiHost=cef", {
    waitUntil: "domcontentloaded",
  });

  for (const zoneId of zones) {
    const live = await (
      await fetch(base + "/map/fog", {
        method: "POST",
        headers,
        body: JSON.stringify({ zoneId }),
      })
    ).json();
    expect(live.enabled).toBe(true);
    live.zoneName = zoneNames[zoneId];
    expect(live.regionCount).toBeGreaterThanOrEqual(25);
    expect(live.regionCount).toBeLessThanOrEqual(30);

    // Pick the zone in the map's own zone menu (the character's realm).
    const zoneName = live.zoneName as string;
    const picker = page
      .locator("button[id^='headlessui-menu-button']")
      .filter({ has: page.locator("span.whitespace-nowrap") });
    await picker.click({ timeout: 60000 });
    await page.getByRole("menuitem", { name: zoneName, exact: true }).click();
    await expect(picker).toContainText(zoneName);
    const fog = page.locator("[data-map-fog]");
    await expect(fog).toHaveAttribute(
      "data-fog-regions",
      String(live.regionCount),
      { timeout: 60000 },
    );
    await expect(fog).toHaveAttribute(
      "data-fog-revealed",
      String(live.revealed.length),
    );
    await expect(fog.locator("mask path")).toHaveCount(live.revealed.length);
    if (shots) {
      await page.mouse.move(0, 0); // no hover outline
      await page.waitForTimeout(800); // map tiles
      const box = await fog.evaluate((svg) => {
        const r = svg.parentElement!.getBoundingClientRect();
        return { x: r.x, y: r.y, width: r.width, height: r.height };
      });
      await page.screenshot({
        path: `${shots}/zone-${zoneId}.png`,
        clip: box.width > 100 ? box : undefined,
      });

      // A second picture with every region's outline drawn over the fog.
      const shapes = await (
        await fetch(base + "/map/fog", {
          method: "POST",
          headers,
          body: JSON.stringify({ zoneId, regions: true }),
        })
      ).json();
      await fog.evaluate((svg, regions) => {
        // The mask paths are already projected: recover the zone -> pixel transform from one of them.
        const path = svg.querySelector("mask path") as SVGPathElement;
        const first = regions.find(
          (r: any) => r.id === Number(path?.dataset.region),
        );
        const numbers = (
          (path?.getAttribute("d") ?? "").match(/-?\d+(\.\d+)?/g) ?? []
        ).map(Number);
        const ring = (first ?? regions[0]).rings[0];
        let a = 0,
          b = 1;
        for (let i = 1; i < ring.length; i++)
          if (
            Math.abs(ring[i][0] - ring[0][0]) >
            Math.abs(ring[b][0] - ring[a][0])
          )
            b = i;
        // Nothing revealed yet: the zone fills the 588 px map.
        const sx = path
          ? (numbers[b * 2] - numbers[0]) / (ring[b][0] - ring[0][0])
          : 588 / 65536;
        const ox = path ? numbers[0] - ring[0][0] * sx : 0;
        const oy = path ? numbers[1] - ring[0][1] * sx : 0;
        const ns = "http://www.w3.org/2000/svg";
        const outline = document.createElementNS(ns, "svg");
        outline.setAttribute("data-region-outlines", "");
        outline.setAttribute("width", "588");
        outline.setAttribute("height", "588");
        outline.setAttribute(
          "style",
          "position:absolute;top:0;left:0;z-index:90;pointer-events:none",
        );
        for (const r of regions) {
          const p = document.createElementNS(ns, "path");
          p.setAttribute(
            "d",
            r.rings
              .map(
                (ring: number[][]) =>
                  ring
                    .map(
                      ([x, y], i) =>
                        `${i ? "L" : "M"}${x * sx + ox} ${y * sx + oy}`,
                    )
                    .join("") + "Z",
              )
              .join(""),
          );
          p.setAttribute("fill", "none");
          p.setAttribute("fill-rule", "evenodd");
          p.setAttribute(
            "stroke",
            r.kind === "town" ? "#f5c542" : "rgba(255,255,255,0.75)",
          );
          p.setAttribute("stroke-width", r.kind === "town" ? "2" : "1.2");
          outline.appendChild(p);
        }
        svg.parentElement!.appendChild(outline);
      }, shapes.regions);
      await page.screenshot({
        path: `${shots}/zone-${zoneId}-outlines.png`,
        clip: box.width > 100 ? box : undefined,
      });
      await page.evaluate(() =>
        document
          .querySelectorAll("[data-region-outlines]")
          .forEach((e) => e.remove()),
      );

      // Hovering the map shows the territory under the cursor (not an exploration cell).
      const territory = page
        .locator("[data-territory]")
        .nth(Math.floor(live.regionCount / 2));
      await territory.hover({ force: true });
      const card = page.locator("[data-territory-card]");
      await expect(card).toBeVisible();
      await expect(card).toContainText("Monster threat");
      await expect(page.locator("[data-territory-hover]")).toHaveCount(1);
      await page.screenshot({ path: `${shots}/zone-${zoneId}-hover.png` });
      await page.mouse.move(0, 0);

      // The Exploration tab: charted regions and the completion bonus.
      await page
        .getByRole("button", { name: /Exploration/ })
        .first()
        .click();
      const charted = page.locator("[data-map-charted]");
      await expect(charted).toContainText(
        `${live.revealed.length} / ${live.regionCount}`,
      );
      // The Territories card shows the reward, or that it was received.
      await expect(charted).toContainText(
        live.completionRewarded
          ? "Completion reward received."
          : "Rewards for charting the zone",
      );
      await page.mouse.move(0, 0);
      await page.waitForTimeout(400);
      await page.screenshot({ path: `${shots}/zone-${zoneId}-panel.png` });

      // The Veil Dust in the reward explains itself on mouseover.
      if (!live.completionRewarded && live.bonus?.veilDust) {
        await page.locator("[data-map-charted-dust]").hover();
        await expect(
          page.locator("[data-map-charted-dust-tooltip]"),
        ).toContainText(`${live.bonus.veilDust} for charting every territory`);
        await page.waitForTimeout(500); // the tooltip fades in
        await page.screenshot({ path: `${shots}/zone-${zoneId}-dust.png` });
        await page.mouse.move(0, 0);
      }
    }
  }
});
