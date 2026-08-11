import { spawn } from "node:child_process";
import { mkdir } from "node:fs/promises";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { chromium } from "playwright";

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const launcherRoot = path.resolve(__dirname, "..");
const blackthornRoot = path.resolve(launcherRoot, "..");
const outputRoot = path.join(
  blackthornRoot,
  "videogen",
  "public",
  "screenshots",
  "gear-lfg",
);
const port = Number(process.env.BTUI_CAPTURE_PORT ?? 5189);
const baseUrl = `http://127.0.0.1:${port}`;

const corsHeaders = {
  "access-control-allow-origin": "*",
  "access-control-allow-headers": "BT, Content-Type",
  "access-control-allow-methods": "GET, POST, OPTIONS",
};

let serverStartFailed = false;

const startServer = () => {
  const env = {
    ...process.env,
    VITE_LAUNCHER_ENVIRONMENT: "local",
    VITE_SERVER_API_URL: "http://localhost:5000",
    VITE_SERVER_GAME_IP: "localhost",
    VITE_SERVER_WS_URL: "ws://localhost:5001",
  };

  return spawn(
    process.platform === "win32" ? "cmd.exe" : "npx",
    process.platform === "win32"
      ? [
          "/d",
          "/s",
          "/c",
          `npx vite --host 127.0.0.1 --port ${port} --strictPort`,
        ]
      : ["vite", "--host", "127.0.0.1", "--port", String(port), "--strictPort"],
    {
      cwd: launcherRoot,
      env,
      stdio: ["ignore", "pipe", "pipe"],
    },
  );
};

const stopServer = (server) => {
  if (!server.pid) return;
  if (process.platform === "win32") {
    spawn("taskkill", ["/pid", String(server.pid), "/T", "/F"], {
      stdio: "ignore",
    });
    return;
  }
  server.kill("SIGTERM");
};

const waitForServer = async () => {
  const deadline = Date.now() + 30000;
  while (Date.now() < deadline) {
    if (serverStartFailed)
      throw new Error(`Vite failed to start on port ${port}`);
    try {
      const response = await fetch(baseUrl);
      if (response.ok) return;
    } catch {}
    await new Promise((resolve) => setTimeout(resolve, 350));
  }
  throw new Error(`Vite dev server did not respond at ${baseUrl}`);
};

const item = (overrides) => ({
  id_nb: "hillcats_wrath",
  objectId: "hillcats_wrath",
  name: "Hillcat's Wrath",
  model: 6,
  price: 0,
  secondsSinceList: 0,
  count: 1,
  level: 11,
  isTradable: true,
  object_type: 11,
  item_type: 12,
  hand: 0,
  dps_af: 35,
  spd_abs: 30,
  conditionPercent: 100,
  quality: 95,
  utility: 13,
  bonus1: 4,
  bonus1Type: 1,
  bonus2: 3,
  bonus2Type: 10,
  ...overrides,
});

const playerInfo = {
  isValid: true,
  name: "Aldric",
  level: 50,
  realm: 1,
  classId: 2,
  className: "Paladin",
  craftSkill: "Armorcrafting",
  craftSkillValue: 1000,
  craftSkills: {},
  zoneId: 1,
  zoneName: "Camelot Hills",
  thidParticipationEffort: 0,
  thidParticipationNextTick: 0,
  inRvr: false,
  currentGameLoopTime: 0,
  allCharactersInfo: [
    { id: "shot-aldric", name: "Aldric", level: 50, classId: 2, realm: 1 },
    { id: "shot-mirelle", name: "Mirelle", level: 48, classId: 6, realm: 1 },
  ],
};

const itemResults = [
  item({
    id_nb: "hillcats_wrath",
    objectId: "hillcats_wrath",
    name: "Hillcat's Wrath",
    utility: 13,
  }),
  item({
    id_nb: "hillclaws_shatterer",
    objectId: "hillclaws_shatterer",
    name: "Hillclaw's Shatterer",
    level: 10,
    utility: 11,
    object_type: 12,
  }),
  item({
    id_nb: "groveclaw_wraps",
    objectId: "groveclaw_wraps",
    name: "Groveclaw Wraps",
    level: 11,
    quality: 99,
    utility: 10,
    object_type: 33,
    item_type: 22,
  }),
  item({
    id_nb: "whiskerweave_shoes",
    objectId: "whiskerweave_shoes",
    name: "Whiskerweave Shoes",
    level: 7,
    utility: 10,
    object_type: 32,
    item_type: 23,
  }),
  item({
    id_nb: "crawlers_clogs",
    objectId: "crawlers_clogs",
    name: "Crawlers Clogs",
    level: 5,
    utility: 10,
    object_type: 32,
    item_type: 23,
  }),
  item({
    id_nb: "moonlit_iron_band",
    objectId: "moonlit_iron_band",
    name: "Moonlit Iron Band",
    level: 49,
    quality: 100,
    utility: 44,
    object_type: 41,
    item_type: 35,
    bonus1: 18,
    bonus1Type: 2,
    bonus2: 7,
    bonus2Type: 15,
  }),
];

