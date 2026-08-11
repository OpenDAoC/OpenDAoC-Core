import { spawn } from "node:child_process";
import { mkdir, writeFile } from "node:fs/promises";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { chromium } from "playwright";

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const launcherRoot = path.resolve(__dirname, "..");
const blackthornRoot = path.resolve(launcherRoot, "..");
const outputDir = path.join(
  blackthornRoot,
  "videogen",
  "public",
  "screenshots",
  "craft-btui",
);
const port = Number(process.env.BTUI_CAPTURE_PORT ?? 5188);
const baseUrl = `http://127.0.0.1:${port}`;

const corsHeaders = {
  "access-control-allow-origin": "*",
  "access-control-allow-headers": "BT, Content-Type",
  "access-control-allow-methods": "GET, POST, OPTIONS",
};

const item = (overrides) => ({
  id_nb: "asterite_exceptional_great_sword2",
  objectId: "asterite_exceptional_great_sword2",
  name: "asterite exceptional great sword",
  model: 6,
  price: 1085400,
  secondsSinceList: 0,
  count: 1,
  level: 41,
  isTradable: true,
  object_type: 11,
  item_type: 12,
  hand: 0,
  dps_af: 165,
  spd_abs: 42,
  conditionPercent: 100,
  quality: 99,
  ...overrides,
});

const ingredients = [
  {
    id_nb: "asterite_metal_bars",
    name: "asterite metal bars",
    model: 519,
    price: 22680,
  },
  {
    id_nb: "ebonwood_wooden_boards",
    name: "ebonwood wooden boards",
    model: 520,
    price: 9720,
  },
  {
    id_nb: "runed_leather_squares",
    name: "runed leather square",
    model: 521,
    price: 9720,
  },
];

const recipes = [
  {
    id_nb: "asterite_exceptional_great_sword2",
    name: "asterite exceptional great sword",
    skill: 840,
    ingredients: [
      { id_nb: "asterite_metal_bars", count: 47 },
      { id_nb: "ebonwood_wooden_boards", count: 1 },
      { id_nb: "runed_leather_squares", count: 1 },
    ],
    item: item({
      id_nb: "asterite_exceptional_great_sword2",
      objectId: "asterite_exceptional_great_sword2",
      name: "asterite exceptional great sword",
      model: 6,
      price: 1085400,
      level: 41,
      object_type: 11,
      item_type: 12,
    }),
  },
  {
    id_nb: "asterite_exceptional_battle_axe2",
    name: "asterite exceptional battle axe",
    skill: 840,
    ingredients: [
      { id_nb: "asterite_metal_bars", count: 44 },
      { id_nb: "ebonwood_wooden_boards", count: 12 },
    ],
    item: item({
      id_nb: "asterite_exceptional_battle_axe2",
      objectId: "asterite_exceptional_battle_axe2",
      name: "asterite exceptional battle axe",
      model: 9,
      price: 1114560,
      level: 41,
      object_type: 13,
      item_type: 12,
    }),
  },
  {
    id_nb: "asterite_fortified_great_hammer2",
    name: "asterite fortified great hammer",
    skill: 850,
    ingredients: [
      { id_nb: "asterite_metal_bars", count: 40 },
      { id_nb: "ebonwood_wooden_boards", count: 12 },
    ],
    item: item({
      id_nb: "asterite_fortified_great_hammer2",
      objectId: "asterite_fortified_great_hammer2",
      name: "asterite fortified great hammer",
      model: 17,
      price: 1023840,
      level: 41,
      object_type: 12,
      item_type: 12,
    }),
  },
  {
    id_nb: "asterite_fortified_great_sword2",
    name: "asterite fortified great sword",
    skill: 850,
    ingredients: [
      { id_nb: "asterite_metal_bars", count: 47 },
      { id_nb: "ebonwood_wooden_boards", count: 1 },
      { id_nb: "runed_leather_squares", count: 1 },
    ],
    item: item({
      id_nb: "asterite_fortified_great_sword2",
      objectId: "asterite_fortified_great_sword2",
      name: "asterite fortified great sword",
      model: 6,
      price: 1085400,
      level: 41,
      object_type: 11,
      item_type: 12,
    }),
  },
];

const playerInfo = {
  isValid: true,
  name: "Edrin",
  level: 50,
  realm: 2,
  classId: 25,
  className: "Skald",
  craftSkill: "Weaponcrafting",
  craftSkillValue: 872,
  craftSkills: {
    WeaponCrafting: 872,
    ArmorCrafting: 410,
    SpellCrafting: 320,
    WoodWorking: 640,
    MetalWorking: 760,
    LeatherCrafting: 580,
    ClothWorking: 500,
    Alchemy: 250,
    Tailoring: 300,
    Fletching: 450,
  },
  allCharactersInfo: [],
};

const inventory = {
  error: "",
  items: [
    item({
      id_nb: "asterite_metal_bars",
      objectId: "asterite_metal_bars_stack",
      name: "asterite metal bars",
      model: 519,
      price: 22680,
      count: 31,
      slot: 40,
    }),
    item({
      id_nb: "ebonwood_wooden_boards",
      objectId: "ebonwood_wooden_boards_stack",
      name: "ebonwood wooden boards",
      model: 520,
      price: 9720,
      count: 5,
      slot: 41,
    }),
    item({
      id_nb: "runed_leather_squares",
      objectId: "runed_leather_squares_stack",
      name: "runed leather square",
      model: 521,
      price: 9720,
      count: 0,
      slot: 42,
    }),
  ],
};

const craftRecipes = {
  success: true,
  recipes,
  ingredients,
};

