import { defineConfig, devices } from "@playwright/test";

export default defineConfig({
  testDir: "./tests/e2e",
  outputDir: "artifacts/playwright/results",
  timeout: 30_000,
  expect: { timeout: 5_000 },
  fullyParallel: true,
  workers: 4,
  forbidOnly: Boolean(process.env.CI),
  retries: process.env.CI ? 2 : 0,
  reporter: process.env.CI
    ? [
        ["line"],
        [
          "html",
          { outputFolder: "artifacts/playwright/report", open: "never" },
        ],
      ]
    : [
        ["list"],
        [
          "html",
          { outputFolder: "artifacts/playwright/report", open: "never" },
        ],
      ],
  use: {
    baseURL: "http://127.0.0.1:1421",
    trace: "retain-on-failure",
    screenshot: "only-on-failure",
    video: "retain-on-failure",
  },
  projects: [
    {
      name: "btui-chromium",
      use: {
        ...devices["Desktop Chrome"],
        viewport: { width: 1280, height: 800 },
      },
    },
  ],
  webServer: {
    command: "npx vite --host 127.0.0.1 --port 1421 --strictPort",
    url: "http://127.0.0.1:1421",
    env: {
      VITE_LAUNCHER_ENVIRONMENT: "local",
      VITE_SERVER_API_URL: "http://localhost:5000",
      VITE_SERVER_GAME_IP: "localhost",
      VITE_SERVER_WS_URL: "ws://localhost:5001",
    },
    reuseExistingServer: false,
    timeout: 120_000,
    stdout: "pipe",
    stderr: "pipe",
  },
});