const fulfillJson = async (route, data) => {
  await route.fulfill({
    status: 200,
    headers: {
      ...corsHeaders,
      "content-type": "application/json; charset=utf-8",
    },
    body: JSON.stringify(data),
  });
};

const setupApiMocks = async (page) => {
  await page.route("**/*", async (route) => {
    const request = route.request();
    const url = new URL(request.url());

    if (request.method() === "OPTIONS") {
      await route.fulfill({ status: 204, headers: corsHeaders, body: "" });
      return;
    }

    if (url.hostname === "localhost" && url.port === "5000") {
      if (url.pathname.endsWith("/player-info")) {
        await fulfillJson(route, playerInfo);
        return;
      }
      if (url.pathname.endsWith("/db/items/search")) {
        await fulfillJson(route, {
          success: true,
          items: itemResults,
          zoneData: [
            { id: 1, name: "Camelot Hills", realm: 1, unlocked: true },
            { id: 5, name: "Salisbury Plains", realm: 1, unlocked: true },
            { id: 12, name: "Darkness Falls", realm: 0, unlocked: false },
          ],
        });
        return;
      }
      if (url.pathname.endsWith("/lfg/active-postings")) {
        await fulfillJson(route, {
          success: true,
          count: 0,
          realm: 1,
          postings: [],
        });
        return;
      }
      if (url.pathname.endsWith("/templates/save")) {
        await fulfillJson(route, {
          success: true,
          templateId: "shot-template-1",
          lastTimeRowUpdated: new Date().toISOString(),
        });
        return;
      }
      if (url.pathname.endsWith("/templates/get")) {
        await fulfillJson(route, { success: true, templates: [] });
        return;
      }
      if (url.pathname.endsWith("/craft/recipes")) {
        await fulfillJson(route, {
          success: true,
          recipes: { recipes: [], ingredients: [] },
        });
        return;
      }
      if (url.pathname.endsWith("/delveItem")) {
        await fulfillJson(route, { success: true });
        return;
      }
    }

    await route.continue();
  });
};

const capture = async (page, selector, name) => {
  await page
    .locator(selector)
    .first()
    .screenshot({ path: path.join(outputRoot, `${name}.png`) });
};

const scrollLfgDetailPane = async (page, top) => {
  await page.evaluate((scrollTop) => {
    const pane = Array.from(document.querySelectorAll("div")).find(
      (element) => {
        const classes = element.classList;
        return (
          classes.contains("h-full") &&
          classes.contains("p-5") &&
          classes.contains("overflow-y-auto")
        );
      },
    );
    if (pane) pane.scrollTop = scrollTop;
  }, top);
};

