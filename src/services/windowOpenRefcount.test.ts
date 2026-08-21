import { beforeEach, describe, expect, it, vi } from "vitest";

/**
 * The compass and BTMap both ask the server for the map object feed under the
 * name "Map". Closing one of them must not tell the server the other one has
 * gone away, which is what these cover.
 */

const send = vi.fn().mockResolvedValue(undefined);
const invoke = vi.fn().mockResolvedValue(true);
const openWindow = vi.fn().mockResolvedValue(undefined);
const runtimeFlags = vi.hoisted(() => ({ companionWindow: false }));

vi.mock("@microsoft/signalr", () => ({
  HubConnectionState: { Connected: "Connected" },
  HubConnectionBuilder: class {},
  LogLevel: {},
}));
vi.mock("@microsoft/signalr-protocol-msgpack", () => ({
  MessagePackHubProtocol: class {},
}));
vi.mock("../runtime", () => ({
  invoke: (...args: unknown[]) => invoke(...args),
}));
vi.mock("../http/http", () => ({
  get isCompanionWindow() {
    return runtimeFlags.companionWindow;
  },
  isLauncherCefMode: false,
  isTauri: true,
  isCefInGame: false,
}));
vi.mock("../config", () => ({ CONFIG: {}, getLauncherHubUrl: () => "" }));
vi.mock("../auth/token", () => ({ getBTToken: async () => "token" }));
vi.mock("./serverMessageRouter", () => ({ handleServerMessage: vi.fn() }));
vi.mock("./btuiMenuOnLogin", () => ({
  waitForBtuiMenuOnLoginEnabled: vi.fn(),
  setBtuiMenuOnLoginEnabled: vi.fn(),
}));
vi.mock("../btui/autoOpenWindows", () => ({ readAutoOpenWindows: vi.fn() }));
vi.mock("../btui/api/player", () => ({ getPlayerInfo: vi.fn() }));
vi.mock("../websockets/handlers/OpenWindowHandler", () => ({
  openWindow,
  setCefWindowVisibility: vi.fn(),
  hideAllCefWindows: vi.fn().mockResolvedValue([]),
  showCefWindows: vi.fn(),
}));
vi.mock("../btui/floating-ui/settings", () => ({
  hasEnabledFloatingUiAppearance: vi.fn().mockReturnValue(true),
  isFloatingUiEventEnabled: vi.fn().mockReturnValue(true),
  readFloatingUiAppearanceSettings: vi.fn(),
  readFloatingUiEnabled: vi.fn().mockReturnValue(true),
}));
vi.mock("./cefRealtimeBridge", () => ({
  shouldProxyCefRealtime: false,
  relayCefRealtimeCommand: vi.fn(),
  subscribeCefServerMessages: vi.fn(),
  getBTRealtimeEventName: (type: unknown) => `bt-realtime-message:${type}`,
}));

const { signalRService } = await import("./signalRService");

const service = signalRService as unknown as {
  connection: unknown;
  connect: () => Promise<void>;
  setWindowOpen: (name: string, isOpen: boolean) => Promise<void>;
  inWorld: boolean;
  inWorldSurfaceReady: boolean;
  floatingUiOpenRequested: boolean;
  floatingUiInitialWindowPromise: Promise<void> | null;
  openWindows: Set<string>;
  openWindowHolders: Map<string, number>;
  ensureFloatingUiForCurrentGame: () => Promise<void>;
  disableFloatingUi: () => Promise<void>;
  releaseCompanionFloatingUiWindow: () => Promise<void>;
  pushFloatingUiEvent: (data: { type: number; amount: number }) => void;
};

const sentStates = () =>
  send.mock.calls
    .filter(([method]) => method === "SetWindowOpen")
    .map(([, payload]) => payload);

// The service is a singleton and its holder counts outlive a single test, so
// each case works on a window name of its own.
let nextWindowId = 0;
const uniqueWindow = () => `Map${(nextWindowId += 1)}`;

