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

// Enhance tab: Edrin's gear covers every slot state, Brynn is a nearby player.
const bars = (barsNeeded, barsCount = 8, name = "asterite metal bars") => ({
  barsNeeded,
  barsCount,
  name,
  levelIncrease: 3,
  qualityIncrease: 3,
});
const enhanceRoute = (skill, resultText, preview) => ({ skill, resultText, preview });
const MAIN_CRAFT_NAMES = { 2: "Armorcrafting", 4: "Alchemy", 13: "Spellcrafting" };
const otherCraft = (skill) => ({
  skill,
  error: `Only a crafter whose main craft is ${MAIN_CRAFT_NAMES[skill]} can add this enhancement.`,
});
const awakening = (step, points, pointsNeeded) => ({
  step,
  steps: 3,
  points,
  pointsNeeded,
});
const enhanceItem = (overrides) => ({
  model: 6,
  quality: 94,
  awakening: awakening(0, 0, 120),
  ...overrides,
});
const enhancePlayers = [
  {
    name: "Edrin",
    items: [
      enhanceItem({
        objectId: "falchion",
        name: "Bloodied Falchion",
        level: 42,
        slot: 10,
        baseEnhancementPreview: enhanceRoute(1, "+3 levels · +3% quality", bars(0)),
        spellcraftEnhancementPreview: otherCraft(13),
        alchemyEnhancementPreview: otherCraft(4),
      }),
      enhanceItem({
        objectId: "kite",
        name: "Fenwatch Kite Shield",
        model: 1042,
        level: 41,
        quality: 99,
        slot: 11,
        baseEnhancement: { enhancementType: 2, enhancedBy: "Edrin" },
        spellcraftEnhancementPreview: otherCraft(13),
        alchemyEnhancementPreview: otherCraft(4),
        awakening: awakening(2, 21, 90),
      }),
      enhanceItem({
        objectId: "jerkin",
        name: "Studded Wolfhide Jerkin",
        model: 51,
        level: 40,
        slot: 25,
        baseEnhancementPreview: otherCraft(2),
        spellcraftEnhancementPreview: otherCraft(13),
        alchemyEnhancement: { enhancementType: 4, enhancedBy: "Brynn", result: "Lifedrain proc · 44" },
        awakening: awakening(1, 45, 120),
      }),
      enhanceItem({
        objectId: "gauntlets",
        name: "Ironbound Gauntlets",
        model: 85,
        level: 39,
        quality: 99,
        slot: 22,
        baseEnhancement: { enhancementType: 2, enhancedBy: "Edrin" },
        spellcraftEnhancement: { enhancementType: 13, enhancedBy: "Oskar", result: "Traveler's Speed · up to +29 to your weakest main stat" },
        alchemyEnhancement: { enhancementType: 4, enhancedBy: "Brynn", result: "Cold Blast proc · 58" },
        awakening: awakening(3, 90, 90),
      }),
      enhanceItem({
        objectId: "hellforged",
        name: "Dormant Hellforged Blade",
        model: 9,
        level: 40,
        slot: 0,
        baseEnhancementPreview: {
          skill: 1,
          darknessFallsSealEnhancement: true,
          sealCostId: "DiamondSeal",
          sealCostName: "diamond seals",
          sealCostCount: 5,
          sealCount: 7,
          error: "You must be at a forge in Darkness Falls.",
          preview: {},
        },
      }),
    ],
  },
  {
    name: "Brynn",
    items: [
      enhanceItem({
        objectId: "brynn-spear",
        name: "Ashen Boar Spear",
        level: 44,
        slot: 12,
        baseEnhancementPreview: enhanceRoute(1, "+3 levels · +3% quality", bars(0)),
        spellcraftEnhancement: { enhancementType: 13, enhancedBy: "Brynn", result: "Damage Shield · up to +33 to your weakest main stat" },
        alchemyEnhancementPreview: otherCraft(4),
        awakening: awakening(1, 50, 120),
      }),
    ],
  },
];
const enhanceRequestPush = {
  Type: 51,
  Data: {
    pendingRequests: [
      {
        requestId: "req-1",
        enhancerName: "Kara",
        itemId: "falchion",
        itemName: "Bloodied Falchion",
        itemSlot: 10,
        craftSkillValue: 1,
        secondsRemaining: 24,
        resultText: "+3 levels · +3% quality",
      },
    ],
    outgoingRequests: [],
  },
};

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
      if (url.pathname.endsWith("/enhance/get-players")) {
        await fulfillJson(route, {
          success: true,
          primaryCraftSkill: 1,
          players: enhancePlayers,
          pendingRequests: [],
          outgoingRequests: [],
        });
        return;
      }
      if (url.pathname.includes("/enhance/")) {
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

const captureEnhance = async (page) => {
  await page.getByRole("tab", { name: "Enhance" }).click();
  await page.getByRole("region", { name: /^Weaponcrafting:/ }).waitFor({ timeout: 12000 });
  await page.waitForTimeout(300);
  await captureWindow(page, "05-enhance-own");

  await page.getByRole("button", { name: /Fenwatch Kite Shield/ }).click();
  await page.waitForTimeout(150);
  await captureWindow(page, "06-enhance-stage");

  await page.getByRole("button", { name: /Studded Wolfhide Jerkin/ }).click();
  await page.waitForTimeout(150);
  await captureWindow(page, "07-enhance-other-craft");

  await page.getByRole("button", { name: /Ironbound Gauntlets/ }).click();
  await page.waitForTimeout(150);
  await captureWindow(page, "08-enhance-all-stages");

  await page.getByRole("button", { name: /Dormant Hellforged Blade/ }).click();
  await page.waitForTimeout(150);
  await captureWindow(page, "09-enhance-seal");

  await page.getByRole("radio", { name: /Brynn/ }).click();
  await page.waitForTimeout(150);
  await captureWindow(page, "10-enhance-other-player");

  await page.getByRole("radio", { name: /My gear/ }).click();
  await page.evaluate((push) => {
    window.dispatchEvent(
      new CustomEvent(`bt-realtime-message:${push.Type}`, { detail: push }),
    );
  }, enhanceRequestPush);
  await page.getByRole("alertdialog").waitFor({ timeout: 5000 });
  await captureWindow(page, "11-enhance-request");

  await page.getByRole("button", { name: "Decline" }).click();
  await page.getByRole("button", { name: "How it works" }).click();
  await page.waitForTimeout(150);
  await captureWindow(page, "12-enhance-how-it-works");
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

    // BTUI_CAPTURE_CHANNEL=msedge (or chrome) uses an installed browser instead of Playwright's own.
    const browser = await chromium.launch(
      process.env.BTUI_CAPTURE_CHANNEL ? { channel: process.env.BTUI_CAPTURE_CHANNEL } : {},
    );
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
    // BTUI_CAPTURE_ONLY=enhance captures just the Enhance tab.
    if (process.env.BTUI_CAPTURE_ONLY === "enhance") {
      await captureEnhance(page);
      await browser.close();
      return;
    }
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

    await captureEnhance(page);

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
