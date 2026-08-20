import { describe, expect, it } from "vitest";
import { formatClientUpdateError } from "./useCheckForClientUpdates";

describe("formatClientUpdateError", () => {
  it("turns transport failures into actionable connection guidance", () => {
    const message = formatClientUpdateError(new TypeError("fetch failed"));

    expect(message).toContain(
      "connection to the game file server was interrupted",
    );
    expect(message).toContain("VPN");
    expect(message).toContain("firewall");
  });

  it("explains Electron DNS failures without exposing the IPC wrapper", () => {
    const message = formatClientUpdateError(
      new Error(
        "Error invoking remote method 'blackthorn:invoke': Error: net::ERR_NAME_NOT_RESOLVED",
      ),
    );

    expect(message).toContain("Could not resolve the game file server address");
    expect(message).toContain("DNS");
    expect(message).not.toContain("blackthorn:invoke");
  });

  it("keeps HTTP failures visible and adds retry guidance", () => {
    const message = formatClientUpdateError(
      new Error("Failed to fetch client.json: HTTP 503."),
    );

    expect(message).toContain("returned HTTP 503");
    expect(message).toContain("VPN");
    expect(message).toContain("try again");
  });

  it("preserves the live-repair gate message", () => {
    expect(
      formatClientUpdateError(
        new Error("Live game files require repair before entering the realm."),
      ),
    ).toBe("Live game files require repair before entering the realm.");
  });

  it("turns invalid Windows game paths into settings guidance", () => {
    const message = formatClientUpdateError(
      new Error(
        'Native command "check_live_client" failed: The configured game path is not an absolute Windows folder path.',
      ),
    );

    expect(message).toContain("re-select the folder");
    expect(message).not.toContain("EPERM");
  });
});
