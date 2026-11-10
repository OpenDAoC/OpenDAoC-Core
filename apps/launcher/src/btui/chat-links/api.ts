import {
  httpGet,
  httpPost,
  isCompanionWindow,
  isCefInGame,
} from "../../http/http";
import { invoke } from "../../runtime";
import { openWindow } from "../../websockets/handlers/OpenWindowHandler";
import type { InventoryItem } from "../auctionhouse";

export type LinkRequest =
  | { kind: "item"; slot: number; expectedName: string }
  | { kind: "wiki"; pageId: string }
  | { kind: "location"; zoneId: number; x: number; y: number; z?: number }
  | { kind: "quest"; questId: number };
export interface ChatLink {
  id: string;
  // "patchnotes" is server-issued only (login prompt); players cannot create it.
  kind: LinkRequest["kind"] | "patchnotes";
  label: string;
  text: string;
  createdAt: string;
  item?: InventoryItem;
  pageId?: string;
  questId?: number;
  location?: {
    zoneId: number;
    zoneName: string;
    regionId: number;
    x: number;
    y: number;
    z: number;
  };
}
export interface LinkResult {
  success: boolean;
  link?: ChatLink;
  playerLevel?: number;
}
export const isChatLinkId = (id: string) => /^[0-9a-f]{24}$/.test(id);
export async function createChatLink(request: LinkRequest): Promise<ChatLink> {
  const result: LinkResult = await httpPost("/chat/links/create", request);
  if (!result?.success || !result.link || !isChatLinkId(result.link.id))
    throw new Error("Could not create this link.");
  return result.link;
}
export function insertChatLink(
  link: ChatLink,
  openDraft = true,
  requestId = 0,
): void {
  if (!window.btuiHost?.insertChatLink?.(link.text, openDraft, requestId))
    throw new Error(
      "Open the game through the matching launcher to insert chat links.",
    );
}
export async function linkInChat(
  request: LinkRequest,
): Promise<"copied" | "inserted"> {
  const link = await createChatLink(request);
  if (isCompanionWindow) {
    await navigator.clipboard.writeText(link.text);
    return "copied";
  }
  insertChatLink(link);
  return "inserted";
}
export async function openChatLink(link: ChatLink): Promise<void> {
  // The server pushes the window itself (it owns the notes payload), which
  // works the same in-game and in the companion.
  if (link.kind === "patchnotes") {
    await httpPost("/patchnotes/open", {});
    return;
  }
  if (
    isCefInGame &&
    new URLSearchParams(window.location.search).get("btuiPresentation") ===
      "companion"
  ) {
    if (link.kind !== "item")
      await invoke("open_companion_chat_link", { link });
    return;
  }
  if (link.kind === "wiki" && link.pageId)
    await openWindow(
      { WindowName: "Wiki" },
      { wikiPageId: link.pageId },
      { forceShow: true },
    );
  else if (link.kind === "location" && link.location)
    await openWindow(
      { WindowName: "Map" },
      { sharedLocation: { ...link.location, id: link.id } },
      { forceShow: true },
    );
  else if (link.kind === "quest" && link.questId)
    await openWindow(
      { WindowName: "Map" },
      { sharedQuestId: link.questId },
      { forceShow: true },
    );
}
export async function resolveChatLink(id: string): Promise<LinkResult> {
  if (!isChatLinkId(id)) return { success: false };
  return httpGet(`/chat/links?id=${id}`);
}
