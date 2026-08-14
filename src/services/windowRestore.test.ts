import { beforeEach, describe, expect, it, vi } from "vitest";

/**
 * BTUI is swept away for character select and put back on the way into the
 * next world. The sweep runs more than once per trip — the select screen and
 * the loading state before the world both drive it — and only the first run
 * has anything to report, so these cover the record surviving the runs that
 * find nothing.
 */

const hideAllCefWindows = vi.fn();
const showCefWindows = vi.fn();

vi.mock("@microsoft/signalr", () => ({
  HubConnectionState: { Connected: "Connected" },
  HubConnectionBuilder: class {},
  LogLevel: {},
}));
vi.mock("@microsoft/signalr-protocol-msgpack", () => ({
  MessagePackHubProtocol: class {},
}));
vi.mock("../http/http", () => ({
  isLauncherCefMode: true,
  isTauri: false,
  isCefInGame: false,
}));
vi.mock("../config", () => ({ CONFIG: {}, getLauncherHubUrl: () => "" }));
vi.mock("../auth/token", () => ({ getBTToken: async () => "token" }));
vi.mock("./serverMessageRouter", () => ({ handleServerMessage: vi.fn() }));
vi.mock("./btuiMenuOnLogin", () => ({
  waitForBtuiMenuOnLoginEnabled: vi.fn().mockResolvedValue(false),
  setBtuiMenuOnLoginEnabled: vi.fn(),
}));
vi.mock("../btui/autoOpenWindows", () => ({
  readAutoOpenWindows: vi.fn().mockResolvedValue([]),
}));
vi.mock("../btui/api/player", () => ({ getPlayerInfo: vi.fn() }));
vi.mock("../websockets/handlers/OpenWindowHandler", () => ({
  openWindow: vi.fn(),
  setCefWindowVisibility: vi.fn(),
  hideAllCefWindows,
  showCefWindows,
}));
vi.mock("../btui/floating-ui/settings", () => ({
  isFloatingUiEventEnabled: vi.fn(),
  readFloatingUiAppearanceSettings: vi.fn(),
}));
vi.mock("./cefRealtimeBridge", () => ({
  shouldProxyCefRealtime: false,
  relayCefRealtimeCommand: vi.fn(),
  subscribeCefServerMessages: vi.fn(),
  getBTRealtimeEventName: (type: unknown) => `bt-realtime-message:${type}`,
}));

const { signalRService } = await import("./signalRService");

const service = signalRService as unknown as {
  inWorld: boolean;
  windowsToRestoreOnNextWorld: string[];
  sweepWindowsForCharacterSelect: () => Promise<void>;
  autoOpenForInGameState: () => Promise<void>;
};

describe("BTUI window restore across character select", () => {
  beforeEach(() => {
    hideAllCefWindows.mockReset();
    showCefWindows.mockReset();
    service.windowsToRestoreOnNextWorld = [];
    service.inWorld = false;
  });

  it("puts back the stack that was up, in the order it was hidden", async () => {
    hideAllCefWindows.mockResolvedValue(["map", "items", "btmenu"]);
    await service.sweepWindowsForCharacterSelect();

    service.inWorld = true;
    await service.autoOpenForInGameState();

    expect(showCefWindows).toHaveBeenCalledWith(["map", "items", "btmenu"]);
  });

  it("keeps the record when a later sweep finds nothing left to hide", async () => {
    hideAllCefWindows.mockResolvedValueOnce(["map", "items"]);
    await service.sweepWindowsForCharacterSelect();
    // The select screen, then the loading state on the way back in.
    hideAllCefWindows.mockResolvedValue([]);
    await service.sweepWindowsForCharacterSelect();
    await service.sweepWindowsForCharacterSelect();

    service.inWorld = true;
    await service.autoOpenForInGameState();

    expect(showCefWindows).toHaveBeenCalledWith(["map", "items"]);
  });

  it("consumes the record so a later entry does not resurrect it", async () => {
    hideAllCefWindows.mockResolvedValue(["map"]);
    await service.sweepWindowsForCharacterSelect();

    service.inWorld = true;
    await service.autoOpenForInGameState();
    showCefWindows.mockClear();
    // A reconnect while already in the world runs the same auto-open path.
    await service.autoOpenForInGameState();

    expect(showCefWindows).not.toHaveBeenCalled();
  });

  it("leaves the record alone until the player is actually back in the world", async () => {
    hideAllCefWindows.mockResolvedValue(["map"]);
    await service.sweepWindowsForCharacterSelect();

    service.inWorld = false;
    await service.autoOpenForInGameState();

    expect(showCefWindows).not.toHaveBeenCalled();
    expect(service.windowsToRestoreOnNextWorld).toEqual(["map"]);
  });
});
