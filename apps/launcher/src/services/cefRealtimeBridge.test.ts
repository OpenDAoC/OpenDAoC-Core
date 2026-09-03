import { describe, expect, it } from "vitest";
import { cefRelayFailure } from "./cefRealtimeBridge";

describe("CEF realtime relay failures", () => {
  it("shows the launcher error body instead of hiding it behind HTTP 400", async () => {
    const error = await cefRelayFailure(
      new Response("DAoC process is not running.", { status: 400 }),
      "InvokeNative",
    );
    expect(error.message).toBe("DAoC process is not running.");
  });

  it("falls back to status context when the response has no detail", async () => {
    const error = await cefRelayFailure(
      new Response("", { status: 503 }),
      "InvokeNative",
    );
    expect(error.message).toContain("HTTP 503");
  });
});
