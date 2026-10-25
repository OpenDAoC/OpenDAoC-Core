import { beforeEach, expect, it, vi } from "vitest";
import { httpGet, httpPost } from "../../http/http";
import { openWindow } from "../../websockets/handlers/OpenWindowHandler";
import {
  createChatLink,
  insertChatLink,
  openChatLink,
  resolveChatLink,
  type ChatLink,
} from "./api";
vi.mock("../../http/http", () => ({ httpGet: vi.fn(), httpPost: vi.fn() }));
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
