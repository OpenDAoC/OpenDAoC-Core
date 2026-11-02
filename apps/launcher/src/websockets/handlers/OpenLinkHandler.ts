import { openExternal } from "../../runtime";
import { getCharacterClassName } from "../../data/CharacterClasses.ts";

interface LinkMessage {
  Link: string;
  Param?: string;
}

function isDiscordInviteUrl(value: string): boolean {
  try {
    const url = new URL(value);
    const isDiscordHost =
      url.hostname === "discord.gg" ||
      url.hostname === "discord.com" ||
      url.hostname === "www.discord.com";
    const isInvitePath =
      url.hostname === "discord.gg"
        ? /^\/[A-Za-z0-9_-]+\/?$/.test(url.pathname)
        : /^\/invite\/[A-Za-z0-9_-]+\/?$/.test(url.pathname);
    return url.protocol === "https:" && isDiscordHost && isInvitePath;
  } catch {
    return false;
  }
}

export const LINK_URLS = {
  wiki: "https://blackthorn-daoc.com/wiki",
  discord:
    "https://discord.com/channels/1115374284228010069/1128037783391449098",
  rules: "https://blackthorn-daoc.com/rules",
  herald: "https://herald.blackthorn-daoc.com/",
  charbuilder: "https://blackthorn-daoc.com/class",
  community: "https://blackthorn-daoc.com/community",
} as const;

//export const openWindow = async (dto: Dto, extraData?: any) => {

export const handleOpenLink = async (data: LinkMessage) => {
  if (!data.Link) {
    console.warn("[OpenLinkHandler] Message received without Link property");
    return;
  }

  console.debug(`[OpenLinkHandler] Opening link: ${data.Link}`);

  try {
    const linkType = data.Link.toLowerCase();
    switch (linkType) {
      case "discord":
        void openExternal(LINK_URLS.discord);
        break;
      case "discordinvite":
        if (!data.Param || !isDiscordInviteUrl(data.Param)) {
          console.warn("[OpenLinkHandler] Invalid Discord invite URL");
          break;
        }
        void openExternal(data.Param);
        break;
      case "wiki":
        void openExternal(LINK_URLS.wiki);
        break;
      case "rules":
        void openExternal(LINK_URLS.rules);
        break;
      case "herald":
        void openExternal(LINK_URLS.herald);
        break;
      case "community":
        void openExternal(LINK_URLS.community);
        break;
      case "charbuilder":
        let baseUrl = LINK_URLS.charbuilder;
        if (data.Param) {
          const classId = parseInt(data.Param);
          const className = getCharacterClassName(classId);
          if (className) {
            let classSpecificUrl = `${baseUrl}/${className}`;
            void openExternal(classSpecificUrl);
            return;
          }
        }
        void openExternal(baseUrl);
        break;
      default:
        console.warn(`[OpenLinkHandler] Unknown link type: ${data.Link}`);
    }
  } catch (error) {
    console.error(`[OpenLinkHandler] Failed to open link: ${error}`);
  }
};
