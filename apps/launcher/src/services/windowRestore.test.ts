import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { MessageType } from "../websockets/MessageType";

/**
 * BTUI is swept away for character select and put back on the way into the
 * next world. The sweep runs more than once per trip — the select screen and
 * the loading state before the world both drive it — and only the first run
 * has anything to report, so these cover the record surviving the runs that
 * find nothing.
 */

const hideAllCefWindows = vi.fn();
const showCefWindows = vi.fn();
const openWindow = vi.fn();
const waitForBtuiMenuOnLoginEnabled = vi.fn();
const readAutoOpenWindows = vi.fn();
const testRuntime = vi.hoisted(() => ({
  isLauncherCefMode: true,
  isTauri: false,
  routeServerMessage: vi.fn(),
}));

vi.mock("@microsoft/signalr", () => ({
  HubConnectionState: { Connected: "Connected" },
  HubConnectionBuilder: class {},
  LogLevel: {},
}));
vi.mock("@microsoft/signalr-protocol-msgpack", () => ({
  MessagePackHubProtocol: class {},
}));
vi.mock("../http/http", () => ({
  get isLauncherCefMode() {
    return testRuntime.isLauncherCefMode;
  },
  get isTauri() {
    return testRuntime.isTauri;
  },
  isCompanionWindow: false,
  isCefInGame: false,
}));
vi.mock("../config", () => ({ CONFIG: {}, getLauncherHubUrl: () => "" }));
vi.mock("../auth/token", () => ({ getBTToken: async () => "token" }));
vi.mock("./serverMessageRouter", () => ({
  handleServerMessage: testRuntime.routeServerMessage,
}));
vi.mock("./btuiMenuOnLogin", () => ({
  waitForBtuiMenuOnLoginEnabled,
  setBtuiMenuOnLoginEnabled: vi.fn(),
}));
vi.mock("../btui/autoOpenWindows", () => ({
  readAutoOpenWindows,
}));
vi.mock("../btui/api/player", () => ({ getPlayerInfo: vi.fn() }));
vi.mock("../websockets/handlers/OpenWindowHandler", () => ({
  openWindow,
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
  autoOpenArmed: boolean;
  btMenuAutoOpenedForSession: boolean;
  windowsAutoOpenedForSession: boolean;
  windowsToRestoreOnNextWorld: string[];
  companionWindowsToRestoreOnNextWorld: string[];
  sweepWindowsForCharacterSelect: () => Promise<void>;
  autoOpenForInGameState: () => Promise<void>;
  checkAlreadyInGame: () => Promise<void>;
  rememberCompanionWindowsForNextWorld: (labels: readonly string[]) => void;
  lastClientState: number | undefined;
  inWorldSurfaceReady: boolean;
  pendingCompanionOpenWindows: any[];
  routeIncomingServerMessage: (message: any) => void;
  flushPendingCompanionOpenWindows: () => void;
  scheduleInWorldSurfaceTransition: () => void;
  cancelInWorldSurfaceTransition: () => void;
};

describe("BTUI window restore across character select", () => {
  beforeEach(() => {
    hideAllCefWindows.mockReset();
    showCefWindows.mockReset();
    openWindow.mockReset().mockResolvedValue(undefined);
    waitForBtuiMenuOnLoginEnabled.mockReset().mockResolvedValue(false);
    readAutoOpenWindows.mockReset().mockResolvedValue([]);
    service.windowsToRestoreOnNextWorld = [];
    service.companionWindowsToRestoreOnNextWorld = [];
    service.inWorld = false;
    service.inWorldSurfaceReady = false;
    service.pendingCompanionOpenWindows = [];
    service.btMenuAutoOpenedForSession = false;
    service.windowsAutoOpenedForSession = false;
    service.autoOpenArmed = true;
    service.btMenuAutoOpenedForSession = false;
    service.windowsAutoOpenedForSession = false;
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

  it("merges game-exit labels with later character-select sweeps", async () => {
    service.rememberCompanionWindowsForNextWorld(["Map", "craft"]);
    hideAllCefWindows.mockResolvedValue([]);

    await service.sweepWindowsForCharacterSelect();

    expect(service.companionWindowsToRestoreOnNextWorld).toEqual([
      "map",
      "craft",
    ]);
  });
});

describe("companion server windows before the world is ready", () => {
  beforeEach(() => {
    testRuntime.isLauncherCefMode = false;
    testRuntime.isTauri = true;
    testRuntime.routeServerMessage.mockReset();
    service.inWorld = false;
    service.inWorldSurfaceReady = false;
    service.pendingCompanionOpenWindows = [];
  });

  afterEach(() => {
    testRuntime.isLauncherCefMode = true;
    testRuntime.isTauri = false;
  });

  it("defers Patch Notes until the stable in-world transition", () => {
    const message = {
      Type: MessageType.OpenWindow,
      Data: { WindowName: "PatchNotes" },
    };

    service.routeIncomingServerMessage(message);

    expect(testRuntime.routeServerMessage).not.toHaveBeenCalled();
    expect(service.pendingCompanionOpenWindows).toEqual([message]);

    service.inWorld = true;
    service.inWorldSurfaceReady = true;
    service.flushPendingCompanionOpenWindows();

    expect(testRuntime.routeServerMessage).toHaveBeenCalledWith(
      message,
      undefined,
    );
    expect(service.pendingCompanionOpenWindows).toEqual([]);
  });

  it("does not defer CEF or non-native server window routing", () => {
    const message = {
      Type: MessageType.OpenWindow,
      Data: { WindowName: "PatchNotes" },
    };

    testRuntime.isLauncherCefMode = true;
    service.routeIncomingServerMessage(message);

    expect(testRuntime.routeServerMessage).toHaveBeenCalledWith(
      message,
      undefined,
    );
  });

  it("does not infer the world from a running companion client on connect", async () => {
    openWindow.mockReset();

    await service.checkAlreadyInGame();

    expect(openWindow).not.toHaveBeenCalled();
  });
});

describe("immediate in-world surface transition", () => {
  beforeEach(async () => {
    showCefWindows.mockReset().mockResolvedValue(undefined);
    openWindow.mockReset().mockResolvedValue(undefined);
    waitForBtuiMenuOnLoginEnabled.mockReset().mockResolvedValue(false);
    readAutoOpenWindows.mockReset().mockResolvedValue([]);
    service.cancelInWorldSurfaceTransition();
    service.windowsToRestoreOnNextWorld = ["floatingui", "map"];
    service.inWorld = true;
    service.inWorldSurfaceReady = false;
    service.lastClientState = 4;
    service.autoOpenArmed = false;
  });

  it("opens on the authoritative state-4 transition without a delay", async () => {
    service.scheduleInWorldSurfaceTransition();
    await Promise.resolve();
    await Promise.resolve();

    expect(showCefWindows).toHaveBeenCalledWith(["floatingui", "map"]);
    expect(openWindow).not.toHaveBeenCalled();
  });

  it("does not open when the client leaves state 4 before the queued transition", async () => {
    service.scheduleInWorldSurfaceTransition();
    service.inWorld = false;
    service.lastClientState = 5;
    await Promise.resolve();
    await Promise.resolve();

    expect(showCefWindows).not.toHaveBeenCalled();
  });
});

/**
 * A zone change replays the login states — 3 then 4 — so the arrival alone
 * cannot say whether the player just logged in or just crossed a loading
 * screen. Character select is what separates them.
 */
describe("auto-open gated on character select", () => {
  beforeEach(() => {
    hideAllCefWindows.mockReset().mockResolvedValue([]);
    showCefWindows.mockReset();
    openWindow.mockReset().mockResolvedValue(undefined);
    waitForBtuiMenuOnLoginEnabled.mockReset().mockResolvedValue(true);
    readAutoOpenWindows.mockReset().mockResolvedValue([{ windowName: "Map" }]);
    service.windowsToRestoreOnNextWorld = [];
    service.inWorld = true;
    service.autoOpenArmed = false;
    service.btMenuAutoOpenedForSession = false;
    service.windowsAutoOpenedForSession = false;
  });

  it("opens the configured windows when character select was passed", async () => {
    service.autoOpenArmed = true;
    await service.autoOpenForInGameState();

    expect(openWindow).toHaveBeenCalledWith(
      { WindowName: "BTMenu" },
      undefined,
      { forceShow: true },
    );
    expect(openWindow).toHaveBeenCalledWith({ WindowName: "Map" }, undefined, {
      forceShow: true,
    });
  });

  it("still attempts later configured windows when an earlier one fails", async () => {
    service.autoOpenArmed = true;
    waitForBtuiMenuOnLoginEnabled.mockResolvedValue(false);
    readAutoOpenWindows.mockResolvedValue([
      { windowName: "Map" },
      { windowName: "PositiveEffects" },
      { windowName: "NegativeEffects" },
    ]);
    openWindow.mockImplementation(async ({ WindowName }: any) => {
      if (WindowName === "Map") throw new Error("surface is not ready");
    });

    await service.autoOpenForInGameState();

    expect(openWindow.mock.calls.map(([dto]) => dto.WindowName)).toEqual([
      "Map",
      "PositiveEffects",
      "NegativeEffects",
    ]);
    expect(service.windowsAutoOpenedForSession).toBe(false);
    expect(service.autoOpenArmed).toBe(true);
  });

  it("opens nothing on a zone change, which never passes character select", async () => {
    await service.autoOpenForInGameState();

    expect(openWindow).not.toHaveBeenCalled();
  });

  it("stays closed on the zone changes that follow a login", async () => {
    service.autoOpenArmed = true;
    await service.autoOpenForInGameState();
    openWindow.mockClear();

    // Each zone replays the sweep on the way out and the entry on the way in.
    service.btMenuAutoOpenedForSession = false;
    service.windowsAutoOpenedForSession = false;
    await service.autoOpenForInGameState();

    expect(openWindow).not.toHaveBeenCalled();
  });

  it("still restores the player's own windows across a zone change", async () => {
    hideAllCefWindows.mockResolvedValue(["map"]);
    await service.sweepWindowsForCharacterSelect();

    await service.autoOpenForInGameState();

    expect(showCefWindows).toHaveBeenCalledWith(["map"]);
    expect(openWindow).not.toHaveBeenCalled();
  });

  it("keeps the arm when auto-open fails so a reconnect can retry", async () => {
    service.autoOpenArmed = true;
    readAutoOpenWindows.mockRejectedValueOnce(new Error("offline"));
    await service.autoOpenForInGameState();

    expect(service.autoOpenArmed).toBe(true);

    readAutoOpenWindows.mockResolvedValue([{ windowName: "Map" }]);
    await service.autoOpenForInGameState();

    expect(openWindow).toHaveBeenCalledWith({ WindowName: "Map" }, undefined, {
      forceShow: true,
    });
    expect(service.autoOpenArmed).toBe(false);
  });
});
