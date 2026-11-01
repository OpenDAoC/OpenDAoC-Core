import { beforeEach, expect, it, vi } from "vitest";
import { httpGet, httpPost } from "../../http/http";
import { openWindow } from "../../websockets/handlers/OpenWindowHandler";
import { invoke } from "../../runtime";
import {
  createChatLink,
  insertChatLink,
  linkInChat,
  openChatLink,
  resolveChatLink,
  type ChatLink,
} from "./api";
const mode = vi.hoisted(() => ({ companion: false, cef: false }));
vi.mock("../../http/http", () => ({
  httpGet: vi.fn(),
  httpPost: vi.fn(),
  get isCompanionWindow() {
    return mode.companion;
  },
  get isCefInGame() {
    return mode.cef;
  },
}));
vi.mock("../../runtime", () => ({ invoke: vi.fn() }));
vi.mock("../../websockets/handlers/OpenWindowHandler", () => ({
  openWindow: vi.fn(),
}));
const id = "0123456789abcdef01234567";
const base: ChatLink = {
  id,
  label: "Example",
  text: `[Example|${id}]`,
  createdAt: "now",
  kind: "item",
};
beforeEach(() => {
  vi.clearAllMocks();
  delete window.btuiHost;
  mode.companion = mode.cef = false;
  window.history.replaceState({}, "", "/");
});
it("copies the server-issued Wiki reference in Companion without a CEF insertion API", async () => {
  mode.companion = true;
  const wiki = { ...base, kind: "wiki", pageId: "a".repeat(32) };
  vi.mocked(httpPost).mockResolvedValue({ success: true, link: wiki });
  const writeText = vi.fn().mockResolvedValue(undefined);
  Object.defineProperty(navigator, "clipboard", {
    configurable: true,
    value: { writeText },
  });
  expect(await linkInChat({ kind: "wiki", pageId: wiki.pageId })).toBe(
    "copied",
  );
  expect(writeText).toHaveBeenCalledWith(base.text);
});
it("reports a clipboard failure instead of claiming the link was copied", async () => {
  mode.companion = true;
  vi.mocked(httpPost).mockResolvedValue({ success: true, link: base });
  Object.defineProperty(navigator, "clipboard", {
    configurable: true,
    value: {
      writeText: vi.fn().mockRejectedValue(new Error("Clipboard unavailable")),
    },
  });
  await expect(
    linkInChat({ kind: "item", slot: 40, expectedName: "Example" }),
  ).rejects.toThrow("Clipboard unavailable");
});
it("opens a native chat Wiki link on the Companion display", async () => {
  mode.cef = true;
  window.history.replaceState({}, "", "/?btuiPresentation=companion");
  const wiki = { ...base, kind: "wiki" as const, pageId: "a".repeat(32) };
  await openChatLink(wiki);
  expect(invoke).toHaveBeenCalledWith("open_companion_chat_link", {
    link: wiki,
  });
  expect(openWindow).not.toHaveBeenCalled();
});
it("never looks up ordinary names or malformed IDs", async () => {
  expect(await resolveChatLink("Sword")).toEqual({ success: false });
  expect(await resolveChatLink("../" + id)).toEqual({ success: false });
  expect(httpGet).not.toHaveBeenCalled();
});
it("creates from the selected slot and inserts the returned reference into the draft", async () => {
  vi.mocked(httpPost).mockResolvedValue({ success: true, link: base });
  const result = await createChatLink({
    kind: "item",
    slot: 40,
    expectedName: "Example",
  });
  expect(httpPost).toHaveBeenCalledWith("/chat/links/create", {
    kind: "item",
    slot: 40,
    expectedName: "Example",
  });
  const insert = vi.fn(() => true);
  window.btuiHost = { insertChatLink: insert } as any;
  insertChatLink(result, false, 42);
  expect(insert).toHaveBeenCalledWith(base.text, false, 42);
});
it("opens a wiki by stable ID", async () => {
  await openChatLink({ ...base, kind: "wiki", pageId: "a".repeat(32) });
  expect(openWindow).toHaveBeenCalledWith(
    { WindowName: "Wiki" },
    { wikiPageId: "a".repeat(32) },
    { forceShow: true },
  );
});
it("opens the exact zone and pin without issuing a teleport", async () => {
  const location = {
    zoneId: 101,
    zoneName: "Hadrian's Wall",
    regionId: 100,
    x: 1200,
    y: 1800,
    z: 20,
  };
  await openChatLink({ ...base, kind: "location", location });
  expect(openWindow).toHaveBeenCalledWith(
    { WindowName: "Map" },
    { sharedLocation: { ...location, id } },
    { forceShow: true },
  );
});
it("opens quest ID for the recipient's own quest catalog", async () => {
  await openChatLink({ ...base, kind: "quest", questId: 123 });
  expect(openWindow).toHaveBeenCalledWith(
    { WindowName: "Map" },
    { sharedQuestId: 123 },
    { forceShow: true },
  );
});
