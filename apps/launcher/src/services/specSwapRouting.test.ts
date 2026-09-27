import { beforeEach, expect, it, vi } from "vitest";

const host = vi.hoisted(() => ({ cef: false }));
vi.mock("../http/http", () => ({
  get isCefInGame() {
    return host.cef;
  },
  isTauri: false,
}));
vi.mock("../runtime", () => ({
  emit: vi.fn(),
  invoke: vi.fn().mockResolvedValue({ ok: true }),
  listen: vi.fn(),
  hasElectronHost: () => true,
}));

const { handleServerMessage } = await import("./serverMessageRouter");
const { MessageType } = await import("../websockets/MessageType");
const { invoke } = await import("../runtime");
const message = {
  Type: MessageType.SpecSwap,
  Data: {
    characterName: "Hero",
    previousSpecSwapId: 1,
    newSpecSwapId: 2,
    swapId: "unique-swap",
  },
};

beforeEach(() => {
  vi.clearAllMocks();
  host.cef = false;
});

it("forwards the notification ID to the host that owns the INI", () => {
  handleServerMessage(message, { relayToCefWindows: false });
  expect(invoke).toHaveBeenCalledWith("handle_spec_swap_ini", message.Data);
});

it("does not rotate INIs again in every relayed CEF window", () => {
  host.cef = true;
  handleServerMessage(message, {
    relayToCefWindows: false,
    executeGlobalActions: false,
  });
  expect(invoke).not.toHaveBeenCalled();
});

it("lets a directly connected desktop companion hand the swap to the shared host", () => {
  handleServerMessage(message, {
    relayToCefWindows: false,
    executeGlobalActions: false,
  });
  expect(invoke).toHaveBeenCalledWith("handle_spec_swap_ini", message.Data);
});
