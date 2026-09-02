import { beforeEach, describe, expect, it, vi } from "vitest";

/**
 * A shelved feature has to stay shut even when the request comes from the
 * server, which is the one caller the launcher cannot take the button away
 * from. The compass is the window that is currently shelved, and never opening
 * it is also what keeps it off the wire.
 */

const invoke = vi.fn().mockResolvedValue(undefined);

vi.mock("../../runtime", () => ({
  invoke: (...args: unknown[]) => invoke(...args),
}));
vi.mock("../../http/http", () => ({
  isCefInGame: false,
  isLauncherCefMode: false,
  isTauri: true,
}));
vi.mock("../../services/errorReportingService", () => ({
  errorReportingService: { reportError: vi.fn() },
}));

const { openWindow } = await import("./OpenWindowHandler");

describe("openWindow with the compass shelved", () => {
  beforeEach(() => {
    invoke.mockClear();
  });

  it.each(["EzCompass", "Compass"])("opens nothing for %s", async (name) => {
    await openWindow({ WindowName: name }, { scale: 100 });
    await openWindow({ WindowName: name }, undefined, { forceShow: true });

    expect(invoke).not.toHaveBeenCalled();
  });

  it("still opens the windows that are not shelved", async () => {
    await openWindow({ WindowName: "Map" }, { scale: 100 });

    expect(invoke).toHaveBeenCalledWith(
      "open_webview_window",
      expect.objectContaining({ dto: { WindowName: "Map" } }),
    );
  });
});
