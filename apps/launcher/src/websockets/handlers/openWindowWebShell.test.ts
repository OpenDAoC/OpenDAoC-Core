import { beforeEach, describe, expect, it, vi } from "vitest";

vi.mock("../../runtime", () => ({
  invoke: vi.fn(),
}));
vi.mock("../../http/http", () => ({
  isCefInGame: false,
  isLauncherCefMode: false,
  isTauri: false,
  setLauncherBtuiPresentation: vi.fn(),
}));
vi.mock("../../services/errorReportingService", () => ({
  errorReportingService: { reportError: vi.fn() },
}));

const { openWindow } = await import("./OpenWindowHandler");

describe("openWindow in the browser web shell", () => {
  beforeEach(() => {
    window.history.replaceState({}, "", "/");
    localStorage.clear();
  });

  it("does not replace the launcher with the persistent BTUI menu", async () => {
    await openWindow({ WindowName: "Menu" });
    await openWindow({ WindowName: "BTMenu" });

    expect(window.location.pathname).toBe("/");
  });

  it("still navigates to ordinary requested windows", async () => {
    await openWindow({ WindowName: "Map" });

    expect(window.location.pathname).toBe("/btui/map");
  });
});
