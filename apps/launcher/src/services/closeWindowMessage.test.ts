import { beforeEach, describe, expect, it, vi } from "vitest";

/**
 * The server closes an NPC-opened window when the player walks out of range.
 * The launcher renderer acts on it; companion surfaces only relay.
 */

const closeWindow = vi.fn().mockResolvedValue(undefined);

vi.mock("../http/http", () => ({ isCefInGame: false, isTauri: false }));
vi.mock("../runtime", () => ({
  emit: vi.fn(),
  invoke: vi.fn().mockResolvedValue(undefined),
  listen: vi.fn(),
  hasElectronHost: () => false,
}));
vi.mock("../websockets/handlers/OpenWindowHandler", async (importOriginal) => ({
  ...(await importOriginal<
    typeof import("../websockets/handlers/OpenWindowHandler")
  >()),
  closeWindow,
}));

const { handleServerMessage } = await import("./serverMessageRouter");
const { MessageType } = await import("../websockets/MessageType");

const closeMessage = (windowName?: string) => ({
  Type: MessageType.CloseWindow,
  Data: windowName ? { WindowName: windowName } : {},
});

describe("server close window message", () => {
  beforeEach(() => closeWindow.mockClear());

  it("closes the named window", () => {
    handleServerMessage(closeMessage("Guild"));

    expect(closeWindow).toHaveBeenCalledWith("Guild");
  });

  it("ignores a close that names no window", () => {
    handleServerMessage(closeMessage());

    expect(closeWindow).not.toHaveBeenCalled();
  });

  it("does nothing on companion surfaces that only relay", () => {
    handleServerMessage(closeMessage("Guild"), {
      relayToCefWindows: false,
      executeGlobalActions: false,
    });

    expect(closeWindow).not.toHaveBeenCalled();
  });
});
