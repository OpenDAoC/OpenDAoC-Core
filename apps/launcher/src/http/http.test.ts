import { http, HttpResponse } from "msw";
import { mockServer } from "../test/mocks/server";
import { TEST_TOKEN } from "../test/mocks/fixtures";
import { setBrowserBTToken } from "../auth/browserToken";
import { getBtuiHostFromSearch, httpGet, httpPost } from "./http";

describe("launcher HTTP client", () => {
  beforeEach(() => setBrowserBTToken(TEST_TOKEN, "launcher"));

  it("sends the BT token and parses JSON", async () => {
    await expect(httpGet("player-info")).resolves.toMatchObject({
      name: "Test Hero",
    });
  });

  it("serializes POST bodies with the launcher headers", async () => {
    mockServer.use(
      http.post("*/test-post", async ({ request }) => {
        expect(request.headers.get("BT")).toBe(TEST_TOKEN);
        expect(request.headers.get("content-type")).toContain(
          "application/json",
        );
        expect(await request.json()).toEqual({ value: 42 });
        return HttpResponse.json({ accepted: true });
      }),
    );

    await expect(httpPost("test-post", { value: 42 })).resolves.toEqual({
      accepted: true,
    });
  });

  it("returns null for a successful empty response", async () => {
    mockServer.use(
      http.get("*/empty", () => new HttpResponse(null, { status: 204 })),
    );
    await expect(httpGet("empty")).resolves.toBeNull();
  });

  it("reports bounded server error details", async () => {
    mockServer.use(
      http.get(
        "*/failure",
        () => new HttpResponse("bad request details", { status: 400 }),
      ),
    );
    await expect(httpGet("failure")).rejects.toThrow(
      /400.*bad request details/i,
    );
  });

  it("rejects invalid JSON with a stable user-facing error", async () => {
    mockServer.use(
      http.get(
        "*/not-json",
        () =>
          new HttpResponse("not-json", {
            headers: { "content-type": "application/json" },
          }),
      ),
    );
    await expect(httpGet("not-json")).rejects.toThrow(/invalid response/i);
  });
});

describe("BTUI host URL detection", () => {
  it("reads the host directly from a BTUI route", () => {
    expect(
      getBtuiHostFromSearch(
        "?windowScale=1&btuiHost=companion&label=ingamesettings",
      ),
    ).toBe("companion");
  });

  it("reads the host from Electron's encoded launcher redirect", () => {
    expect(
      getBtuiHostFromSearch(
        "?redirect=%2Fbtui%2Fingamesettings%3FbtuiHost%3Dcompanion%26label%3Dingamesettings",
      ),
    ).toBe("companion");
  });
});
