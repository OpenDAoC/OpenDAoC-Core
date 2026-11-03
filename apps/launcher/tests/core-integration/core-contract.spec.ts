import { expect, test } from "@playwright/test";
import { HubConnectionBuilder, HttpTransportType } from "@microsoft/signalr";

const coreUrl = "http://127.0.0.1:5055";

test.beforeEach(async ({ request }) => {
  const reset = await request.post(`${coreUrl}/__test/reset`);
  expect(reset.status()).toBe(204);
});

test("core test host issues an authenticated launcher token", async ({
  request,
}) => {
  const health = await request.get(`${coreUrl}/__test/health`);
  await expect(health).toBeOK();
  await expect(health.json()).resolves.toEqual({ status: "ready" });

  const response = await request.post(`${coreUrl}/__test/token`);
  await expect(response).toBeOK();
  const body = await response.json();
  expect(body.token).toMatch(/^test-token-/);
});

test("real launcherhub accepts a test-host token", async ({ request }) => {
  const tokenResponse = await request.post(`${coreUrl}/__test/token`);
  const { token } = await tokenResponse.json();
  const connection = new HubConnectionBuilder()
    .withUrl(`${coreUrl}/launcherhub`, {
      accessTokenFactory: () => token,
      transport: HttpTransportType.WebSockets,
      skipNegotiation: true,
    })
    .build();

  try {
    await connection.start();
    expect(connection.state).toBe("Connected");
  } finally {
    await connection.stop();
  }
});

test("launcher sends the test token to a real core route", async ({
  page,
  request,
}) => {
  const tokenResponse = await request.post(`${coreUrl}/__test/token`);
  const { token } = await tokenResponse.json();
  await page.addInitScript(
    (value) => localStorage.setItem("accessToken", value),
    token,
  );
  const playerInfoPromise = page.waitForRequest((request) =>
    request.url().endsWith("/player-info"),
  );
  await page.goto("/btui/character?mock=1&btuiHost=cef", {
    waitUntil: "domcontentloaded",
  });

  const playerInfoRequest = await playerInfoPromise;
  expect(playerInfoRequest.headers().bt).toBe(token);

  const result = await page.evaluate(
    async ({ url, accessToken }) => {
      const response = await fetch(`${url}/player-info`, {
        headers: { BT: accessToken },
      });
      return { status: response.status, body: await response.json() };
    },
    { url: coreUrl, accessToken: token },
  );
  expect(result).toEqual({
    status: 200,
    body: {
      success: false,
      isValid: true,
      allCharactersInfo: [],
      error: "no player found",
    },
  });
});