const waitForServer = async () => {
  const deadline = Date.now() + 30000;
  while (Date.now() < deadline) {
    if (serverStartFailed) {
      throw new Error(`Vite dev server failed to start on port ${port}`);
    }
    try {
      const response = await fetch(baseUrl);
      if (response.ok) return;
    } catch {
      // Keep waiting.
    }
    await new Promise((resolve) => setTimeout(resolve, 350));
  }
  throw new Error(`Vite dev server did not respond at ${baseUrl}`);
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
      if (url.pathname.endsWith("/inventory")) {
        await fulfillJson(route, inventory);
        return;
      }
      if (url.pathname.endsWith("/craft/recipes")) {
        await fulfillJson(route, { success: true, recipes: craftRecipes });
        return;
      }
      if (url.pathname.endsWith("/choose-craft-skill")) {
        await fulfillJson(route, { success: true });
        return;
      }
      if (url.pathname.endsWith("/merchant/buy-ingredients")) {
        await fulfillJson(route, { success: true });
        return;
      }
      if (
        url.pathname.endsWith("/craft-item") ||
        url.pathname.endsWith("/craft-queue")
      ) {
        await fulfillJson(route, { success: true });
        return;
      }
    }

    await route.continue();
  });
};

const captureWindow = async (page, name) => {
  const window = page.locator(".nine-slice-frame").first();
  await window.screenshot({ path: path.join(outputDir, `${name}.png`) });
};

const run = async () => {
  await mkdir(outputDir, { recursive: true });

  const server = startServer();
  server.stdout.on("data", (chunk) => process.stdout.write(chunk));
  server.stderr.on("data", (chunk) => {
    const text = chunk.toString();
    if (text.includes("Port") && text.includes("is already in use")) {
      serverStartFailed = true;
    }
    process.stderr.write(chunk);
  });

  try {
    await waitForServer();

    const browser = await chromium.launch();
    const page = await browser.newPage({
      viewport: { width: 900, height: 640 },
      deviceScaleFactor: 2,
    });
    page.on("console", (message) => {
      console.log(`[browser:${message.type()}] ${message.text()}`);
    });
    page.on("pageerror", (error) => {
      console.log(`[pageerror] ${error.message}`);
    });
    page.on("requestfailed", (request) => {
      console.log(
        `[requestfailed] ${request.method()} ${request.url()} ${request.failure()?.errorText}`,
      );
    });
    await setupApiMocks(page);

    await page.goto(`${baseUrl}/btui/craft`, {
      waitUntil: "domcontentloaded",
    });
    try {
      await page.waitForSelector(".nine-slice-frame", { timeout: 12000 });
    } catch (error) {
      await page.screenshot({
        path: path.join(outputDir, "debug-no-window.png"),
        fullPage: true,
      });
      const bodyText = await page
        .locator("body")
        .innerText()
        .catch(() => "");
      const rootHtml = await page
        .locator("#root")
        .evaluate((node) => node.innerHTML)
        .catch(() => "");
      console.log(`[debug no window body]\n${bodyText.slice(0, 2000)}`);
      console.log(`[debug no window root]\n${rootHtml.slice(0, 2000)}`);
      await writeFile(
        path.join(outputDir, "debug-no-window-root.html"),
        rootHtml,
        "utf8",
      );
      throw error;
    }
    await page.waitForTimeout(500);
    if (
      await page
        .getByRole("button", { name: "Classic" })
        .isVisible()
        .catch(() => false)
    ) {
      await page.getByRole("button", { name: "Classic" }).click();
      await page.waitForTimeout(250);
    }
    const bgCount = await page.locator(".nine-slice-frame").count();
    console.log(`[debug] nine-slice-frame count: ${bgCount}`);
    const rootAfterWindow = await page
      .locator("#root")
      .evaluate((node) => node.innerHTML)
      .catch(() => "");
    await writeFile(
      path.join(outputDir, "debug-after-window-root.html"),
      rootAfterWindow,
      "utf8",
    );
    try {
      await page.getByText("asterite exceptional great sword").first().waitFor({
        timeout: 12000,
      });
    } catch (error) {
      await page.screenshot({
        path: path.join(outputDir, "debug-page-timeout.png"),
        fullPage: true,
      });
      const bodyText = await page
        .locator("body")
        .innerText()
        .catch(() => "");
      console.log(`[debug body]\n${bodyText.slice(0, 2000)}`);
      const rootHtml = await page
        .locator("#root")
        .evaluate((node) => node.innerHTML)
        .catch(() => "");
      console.log(`[debug root html]\n${rootHtml.slice(0, 2000)}`);
      await writeFile(
        path.join(outputDir, "debug-root.html"),
        rootHtml,
        "utf8",
      );
      throw error;
    }
    await page.waitForTimeout(350);
    await captureWindow(page, "01-selected-recipe");

    await page.getByText("All").first().click();
    await page.waitForTimeout(200);
    await captureWindow(page, "02-recipe-browser");

    const addButtons = page.getByRole("button", { name: "+ Add" });
    const addCount = await addButtons.count();
    for (let index = 0; index < Math.min(3, addCount); index += 1) {
      await addButtons.nth(index).click();
      await page.waitForTimeout(120);
    }
    await captureWindow(page, "03-queue");

    if (
      await page
        .getByRole("button", { name: "Clear Queue" })
        .isVisible()
        .catch(() => false)
    ) {
      await page.getByRole("button", { name: "Clear Queue" }).click();
    }
    await page.waitForTimeout(150);
    await page.getByTitle("Set to maximum craftable amount").click();
    await page.waitForTimeout(150);
    await captureWindow(page, "04-max-count");

    await browser.close();
  } finally {
    stopServer(server);
  }

  console.log(`Craft BTUI screenshots written to ${outputDir}`);
};

run().catch((error) => {
  console.error(error);
  process.exit(1);
});