describe("setWindowOpen holder counting", () => {
  beforeEach(() => {
    runtimeFlags.companionWindow = false;
    send.mockClear();
    invoke.mockClear().mockResolvedValue(true);
    openWindow.mockClear().mockResolvedValue(undefined);
    service.connection = { state: "Connected", connectionId: "c1", send };
    service.connect = async () => {};
    service.inWorld = false;
    service.inWorldSurfaceReady = false;
    service.floatingUiOpenRequested = false;
    service.floatingUiInitialWindowPromise = null;
    service.openWindows.delete("FloatingUI");
    service.openWindowHolders.delete("FloatingUI");
  });

  it("keeps the map feed open while a second window still wants it", async () => {
    const name = uniqueWindow();
    await service.setWindowOpen(name, true);
    await service.setWindowOpen(name, true); // the compass joins BTMap
    await service.setWindowOpen(name, false); // the compass closes

    expect(sentStates()).not.toContainEqual({
      WindowName: name,
      IsOpen: false,
    });
  });

  it("closes the feed once the last window lets go", async () => {
    const name = uniqueWindow();
    await service.setWindowOpen(name, true);
    await service.setWindowOpen(name, true);
    await service.setWindowOpen(name, false);
    await service.setWindowOpen(name, false);

    expect(sentStates()).toContainEqual({ WindowName: name, IsOpen: false });
  });

  it("still closes a feed only one window ever held", async () => {
    const name = uniqueWindow();
    await service.setWindowOpen(name, true);
    await service.setWindowOpen(name, false);

    expect(sentStates()).toContainEqual({ WindowName: name, IsOpen: false });
  });

  it("does not let an unmatched close drive the count negative", async () => {
    const name = uniqueWindow();
    await service.setWindowOpen(name, false);
    await service.setWindowOpen(name, true);
    send.mockClear();
    await service.setWindowOpen(name, false);

    expect(sentStates()).toContainEqual({ WindowName: name, IsOpen: false });
  });

  it("forwards companion holder changes to the launcher's realtime session", async () => {
    runtimeFlags.companionWindow = true;
    service.connection = null;

    await service.setWindowOpen("Map", true);

    expect(invoke).toHaveBeenCalledWith("set_companion_window_open", {
      windowName: "Map",
      isOpen: true,
    });
    expect(send).not.toHaveBeenCalled();
  });

  it("creates and registers companion Floating UI when enabled mid-session", async () => {
    service.inWorld = true;
    service.inWorldSurfaceReady = true;

    await (
      signalRService as unknown as {
        ensureFloatingUiForCurrentGame: () => Promise<void>;
      }
    ).ensureFloatingUiForCurrentGame();

    expect(invoke).toHaveBeenCalledWith("is_game_running");
    expect(openWindow).toHaveBeenCalledWith(
      { WindowName: "FloatingUI" },
      undefined,
      { forceShow: true },
    );
    await vi.waitFor(() =>
      expect(sentStates()).toContainEqual({
        WindowName: "FloatingUI",
        IsOpen: true,
      }),
    );

    await service.disableFloatingUi();
    expect(service.openWindows.has("FloatingUI")).toBe(false);

    await service.ensureFloatingUiForCurrentGame();
    expect(openWindow).toHaveBeenCalledTimes(2);
    await vi.waitFor(() =>
      expect(sentStates()).toContainEqual({
        WindowName: "FloatingUI",
        IsOpen: true,
      }),
    );
  });

  it("does not recreate Floating UI after leaving the world", () => {
    service.inWorld = false;

    service.pushFloatingUiEvent({ type: 1, amount: 42 });

    expect(openWindow).not.toHaveBeenCalled();
    expect(invoke).not.toHaveBeenCalledWith("send_floating_ui_batch", {
      events: expect.anything(),
    });
  });

  it("releases the Floating UI server holder during a world exit", async () => {
    service.inWorld = true;
    await service.setWindowOpen("FloatingUI", true);
    send.mockClear();

    await service.releaseCompanionFloatingUiWindow();

    expect(sentStates()).toContainEqual({
      WindowName: "FloatingUI",
      IsOpen: false,
    });
    expect(service.openWindows.has("FloatingUI")).toBe(false);
  });
});