const run = async () => {
  await mkdir(outputRoot, { recursive: true });
  const server = startServer();
  server.stdout.on("data", (chunk) => process.stdout.write(chunk));
  server.stderr.on("data", (chunk) => {
    const text = chunk.toString();
    if (text.includes("Port") && text.includes("is already in use"))
      serverStartFailed = true;
    process.stderr.write(chunk);
  });

  try {
    await waitForServer();
    const browser = await chromium.launch();
    const page = await browser.newPage({
      viewport: { width: 1120, height: 820 },
      deviceScaleFactor: 2,
    });
    page.on("pageerror", (error) =>
      console.log(`[pageerror] ${error.message}`),
    );
    await setupApiMocks(page);

    await page.goto(`${baseUrl}/btui/templateshot`, {
      waitUntil: "domcontentloaded",
    });
    await page.waitForSelector(".bg_152p", { timeout: 15000 });
    await page.waitForTimeout(500);
    await capture(page, ".bg_152p", "template-01-landing");
    await page.getByText("Create Template").click();
    await page
      .getByPlaceholder(/My Cabalist Build/i)
      .fill("Runemaster RvR Template");
    await page.getByRole("button", { name: "Runemaster" }).click();
    await page.waitForTimeout(1200);
    await capture(page, ".bg_152p", "template-02-builder");

    await page.goto(`${baseUrl}/btui/itemdbshot`, {
      waitUntil: "domcontentloaded",
    });
    await page.waitForSelector(".bg_152p", { timeout: 15000 });
    await page.waitForTimeout(600);
    await capture(page, ".bg_152p", "itemdb-01-filters");
    await page.locator("input").first().fill("wrath");
    await page.getByRole("button", { name: "SEARCH" }).click();
    await page.getByText("Hillcat's Wrath").waitFor({ timeout: 12000 });
    await page.waitForTimeout(350);
    await capture(page, ".bg_152p", "itemdb-02-results");
    await page.getByText("Moonlit Iron Band").click();
    await page.waitForTimeout(250);
    await capture(page, ".bg_152p", "itemdb-03-selected");

    await page.goto(`${baseUrl}/btui/lfgshot`, {
      waitUntil: "domcontentloaded",
    });
    await page.waitForSelector(".bg_craft_enhance", { timeout: 15000 });
    await page.getByText("Aldric's Group").waitFor({ timeout: 12000 });
    await page.waitForTimeout(400);
    await capture(page, ".bg_craft_enhance", "lfg-01-board");
    await page.getByText("Nyra's Group").click();
    await page.waitForTimeout(300);
    await capture(page, ".bg_craft_enhance", "lfg-02-details");
    await page.getByRole("button", { name: /Reserve as DPS/i }).click();
    await page.getByText("Select Character").waitFor({ timeout: 5000 });
    await page.waitForTimeout(200);
    await capture(page, ".fixed.inset-0 .lfg-panel", "lfg-03-character-picker");
    await page.getByRole("button", { name: /Close/i }).click();
    await page.waitForTimeout(150);
    await scrollLfgDetailPane(page, 420);
    await page.waitForTimeout(250);
    await capture(page, ".bg_craft_enhance", "lfg-04-pending-request");
    await page.goto(`${baseUrl}/btui/lfgshot`, {
      waitUntil: "domcontentloaded",
    });
    await page.waitForSelector(".bg_craft_enhance", { timeout: 15000 });
    await page.getByText("Aldric's Group").waitFor({ timeout: 12000 });
    await page.waitForTimeout(250);
    await page.getByRole("button", { name: /Create Listing/i }).click();
    await page.waitForTimeout(400);
    await capture(page, ".bg_craft_enhance", "lfg-03-create");
    await page.getByRole("button", { name: /Aldric\s+Level 50/i }).click();
    await page.waitForTimeout(200);
    await capture(page, ".bg_craft_enhance", "lfg-flow-01-leader");
    await page.getByRole("button", { name: "Continue" }).click();
    await page.waitForTimeout(250);
    await page.locator("select.lfg-field").selectOption({ label: "RvR" });
    await page
      .getByPlaceholder(/Darkness Falls run/i)
      .fill("Hadrian's Wall roam - need heals, speed, and casters");
    await page.getByLabel("Min Level").fill("45");
    await page.getByLabel("Max Level").fill("50");
    await page.waitForTimeout(250);
    await capture(page, ".bg_craft_enhance", "lfg-flow-02-plan");
    await page.getByRole("button", { name: "Continue" }).click();
    await page.waitForTimeout(250);
    await page
      .getByRole("button", { name: /Specific Roles Required/i })
      .click();
    await page.waitForTimeout(250);
    await capture(page, ".bg_craft_enhance", "lfg-flow-03-grouping");
    await page.getByRole("button", { name: "Continue" }).click();
    await page.waitForTimeout(250);
    for (const role of ["Heals", "Speed", "Caster"]) {
      await page.getByRole("button", { name: role }).click();
      await page.waitForTimeout(120);
    }
    const roleCountInputs = page.locator(".lfg-subpanel input[type='number']");
    await roleCountInputs.nth(2).fill("2");
    await page.waitForTimeout(250);
    await capture(page, ".bg_craft_enhance", "lfg-flow-04-roles");
    await page.getByRole("button", { name: "Continue" }).click();
    await page.waitForTimeout(250);
    await capture(page, ".bg_craft_enhance", "lfg-flow-05-review");

    await browser.close();
  } finally {
    stopServer(server);
  }

  console.log(`Gear/LFG BTUI screenshots written to ${outputRoot}`);
};

run().catch((error) => {
  console.error(error);
  process.exit(1);
});
