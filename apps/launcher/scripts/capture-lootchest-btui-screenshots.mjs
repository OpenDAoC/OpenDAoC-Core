import { spawn } from "node:child_process";
import { mkdir } from "node:fs/promises";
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
  "lootchest",
);
const port = Number(process.env.BTUI_CAPTURE_PORT ?? 5190);
const baseUrl = `http://127.0.0.1:${port}`;

let serverStartFailed = false;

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
      viewport: { width: 430, height: 660 },
      deviceScaleFactor: 2,
    });

    await page.goto(`${baseUrl}/btui/lootchest?mock=1`, {
      waitUntil: "domcontentloaded",
    });
    await page.locator(".bg_61pN").first().waitFor({ timeout: 12000 });
    await page.getByText("Crawler Clogs").first().click();
    await page.waitForTimeout(350);
    await page
      .locator(".bg_61pN")
      .first()
      .screenshot({
        path: path.join(outputDir, "01-loot-window.png"),
      });

    await browser.close();
  } finally {
    stopServer(server);
  }

  console.log(`Loot chest BTUI screenshots written to ${outputDir}`);
};

run().catch((error) => {
  console.error(error);
  process.exit(1);
});
