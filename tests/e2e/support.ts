import type { Page } from "@playwright/test";

export const testPlayerInfo = {
  name: "Test Hero",
  realm: 1,
  level: 50,
  classId: 2,
  className: "Armsman",
  isValid: true,
  craftSkill: "BasicCraft",
  craftSkills: [],
  zoneId: 1,
  zoneName: "Cotswold",
  regionName: "Camelot Hills",
  allCharactersInfo: [],
};

export async function installLauncherMocks(page: Page) {
  await page.addInitScript(() => {
    localStorage.setItem("accessToken", "launcher-test-token");
    window.btuiHost = {
      startDragging: () => true,
      setKeyboardCapture: () => true,
      setVisible: () => true,
      setWindowSize: () => true,
      openExternal: () => true,
      requestWindow: () => true,
    };
  });

  await page.route("http://localhost:3000/api/auth/launcher-token", (route) =>
    route.fulfill({
      status: 200,
      contentType: "application/json",
      body: '{"token":"launcher-test-token"}',
    }),
  );
  await page.route("http://localhost:5000/**", async (route) => {
    const url = new URL(route.request().url());
    const requestPath = url.pathname.replace(/^\//, "");
    let body: unknown = {};
    if (requestPath === "player-info") body = testPlayerInfo;
    else if (requestPath.includes("inventory") || requestPath.endsWith("/list"))
      body = [];
    else if (requestPath.includes("active")) body = null;
    await route.fulfill({
      status: 200,
      contentType: "application/json",
      body: JSON.stringify(body),
    });
  });
}
