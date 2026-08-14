import { beforeEach, describe, expect, it, vi } from "vitest";

/**
 * The compass and BTMap both ask the server for the map object feed under the
 * name "Map". Closing one of them must not tell the server the other one has
 * gone away, which is what these cover.
 */

const send = vi.fn().mockResolvedValue(undefined);

vi.mock("@microsoft/signalr", () => ({
  HubConnectionState: { Connected: "Connected" },
  HubConnectionBuilder: class {},
  LogLevel: {},
}));
vi.mock("@microsoft/signalr-protocol-msgpack", () => ({
  MessagePackHubProtocol: class {},
}));
vi.mock("../http/http", () => ({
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
  openWindow: vi.fn(),
  setCefWindowVisibility: vi.fn(),
  hideAllCefWindows: vi.fn().mockResolvedValue([]),
  showCefWindows: vi.fn(),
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
  connection: unknown;
  connect: () => Promise<void>;
  setWindowOpen: (name: string, isOpen: boolean) => Promise<void>;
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
    send.mockClear();
    service.connection = { state: "Connected", connectionId: "c1", send };
    service.connect = async () => {};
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
});
