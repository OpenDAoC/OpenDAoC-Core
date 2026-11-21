import { expect, test, type Page } from "@playwright/test";
import { installLauncherMocks } from "./support";

// Set MAP_FOG_SHOTS to a folder to save screenshots of the fog for review.
const shotDir = process.env.MAP_FOG_SHOTS;
const shot = async (page: Page, name: string) => {
  if (shotDir)
    await page.screenshot({
      path: `${shotDir}/${name}.png`,
      clip: { x: 0, y: 0, width: 976, height: 641 },
    });
};

const GRID = 128;
const ZONE = 65536;
const RADIUS = 4000;

/** Same reveal rule as mapFog.ts / MapFogGrid.cs, for a walked path. */
function walkedGrid(path: [number, number][]): string {
  const cells = new Uint8Array((GRID * GRID) / 8);
  const cell = ZONE / GRID;
  const rows = Math.floor(RADIUS / cell);
  const stamp = (x: number, y: number) => {
    const cx = Math.floor((x * GRID) / ZONE);
    const cy = Math.floor((y * GRID) / ZONE);
    for (let dy = -rows; dy <= rows; dy++) {
      const half = Math.floor(
        Math.sqrt(RADIUS * RADIUS - dy * cell * (dy * cell)) / cell + 1e-9,
      );
      for (let dx = -half; dx <= half; dx++) {
        const gx = cx + dx;
        const gy = cy + dy;
        if (gx < 0 || gy < 0 || gx >= GRID || gy >= GRID) continue;
        const i = gy * GRID + gx;
        cells[i >> 3] |= 1 << (i & 7);
      }
    }
  };
  for (let p = 0; p + 1 < path.length; p++) {
    const [x0, y0] = path[p];
    const [x1, y1] = path[p + 1];
    const steps = Math.ceil(Math.hypot(x1 - x0, y1 - y0) / 200);
    for (let s = 0; s <= steps; s++)
      stamp(x0 + ((x1 - x0) * s) / steps, y0 + ((y1 - y0) * s) / steps);
  }
  return Buffer.from(cells).toString("base64");
}

const trail: [number, number][] = [
  [9000, 56000],
  [14000, 50500],
  [17500, 44000],
  [24000, 41000],
  [28500, 35500],
  [33000, 33000],
  [39000, 34500],
  [44000, 30000],
  [47000, 23500],
  [52500, 20500],
];
const branch: [number, number][] = [
  [33000, 33000],
  [31000, 26000],
  [26000, 21000],
  [21500, 17000],
];

test("BT Map fog clears along the walked trail", async ({ page }) => {
  test.setTimeout(90_000);
  await page.setViewportSize({ width: 976, height: 641 });
  await installLauncherMocks(page);
  await page.addInitScript(() =>
    localStorage.setItem("bt_icon_version", "old"),
  );
  await page.routeWebSocket("**", (socket) => socket.close());
  await page.route("**/*", (route) => {
    const url = new URL(route.request().url());
    // The zone picture is a public static file; it makes the screenshots meaningful.
    const local = url.hostname === "127.0.0.1" || url.hostname === "localhost";
    const mapPicture =
      Boolean(shotDir) && url.pathname.startsWith("/maps/zone");
    return local || mapPicture ? route.fallback() : route.fulfill({ body: "" });
  });

  let cells = walkedGrid(trail);
  let fogRequests = 0;
  await page.route("http://localhost:5000/map/fog", (route) => {
    fogRequests++;
    return route.fulfill({
      json: {
        success: true,
        zoneId: 1,
        gridSize: GRID,
        zoneWidth: ZONE,
        zoneHeight: ZONE,
        revealRadius: RADIUS,
        cells,
        enabled: true,
      },
    });
  });

  await page.goto("/btui/map?mock=1&btuiHost=cef", {
    waitUntil: "domcontentloaded",
  });
  const fog = page.getByTestId("map-fog-layer");
  await expect(fog).toBeVisible({ timeout: 60_000 });
  await expect.poll(() => fogRequests).toBeGreaterThan(0);

  // The trail is clear and the far corner is still fogged.
  const alphaAt = (x: number, y: number) =>
    fog.evaluate(
      (canvas: HTMLCanvasElement, [gx, gy]) => {
        const ctx = canvas.getContext("2d")!;
        const scale = canvas.width / 588;
        const px = Math.round(((gx / 65536) * 588 * scale) | 0);
        const py = Math.round(((gy / 65536) * 588 * scale) | 0);
        return ctx.getImageData(px, py, 1, 1).data[3];
      },
      [x, y],
    );
  await expect
    .poll(() => alphaAt(33000, 33000), { timeout: 5000 })
    .toBeLessThan(4);
  expect(await alphaAt(60000, 60000)).toBeGreaterThan(180);
  await page.waitForTimeout(1200);
  await shot(page, "fog-trail");

  // A later visit brings the branch path; it fades in.
  cells = walkedGrid([...trail, ...branch]);
  await page.evaluate(() =>
    document.dispatchEvent(new Event("visibilitychange")),
  );
  await expect
    .poll(() => alphaAt(21500, 17000), { timeout: 5000 })
    .toBeLessThan(4);
  await page.waitForTimeout(400);
  await shot(page, "fog-branch-mid-fade");
  await page.waitForTimeout(1200);
  await shot(page, "fog-branch");
});
