import { beforeEach, describe, expect, it, vi } from "vitest";

/**
 * In game the launcher is the one holding the realtime connection, and it puts
 * a CEF window on screen with a bare show command that carries no payload. A
 * request that names a tab — the server's Enhance window is the craft window on
 * its Enhance tab — therefore only reaches the window through the relayed
 * message these cover.
 */

vi.mock("../http/http", () => ({ isCefInGame: true, isTauri: false }));
vi.mock("../runtime", () => ({
  emit: vi.fn(),
  // The surface is in game here, so the shared store asks the launcher for its
  // snapshot as soon as it is imported.
  invoke: vi.fn().mockResolvedValue(undefined),
  listen: vi.fn(),
  hasElectronHost: () => false,
}));

const { handleServerMessage } = await import("./serverMessageRouter");
const { MessageType } = await import("../websockets/MessageType");

const openWindowMessage = (windowName: string, extraData?: unknown) => ({
  Type: MessageType.OpenWindow,
  Data: { WindowName: windowName },
  ExtraData: extraData,
});

const relayed = { relayToCefWindows: false, executeGlobalActions: false };

const captureExtraData = () => {
  const details: unknown[] = [];
  window.addEventListener("btui-window-extra-data", (event) =>
    details.push((event as CustomEvent).detail),
  );
  return details;
};

describe("targeted CEF window extra data", () => {
  beforeEach(() => {
    localStorage.clear();
    window.history.replaceState({}, "", "/btui/craft?btuiSurfaceKey=craft");
  });

  it("hands the craft surface the tab a payload-less Enhance open asks for", () => {
    const details = captureExtraData();

    handleServerMessage(openWindowMessage("Enhance"), relayed);

    expect(details).toEqual([{ tab: "Enhance" }]);
  });

  it("keeps the request's own payload alongside the tab", () => {
    const details = captureExtraData();

    handleServerMessage(
      openWindowMessage("Craft", { scale: 100, ordersTab: "town" }),
      relayed,
    );

    expect(details).toEqual([{ ordersTab: "town", tab: "Craft" }]);
  });

  it("leaves a surface the request is not aimed at alone", () => {
    window.history.replaceState({}, "", "/btui/map?btuiSurfaceKey=map");
    const details = captureExtraData();

    handleServerMessage(openWindowMessage("Enhance"), relayed);

    expect(details).toEqual([]);
  });

  it("still keeps existing state for a tabless window opened bare", () => {
    window.history.replaceState(
      {},
      "",
      "/btui/patchnotes?btuiSurfaceKey=patchnotes",
    );
    const details = captureExtraData();

    handleServerMessage(openWindowMessage("PatchNotes"), relayed);

    expect(details).toEqual([]);
  });
});
