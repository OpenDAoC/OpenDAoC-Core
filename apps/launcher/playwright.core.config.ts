import { defineConfig, devices } from "@playwright/test";

export default defineConfig({
  testDir: "./tests/core-integration",
  outputDir: "artifacts/playwright/core-results",
  timeout: 60_000,
  retries: process.env.CI ? 1 : 0,
  workers: 1,
  reporter: [
    ["line"],
    [
      "html",
      { outputFolder: "artifacts/playwright/core-report", open: "never" },
    ],
  ],
  use: {
    ...devices["Desktop Chrome"],
    baseURL: "http://127.0.0.1:1420",
    trace: "retain-on-failure",
    screenshot: "only-on-failure",
  },
  webServer: [
    {
      command: "node ./scripts/run-core-test-host.mjs",
      url: "http://127.0.0.1:5055/__test/health",
      reuseExistingServer: !process.env.CI,
      timeout: 180_000,
      stdout: "pipe",
      stderr: "pipe",
    },
    {
      command: "npx vite --host 127.0.0.1",
      url: "http://127.0.0.1:1420",
      reuseExistingServer: !process.env.CI,
      timeout: 120_000,
      env: {
        VITE_LAUNCHER_ENVIRONMENT: "local",
        VITE_SERVER_API_URL: "http://127.0.0.1:5055",
        VITE_SERVER_GAME_IP: "localhost",
        VITE_SERVER_WS_URL: "ws://127.0.0.1:5055",
      },
    },
  ],
});
