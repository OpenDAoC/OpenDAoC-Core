import "./../shared.css";
import "./../components/tooltip.css";

import * as React from "react";
import { useEffect, useMemo, useRef, useState } from "react";
import BTUIWindow from "../components/BTUIWindow";
import BTInput from "../components/BTInput";
import ItemTooltip from "../components/ItemTooltip";
import { getPublicPlayerInfo, PublicPlayerInfo } from "../api/player";
import { InventoryItem } from "../auctionhouse";
import { WindowType, getItemImageUrl2 } from "../../util";
import { usePlayerInventory } from "../../hooks/usePlayerInventory";
import { useListen } from "../../hooks/useListen";
import { signalRService } from "../../services/signalRService";
import { MessageType } from "../../websockets/MessageType";
import { openWindow } from "../../websockets/handlers/OpenWindowHandler";
import { isTauri } from "../../http/http";
import { writeWindowExtraData } from "../windowExtraData";
import { BTTooltip } from "../design-system";

type ChatChannel =
  | "Say"
  | "Group"
  | "Guild"
  | "Alliance"
  | "Trade"
  | "Loyalist";
type ChatTabKind = "channel" | "friend" | "app";

interface ChatCommand {
  command: string;
  args: string;
  description: string;
  channel?: ChatChannel;
}

interface ChatItem extends InventoryItem {
  rarity?: string;
}

interface ChatToken {
  type: "text" | "item" | "location" | "player" | "command";
  text: string;
  itemId?: string;
  location?: ChatLocation;
}

interface ChatMessage {
  id: number;
  time: string;
  channel: ChatChannel | "Tell" | "System";
  from?: string;
  tokens: ChatToken[];
  raw?: string;
  recipient?: string;
  chatType?: string;
  canPin?: boolean;
}

interface HotlinkTooltip {
  itemId: string;
  x: number;
  y: number;
  pinned: boolean;
}

interface LocationTooltip {
  location: ChatLocation;
  x: number;
  y: number;
  pinned: boolean;
}

interface PlayerContextMenu {
  playerName: string;
  x: number;
  y: number;
}

interface PlayerInfoPopover {
  playerName: string;
  x: number;
  y: number;
  loading: boolean;
  info?: PublicPlayerInfo;
  error?: string;
}

interface ChatSettingsPopover {
  x: number;
  y: number;
}

interface ChatTab {
  id: string;
  label: string;
  kind: ChatTabKind;
  channel?: ChatChannel;
  friendName?: string;
  jsxSource?: string;
  showSystem?: boolean;
  showTells?: boolean;
  chatTypeFilters?: string[];
}

interface TabContextMenu {
  tabId: string;
  x: number;
  y: number;
}

interface ChatSettings {
  showTimestamps: boolean;
  showSystemMessages: boolean;
  showTellsInChannelTabs: boolean;
  compactRows: boolean;
}

interface ChatLocation {
  zoneId: number;
  zoneName: string;
  x: number;
  y: number;
  z: number;
}

const SIZE = {
  Width: 640,
  Height: 420,
};

const clampPopoverPosition = (value: number, max: number) =>
  Math.max(6, Math.min(value, max));

const defaultTabs: ChatTab[] = [
  { id: "guild", label: "Guild", kind: "channel", channel: "Guild" },
  { id: "group", label: "Group", kind: "channel", channel: "Group" },
  { id: "say", label: "Say", kind: "channel", channel: "Say" },
  { id: "trade", label: "Trade", kind: "channel", channel: "Trade" },
];

const BT_CHAT_TABS_STORAGE_KEY = "btuiChatTabs";
const BT_CHAT_ACTIVE_TAB_STORAGE_KEY = "btuiChatActiveTabId";

const defaultSettings: ChatSettings = {
  showTimestamps: true,
  showSystemMessages: true,
  showTellsInChannelTabs: true,
  compactRows: false,
};

const MAX_CHAT_MESSAGES = 500;

const chatTypeOptions = [
  "CT_Say",
  "CT_Send",
  "CT_Group",
  "CT_Guild",
  "CT_Broadcast",
  "CT_Emote",
  "CT_Help",
  "CT_Chat",
  "CT_Advise",
  "CT_Officer",
  "CT_Alliance",
  "CT_BattleGroup",
  "CT_BattleGroupLeader",
  "CT_Staff",
  "CT_LookingForGroup",
  "CT_Trade",
  "CT_Spell",
  "CT_YouHit",
  "CT_System",
  "CT_Items",
  "CT_Merchant",
  "CT_YourDeath",
  "CT_OthersDeath",
  "CT_OthersCombat",
  "CT_ResistsChanged",
  "CT_SpellExpires",
  "CT_Loot",
  "CT_SpellResisted",
  "CT_Important",
  "CT_Damaged",
  "CT_Action",
  "CT_SpellPulse",
  "CT_KilledByAlb",
  "CT_KilledByMid",
  "CT_KilledByHib",
  "CT_SocialInterface",
  "CT_ScreenCenter",
  "CT_ScreenCenterSmaller",
  "CT_ScreenCenter_And_CT_System",
  "CT_ScreenCenterSmaller_And_CT_System",
] as const;

const channelDefaultChatType: Record<ChatChannel, string[]> = {
  Say: ["CT_Say"],
  Group: ["CT_Group"],
  Guild: ["CT_Guild", "CT_Officer"],
  Alliance: ["CT_Alliance"],
  Trade: ["CT_Trade", "CT_Broadcast", "CT_LookingForGroup"],
  Loyalist: ["CT_Chat"],
};

const commands: ChatCommand[] = [
  {
    command: "/say",
    args: "<message>",
    description: "Speak to nearby players",
    channel: "Say",
  },
  {
    command: "/send",
    args: "<player> <message>",
    description: "Send a private message",
  },
  {
    command: "/reply",
    args: "<message>",
    description: "Reply to the last tell",
  },
  {
    command: "/invite",
    args: "<player>",
    description: "Invite a player to your group",
    channel: "Group",
  },
  {
    command: "/disband",
    args: "",
    description: "Leave your current group",
    channel: "Group",
  },
  {
    command: "/gc invite",
    args: "<player>",
    description: "Invite a player to your guild",
    channel: "Guild",
  },
  {
    command: "/gc promote",
    args: "<player>",
    description: "Promote a guild member",
    channel: "Guild",
  },
  {
    command: "/loyalist",
    args: "<message>",
    description: "Speak to Loyalist II+ realm-mates",
    channel: "Loyalist",
  },
  {
    command: "/who",
    args: "<name|zone|class>",
    description: "Search online players",
  },
  {
    command: "/macro",
    args: "<name> <command>",
    description: "Create a quickbar macro",
  },
];

const hotlinkItems: ChatItem[] = [
  {
    id_nb: "gleaming-short-sword",
    objectId: "chat-item-1",
    name: "Gleaming Short Sword",
    model: 1,
    price: 12500,
    secondsSinceList: 0,
    count: 1,
    level: 18,
    isTradable: true,
    object_type: 3,
    item_type: 10,
    hand: 0,
    dps_af: 42,
    spd_abs: 24,
    conditionPercent: 100,
    quality: 98,
    damage_type: 2,
    bonus1: 6,
    bonus1Type: 1,
    bonus2: 4,
    bonus2Type: 4,
    rarity: "daoc-blue",
  },
  {
    id_nb: "ashwood-focus-staff",
    objectId: "chat-item-2",
    name: "Ashwood Focus Staff",
    model: 5,
    price: 28400,
    secondsSinceList: 0,
    count: 1,
    level: 32,
    isTradable: true,
    object_type: 8,
    item_type: 12,
    hand: 0,
    dps_af: 86,
    spd_abs: 50,
    conditionPercent: 100,
    quality: 99,
    damage_type: 1,
    bonus1: 8,
    bonus1Type: 5,
    bonus2: 6,
    bonus2Type: 120,
    rarity: "daoc-yellow",
  },
  {
    id_nb: "ember-woven-cloak",
    objectId: "chat-item-3",
    name: "Ember-Woven Cloak",
    model: 12,
    price: 51600,
    secondsSinceList: 0,
    count: 1,
    level: 47,
    isTradable: true,
    object_type: 41,
    item_type: 26,
    hand: 0,
    dps_af: 0,
    spd_abs: 0,
    conditionPercent: 100,
    quality: 100,
    bonus1: 7,
    bonus1Type: 15,
    bonus2: 40,
    bonus2Type: 10,
    bonus3: 3,
    bonus3Type: 198,
    rarity: "daoc-purple",
  },
];

const starterMessages: ChatMessage[] = [];

const getChannelColor = (channel: ChatMessage["channel"]) => {
  switch (channel) {
    case "Group":
      return "text-sky-300";
    case "Guild":
      return "text-emerald-300";
    case "Alliance":
      return "text-lime-300";
    case "Trade":
      return "text-amber-300";
    case "Loyalist":
      return "text-[#d5bb78]";
    case "System":
      return "daoc-yellow";
    default:
      return "text-white";
  }
};

const getItemLinkId = (item: ChatItem) =>
  item.objectId || item.id_nb || String(item.slot ?? item.name);

const buildItemLink = (item: ChatItem) =>
  `[item:${getItemLinkId(item)}:${item.name.replace(/\]/g, "")}]`;

const getActiveItemQuery = (value: string) => {
  const openIndex = value.lastIndexOf("[item:");
  if (openIndex === -1) return null;
  const closeIndex = value.indexOf("]", openIndex);
  if (closeIndex !== -1) return null;

  return {
    start: openIndex,
    query: value.slice(openIndex + "[item:".length),
  };
};

const tokenizeInput = (input: string): ChatToken[] => {
  const tokens: ChatToken[] = [];
  const regex =
    /\[item:([^:\]]+):([^\]]+)\]|\[location:(\d+):(-?\d+):(-?\d+):(-?\d+):([^\]]+)\]/g;
  let cursor = 0;
  let match: RegExpExecArray | null;

  while ((match = regex.exec(input)) !== null) {
    if (match.index > cursor) {
      tokens.push({ type: "text", text: input.slice(cursor, match.index) });
    }
    if (match[1]) {
      tokens.push({ type: "item", itemId: match[1], text: match[2] });
    } else {
      const zoneName = decodeURIComponent(match[7] || "Unknown");
      tokens.push({
        type: "location",
        text: zoneName,
        location: {
          zoneId: Number(match[3]),
          x: Number(match[4]),
          y: Number(match[5]),
          z: Number(match[6]),
          zoneName,
        },
      });
    }
    cursor = match.index + match[0].length;
  }

  if (cursor < input.length) {
    tokens.push({ type: "text", text: input.slice(cursor) });
  }

  return tokens.length ? tokens : [{ type: "text", text: input }];
};

const renderInputPreview = (input: string) =>
  input
    .replace(/\[item:[^:\]]+:([^\]]+)\]/g, "[$1]")
    .replace(/\[(location|here)\]/gi, "[$1]");

const getGameChatText = (input: string) => input;

const getItemSuggestionMeta = (item: ChatItem) => {
  const parts = [];
  if (item.level) parts.push(`Lvl ${item.level}`);
  if (item.count && item.count > 1) parts.push(`x${item.count}`);
  return parts.join(" ");
};

const isCommandInvocation = (input: string, command: string) => {
  const value = input.toLowerCase();
  const candidate = command.toLowerCase();
  return value === candidate || value.startsWith(`${candidate} `);
};

const normalizeChannel = (channel: unknown): ChatMessage["channel"] => {
  if (typeof channel !== "string") return "System";
  if (
    channel === "Say" ||
    channel === "Group" ||
    channel === "Guild" ||
    channel === "Alliance" ||
    channel === "Trade" ||
    channel === "Loyalist" ||
    channel === "Tell" ||
    channel === "System"
  ) {
    return channel;
  }

  return "System";
};

const loadChatTabs = () => {
  try {
    const stored = localStorage.getItem(BT_CHAT_TABS_STORAGE_KEY);
    if (!stored) return defaultTabs;
    const parsed = JSON.parse(stored);
    return Array.isArray(parsed) && parsed.length > 0
      ? (parsed as ChatTab[])
      : defaultTabs;
  } catch {
    return defaultTabs;
  }
};

const loadActiveChatTabId = (tabs: ChatTab[]) => {
  try {
    const stored = localStorage.getItem(BT_CHAT_ACTIVE_TAB_STORAGE_KEY);
    return stored && tabs.some((tab) => tab.id === stored)
      ? stored
      : tabs[0]?.id;
  } catch {
    return tabs[0]?.id;
  }
};

const loadChatSettings = () => {
  try {
    const stored = localStorage.getItem("btuiChatSettings");
    return stored
      ? { ...defaultSettings, ...JSON.parse(stored) }
      : defaultSettings;
  } catch {
    return defaultSettings;
  }
};

const getTabRouteLabel = (tab: ChatTab) => {
  if (tab.kind === "app") return "BTChat app";
  if (tab.kind === "friend") return `/send ${tab.friendName || ""}`;
  return tab.channel || "Say";
};

const getDefaultChatTypeFilters = (tab: ChatTab, settings: ChatSettings) => {
  if (tab.kind === "app") return [];

  const filters =
    tab.kind === "friend"
      ? ["CT_Send"]
      : (channelDefaultChatType[tab.channel || "Say"] ?? ["CT_Say"]);

  return Array.from(
    new Set([
      ...filters,
      ...(settings.showSystemMessages ? ["CT_System", "CT_Important"] : []),
      ...(tab.kind === "channel" && settings.showTellsInChannelTabs
        ? ["CT_Send"]
        : []),
    ]),
  );
};

const getMessageChatType = (message: ChatMessage) => {
  if (message.chatType) return message.chatType;
  switch (message.channel) {
    case "Tell":
      return "CT_Send";
    case "System":
      return "CT_System";
    default:
      return channelDefaultChatType[message.channel]?.[0] ?? "CT_Say";
  }
};

const formatChatTimestamp = (value: unknown) => {
  const parsed =
    typeof value === "string" || typeof value === "number"
      ? new Date(value)
      : new Date();
  const timestamp = Number.isNaN(parsed.getTime()) ? new Date() : parsed;

  return timestamp.toLocaleTimeString([], {
    hour: "2-digit",
    minute: "2-digit",
  });
};

const getStringValue = (value: unknown) =>
  typeof value === "string" ? value : undefined;

const normalizeAppTabId = (name: string) =>
  `app-${
    name
      .trim()
      .toLowerCase()
      .replace(/[^a-z0-9_-]+/g, "-") || "tab"
  }`;

const isIdentifierStart = (value: string) => /[A-Za-z_$]/.test(value);

const skipWhitespace = (source: string, index: number) => {
  let cursor = index;
  while (/\s/.test(source[cursor] || "")) cursor += 1;
  return cursor;
};

const readQuoted = (source: string, index: number) => {
  const quote = source[index];
  let cursor = index + 1;

  while (cursor < source.length) {
    if (source[cursor] === "\\") {
      cursor += 2;
      continue;
    }

    if (source[cursor] === quote) {
      return {
        value: source.slice(index + 1, cursor),
        end: cursor + 1,
      };
    }

    cursor += 1;
  }

  throw new Error("Unterminated string in BTChat app source.");
};

const readBalancedExpression = (source: string, index: number) => {
  let cursor = index;
  let depth = 0;

  while (cursor < source.length) {
    const char = source[cursor];
    const next = source[cursor + 1];

    if (char === '"' || char === "'" || char === "`") {
      cursor = readQuoted(source, cursor).end;
      continue;
    }

    if (char === "/" && next === "/") {
      cursor = source.indexOf("\n", cursor + 2);
      if (cursor === -1) cursor = source.length;
      continue;
    }

    if (char === "/" && next === "*") {
      const commentEnd = source.indexOf("*/", cursor + 2);
      cursor = commentEnd === -1 ? source.length : commentEnd + 2;
      continue;
    }

    if (char === "{") depth += 1;
    if (char === "}") {
      depth -= 1;
      if (depth === 0) {
        return {
          value: source.slice(index + 1, cursor),
          end: cursor + 1,
        };
      }
    }

    cursor += 1;
  }

  throw new Error("Unterminated expression in BTChat app source.");
};

const readJsxName = (source: string, index: number) => {
  let cursor = index;

  if (!isIdentifierStart(source[cursor] || "")) {
    throw new Error("Invalid JSX tag in BTChat app source.");
  }

  cursor += 1;
  while (cursor < source.length && /[A-Za-z0-9_$:.-]/.test(source[cursor])) {
    cursor += 1;
  }

  return {
    value: source.slice(index, cursor),
    end: cursor,
  };
};

const jsxTagToRuntime = (tag: string) => {
  if (tag === "Fragment" || tag === "React.Fragment") return "React.Fragment";
  return /^[a-z]/.test(tag) || tag.includes("-") || tag.includes(":")
    ? JSON.stringify(tag)
    : tag;
};

const jsxPropKeyToRuntime = (key: string) =>
  /^[A-Za-z_$][A-Za-z0-9_$]*$/.test(key) ? key : JSON.stringify(key);

const parseJsxNode = (
  source: string,
  index: number,
): { code: string; end: number } => {
  let cursor = index + 1;

  if (source[cursor] === ">") {
    cursor += 1;
    const children: string[] = [];

    while (cursor < source.length) {
      if (source.startsWith("</>", cursor)) {
        return {
          code: `React.createElement(React.Fragment, null${
            children.length ? `, ${children.join(", ")}` : ""
          })`,
          end: cursor + 3,
        };
      }

      const child = parseJsxChild(source, cursor);
      if (!child) break;
      cursor = child.end;
      if (child.code) children.push(child.code);
    }

    throw new Error("Unclosed JSX fragment in BTChat app source.");
  }

  const tag = readJsxName(source, cursor);
  const tagName = tag.value;
  cursor = tag.end;

  const propObjects: string[] = [];
  const propEntries: string[] = [];

  while (cursor < source.length) {
    cursor = skipWhitespace(source, cursor);

    if (source.startsWith("/>", cursor)) {
      cursor += 2;
      const props = buildJsxProps(propEntries, propObjects);
      return {
        code: `React.createElement(${jsxTagToRuntime(tagName)}, ${props})`,
        end: cursor,
      };
    }

    if (source[cursor] === ">") {
      cursor += 1;
      break;
    }

    if (source.startsWith("{...", cursor)) {
      const spread = readBalancedExpression(source, cursor);
      propObjects.push(`(${spread.value.trim().slice(3)})`);
      cursor = spread.end;
      continue;
    }

    const prop = readJsxName(source, cursor);
    cursor = skipWhitespace(source, prop.end);

    let value = "true";
    if (source[cursor] === "=") {
      cursor = skipWhitespace(source, cursor + 1);
      if (source[cursor] === '"' || source[cursor] === "'") {
        const quoted = readQuoted(source, cursor);
        value = JSON.stringify(quoted.value);
        cursor = quoted.end;
      } else if (source[cursor] === "{") {
        const expression = readBalancedExpression(source, cursor);
        value = `(${transformJsxSource(expression.value.trim())})`;
        cursor = expression.end;
      } else {
        throw new Error("Unsupported JSX prop value in BTChat app source.");
      }
    }

    propEntries.push(`${jsxPropKeyToRuntime(prop.value)}: ${value}`);
  }

  const children: string[] = [];

  while (cursor < source.length) {
    if (source.startsWith(`</${tagName}`, cursor)) {
      cursor = source.indexOf(">", cursor);
      if (cursor === -1) {
        throw new Error("Unclosed JSX tag in BTChat app source.");
      }

      cursor += 1;
      const props = buildJsxProps(propEntries, propObjects);
      return {
        code: `React.createElement(${jsxTagToRuntime(tagName)}, ${props}${
          children.length ? `, ${children.join(", ")}` : ""
        })`,
        end: cursor,
      };
    }

    const child = parseJsxChild(source, cursor);
    if (!child) break;
    cursor = child.end;
    if (child.code) children.push(child.code);
  }

  throw new Error(`Unclosed JSX tag <${tagName}> in BTChat app source.`);
};

function buildJsxProps(propEntries: string[], propObjects: string[]) {
  const ownProps = propEntries.length ? `{ ${propEntries.join(", ")} }` : null;
  const props = [...propObjects, ...(ownProps ? [ownProps] : [])];

  if (!props.length) return "null";
  if (props.length === 1) return props[0];
  return `Object.assign({}, ${props.join(", ")})`;
}

function parseJsxChild(source: string, index: number) {
  if (source[index] === "<" && isJsxStart(source, index)) {
    return parseJsxNode(source, index);
  }

  if (source[index] === "{") {
    const expression = readBalancedExpression(source, index);
    const value = expression.value.trim();
    const isComment = value.startsWith("/*") || value.startsWith("//");

    return {
      code: value && !isComment ? `(${transformJsxSource(value)})` : "",
      end: expression.end,
    };
  }

  const nextTag = source.indexOf("<", index);
  const nextExpression = source.indexOf("{", index);
  const candidates = [nextTag, nextExpression].filter((value) => value !== -1);
  const end = candidates.length ? Math.min(...candidates) : source.length;
  const text = source.slice(index, end).replace(/\s+/g, " ");

  return {
    code: text.trim() ? JSON.stringify(text) : "",
    end,
  };
}

function isJsxStart(source: string, index: number) {
  if (source[index] !== "<") return false;

  const next = source[index + 1] || "";
  if (next !== ">" && !isIdentifierStart(next)) return false;

  const before = source.slice(Math.max(0, index - 16), index).trimEnd();
  if (/\breturn$/.test(before) || /=>\s*$/.test(before)) return true;

  const previous = before[before.length - 1] || "";
  return !previous || !/[A-Za-z0-9_$)"'\]]/.test(previous);
}

function transformJsxSource(source: string) {
  let output = "";
  let cursor = 0;

  while (cursor < source.length) {
    if (isJsxStart(source, cursor)) {
      const node = parseJsxNode(source, cursor);
      output += node.code;
      cursor = node.end;
      continue;
    }

    output += source[cursor];
    cursor += 1;
  }

  return output;
}

function BTChatAppTab({ jsxSource }: { jsxSource: string }) {
  const [content, setContent] = useState<React.ReactNode>(null);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    let cancelled = false;

    const createNodeFromCandidate = (candidate: unknown) => {
      if (React.isValidElement(candidate)) {
        return candidate;
      }

      if (typeof candidate === "function" || typeof candidate === "string") {
        return React.createElement(candidate as React.ElementType);
      }

      return candidate as React.ReactNode;
    };

    const buildRuntimeFunction = (body: string) =>
      new Function(
        "React",
        "useState",
        "useEffect",
        "useMemo",
        "useRef",
        "useCallback",
        "Fragment",
        "__createNodeFromCandidate",
        body,
      );

    const runRuntime = (body: string) =>
      buildRuntimeFunction(body)(
        React,
        React.useState,
        React.useEffect,
        React.useMemo,
        React.useRef,
        React.useCallback,
        React.Fragment,
        createNodeFromCandidate,
      );

    const renderJsx = async () => {
      console.info("[BTChatAppTab] rendering app source", {
        jsxLength: jsxSource.length,
        preview: jsxSource.slice(0, 180),
      });

      try {
        const buildExpressionBody = (source: string) => `
          const __BTChatTab = (${source});
          return __createNodeFromCandidate(__BTChatTab);
        `;

        const buildModuleBody = (source: string) => {
          const moduleSource = source
            .replace(/export\s+default\s+/g, "const __BTChatDefault = ")
            .replace(/export\s+/g, "");

          return `
            ${moduleSource}
            const __BTChatTab =
              typeof __BTChatDefault !== "undefined" ? __BTChatDefault :
              typeof BTChatTab !== "undefined" ? BTChatTab :
              typeof GmTest !== "undefined" ? GmTest :
              typeof GMTest !== "undefined" ? GMTest :
              typeof GmNpc !== "undefined" ? GmNpc :
              typeof GmNpcEditor !== "undefined" ? GmNpcEditor :
              typeof App !== "undefined" ? App :
              undefined;

            if (typeof __BTChatTab === "undefined") {
              throw new Error("BTChat app source did not export or define a known component name.");
            }

            return __createNodeFromCandidate(__BTChatTab);
          `;
        };

        let node: React.ReactNode = null;
        const sources = Array.from(
          new Set([jsxSource, transformJsxSource(jsxSource)]),
        );
        const errors: unknown[] = [];

        for (const source of sources) {
          try {
            node = runRuntime(buildExpressionBody(source));
            errors.length = 0;
            break;
          } catch (expressionError) {
            errors.push(expressionError);
          }

          try {
            node = runRuntime(buildModuleBody(transformJsxSource(source)));
            errors.length = 0;
            break;
          } catch (moduleError) {
            errors.push(moduleError);
          }
        }

        if (errors.length) {
          throw errors[errors.length - 1];
        }

        if (!cancelled) {
          console.info("[BTChatAppTab] rendered app source successfully", {
            isValidElement: React.isValidElement(node),
            nodeType:
              React.isValidElement(node) && typeof node.type === "string"
                ? node.type
                : typeof node,
          });
          setContent(node);
          setError(null);
        }
      } catch (err) {
        if (!cancelled) {
          console.error("[BTChatAppTab] failed to render app source", err, {
            jsxSource,
          });
          setContent(null);
          setError(
            err instanceof Error ? err.message : "Unable to render tab.",
          );
        }
      }
    };

    void renderJsx();

    return () => {
      cancelled = true;
    };
  }, [jsxSource]);

  if (error) {
    return (
      <div className="h-full border border-red-900/70 bg-red-950/20 p-[10px] text-[13px] leading-[17px] text-red-200">
        <div className="mb-[5px] daoc-yellow">BTChat app failed</div>
        <div className="whitespace-pre-wrap break-words">{error}</div>
      </div>
    );
  }

  return (
    <div className="custom-scrollbar h-full overflow-auto text-left text-[13px] leading-[17px]">
      {content ?? <div className="p-[10px] text-neutral-400">Loading...</div>}
    </div>
  );
}

export default function Chat() {
  const { inventoryItems } = usePlayerInventory();
  const safeInventoryItems = Array.isArray(inventoryItems)
    ? inventoryItems
    : [];
  const [tabs, setTabs] = useState<ChatTab[]>(loadChatTabs);
  const [activeTabId, setActiveTabId] = useState(() =>
    loadActiveChatTabId(loadChatTabs()),
  );
  const [input, setInput] = useState("");
  const [sentMessageHistory, setSentMessageHistory] = useState<string[]>([]);
  const [sentHistoryIndex, setSentHistoryIndex] = useState<number | null>(null);
  const [messages, setMessages] = useState<ChatMessage[]>(starterMessages);
  const [pinnedMessagesByTab, setPinnedMessagesByTab] = useState<
    Record<string, ChatMessage[]>
  >({});
  const [selectedSuggestion, setSelectedSuggestion] = useState(0);
  const [hotlinkTooltip, setHotlinkTooltip] = useState<HotlinkTooltip | null>(
    null,
  );
  const [locationTooltip, setLocationTooltip] =
    useState<LocationTooltip | null>(null);
  const [sendError, setSendError] = useState<string | null>(null);
  const [isSending, setIsSending] = useState(false);
  const [windowOpacity, setWindowOpacity] = useState(() => {
    const stored = localStorage.getItem("btuiChatOpacity");
    const parsed = stored ? Number(stored) : 0.72;
    return Number.isFinite(parsed) ? Math.min(1, Math.max(0.2, parsed)) : 0.72;
  });
  const [playerContextMenu, setPlayerContextMenu] =
    useState<PlayerContextMenu | null>(null);
  const [playerInfoPopover, setPlayerInfoPopover] =
    useState<PlayerInfoPopover | null>(null);
  const [chatSettingsPopover, setChatSettingsPopover] =
    useState<ChatSettingsPopover | null>(null);
  const [tabContextMenu, setTabContextMenu] = useState<TabContextMenu | null>(
    null,
  );
  const [showCreateTabPanel, setShowCreateTabPanel] = useState(false);
  const [newTabKind, setNewTabKind] = useState<ChatTabKind>("channel");
  const [newTabChannel, setNewTabChannel] = useState<ChatChannel>("Guild");
  const [newTabFriend, setNewTabFriend] = useState("");
  const [isSettingsModalOpen, setIsSettingsModalOpen] = useState(false);
  const [chatSettings, setChatSettings] =
    useState<ChatSettings>(loadChatSettings);
  const inputRef = useRef<HTMLInputElement>(null);
  const scrollContainerRef = useRef<HTMLDivElement>(null);
  const shouldStickToBottomRef = useRef(true);
  const lastChatEventRef = useRef<{
    signature: string;
    receivedAt: number;
  } | null>(null);
  const sentHistoryDraftRef = useRef("");

  const focusChatInput = () => {
    if (isSettingsModalOpen || showCreateTabPanel) return;

    window.requestAnimationFrame(() => {
      inputRef.current?.focus();
    });
  };

  const activeTab =
    tabs.find((tab) => tab.id === activeTabId) ?? tabs[0] ?? defaultTabs[0];
  const activeChannel = activeTab.channel ?? "Say";
  const isAppTab = activeTab.kind === "app";

  useEffect(() => {
    console.info("[BTChat] active tab changed", {
      activeTabId,
      activeTab,
      tabIds: tabs.map((tab) => tab.id),
    });
  }, [activeTabId, activeTab, tabs]);

  const overwriteAppTab = (
    tabName: unknown,
    jsxSource: unknown,
    labelValue?: unknown,
  ) => {
    const name = getStringValue(tabName)?.trim();
    const source = getStringValue(jsxSource);
    console.info("[BTChat] overwrite app tab requested", {
      tabName,
      labelValue,
      normalizedName: name,
      jsxLength: source?.length ?? 0,
    });

    if (!name || !source) {
      console.warn("[BTChat] ignored app tab update with missing data", {
        tabName,
        jsxSource,
        labelValue,
      });
      return;
    }

    const id = normalizeAppTabId(name);
    const label = getStringValue(labelValue)?.trim() || name;
    console.info("[BTChat] saving app tab", {
      id,
      label,
      existingTabCount: tabs.length,
    });
    localStorage.setItem(BT_CHAT_ACTIVE_TAB_STORAGE_KEY, id);
    setShowCreateTabPanel(false);
    setTabContextMenu(null);
    saveTabs([
      ...tabs.filter((tab) => tab.id !== id),
      {
        id,
        label,
        kind: "app",
        jsxSource: source,
      },
    ]);
    setActiveTabId(id);
  };

  const handleChatMessage = (wspayload: any) => {
    const message = wspayload?.payload ?? wspayload;
    if (message?.Type === MessageType.BTChatTab) {
      console.info("[BTChat] BTChatTab message received", message);
      const data =
        message.Data && typeof message.Data === "object" ? message.Data : {};
      overwriteAppTab(
        data.tabName ?? data.TabName ?? data.name ?? data.Name,
        data.jsxSource ?? data.JsxSource ?? data.jsx ?? data.Jsx,
        data.label ?? data.Label,
      );
      return;
    }

    if (message?.Type !== MessageType.ChatMessage) return;

    const data =
      message.Data && typeof message.Data === "object" ? message.Data : {};
    const rawText =
      getStringValue(data.message) ?? getStringValue(data.raw) ?? "";
    const text = rawText.trim();
    if (!text) return;
    const channel = normalizeChannel(data.channel);
    const from = getStringValue(data.from);
    const recipient = getStringValue(data.recipient);
    const chatType = getStringValue(data.chatType);
    const raw = getStringValue(data.raw) ?? rawText;

    const signature = [
      channel,
      from ?? "",
      recipient ?? "",
      chatType ?? "",
      raw,
    ].join("|");
    const now = Date.now();
    if (
      lastChatEventRef.current?.signature === signature &&
      now - lastChatEventRef.current.receivedAt < 750
    ) {
      return;
    }
    lastChatEventRef.current = { signature, receivedAt: now };

    setMessages((current) => {
      const nextMessage: ChatMessage = {
        id: Date.now() + Math.random(),
        time: formatChatTimestamp(data.timestamp),
        channel,
        from,
        raw,
        recipient,
        chatType,
        canPin: Boolean(data.canPin),
        tokens: tokenizeInput(text),
      };

      return [...current, nextMessage].slice(-MAX_CHAT_MESSAGES);
    });
  };

  useListen("btwebsocketmessage", handleChatMessage);

  const filteredMessages = useMemo(() => {
    if (activeTab.kind === "app") return [];

    const configuredChatTypes = activeTab.chatTypeFilters;
    const chatTypeFilters = configuredChatTypes?.length
      ? configuredChatTypes
      : getDefaultChatTypeFilters(activeTab, chatSettings);
    const allowsChatType = (message: ChatMessage) =>
      chatTypeFilters.includes(getMessageChatType(message));

    if (activeTab.kind === "friend") {
      const friendName = (activeTab.friendName || "").toLowerCase();
      return messages.filter((message) => {
        if (!allowsChatType(message)) return false;

        if (chatSettings.showSystemMessages && message.channel === "System") {
          return true;
        }

        if (message.channel !== "Tell") return false;
        const from = (message.from || "").toLowerCase();
        const recipient = (message.recipient || "").toLowerCase();
        const raw = (message.raw || "").toLowerCase();
        return (
          from === friendName ||
          recipient === friendName ||
          raw.includes(friendName)
        );
      });
    }

    return messages.filter(
      (message) =>
        allowsChatType(message) &&
        (message.channel === activeTab.channel ||
          (chatSettings.showTellsInChannelTabs && message.channel === "Tell") ||
          (chatSettings.showSystemMessages && message.channel === "System") ||
          Boolean(configuredChatTypes?.length)),
    );
  }, [activeTab, chatSettings, messages]);

  const friendSuggestions = useMemo(() => {
    const names = messages
      .map((message) => message.from)
      .filter((name): name is string => Boolean(name))
      .filter((name) => name.toLowerCase() !== "you");
    return Array.from(new Set(names)).slice(0, 8);
  }, [messages]);

  const pinnedMessages = isAppTab
    ? []
    : (pinnedMessagesByTab[activeTab.id] ?? []);

  useEffect(() => {
    void signalRService.setWindowOpen("Chat", true).catch((error) => {
      console.warn("[BTChat] Failed to announce open chat window", error);
    });

    return () => {
      void signalRService.setWindowOpen("Chat", false).catch((error) => {
        console.warn("[BTChat] Failed to announce closed chat window", error);
      });
    };
  }, []);

  useEffect(() => {
    if (!shouldStickToBottomRef.current) return;

    window.requestAnimationFrame(() => {
      const container = scrollContainerRef.current;
      if (!container) return;
      container.scrollTop = container.scrollHeight;
    });
  }, [filteredMessages.length, pinnedMessages.length]);

  const itemById = useMemo(
    () =>
      [...hotlinkItems, ...safeInventoryItems].reduce<Record<string, ChatItem>>(
        (acc, item) => {
          acc[getItemLinkId(item)] = item;
          return acc;
        },
        {},
      ),
    [safeInventoryItems],
  );

  const linkableItems = useMemo<ChatItem[]>(() => {
    return safeInventoryItems.length > 0 ? safeInventoryItems : hotlinkItems;
  }, [safeInventoryItems]);

  const activeItemQuery = useMemo(() => getActiveItemQuery(input), [input]);

  const itemSuggestions = useMemo(() => {
    if (!activeItemQuery) return [];
    const query = activeItemQuery.query.trim().toLowerCase();
    return linkableItems
      .filter((item) => item.name.toLowerCase().includes(query))
      .slice(0, 6);
  }, [activeItemQuery, linkableItems]);

  const commandSuggestions = useMemo(() => {
    if (activeItemQuery) return [];
    if (!input.startsWith("/")) return [];
    const commandWithArgs = commands.some(
      (candidate) =>
        isCommandInvocation(input, candidate.command) &&
        input.length > candidate.command.length,
    );
    if (commandWithArgs) return [];
    const term = input.toLowerCase();
    return commands
      .filter((candidate) =>
        `${candidate.command} ${candidate.args}`.toLowerCase().startsWith(term),
      )
      .slice(0, 6);
  }, [activeItemQuery, input]);

  const tooltipItem = hotlinkTooltip ? itemById[hotlinkTooltip.itemId] : null;

  const showHotlinkTooltip = (
    itemId: string,
    event: React.MouseEvent,
    pinned = false,
  ) => {
    event.stopPropagation();
    setHotlinkTooltip({
      itemId,
      x: clampPopoverPosition(event.clientX + 14, SIZE.Width - 230),
      y: clampPopoverPosition(event.clientY + 14, SIZE.Height - 160),
      pinned,
    });
  };

  const moveHotlinkTooltip = (event: React.MouseEvent) => {
    if (!hotlinkTooltip || hotlinkTooltip.pinned) return;
    setHotlinkTooltip((current) =>
      current
        ? {
            ...current,
            x: clampPopoverPosition(event.clientX + 14, SIZE.Width - 230),
            y: clampPopoverPosition(event.clientY + 14, SIZE.Height - 160),
          }
        : null,
    );
  };

  const hideHotlinkTooltip = () => {
    setHotlinkTooltip((current) => (current?.pinned ? current : null));
  };

  const showLocationTooltip = (
    location: ChatLocation,
    event: React.MouseEvent,
    pinned = false,
  ) => {
    event.stopPropagation();
    setLocationTooltip({
      location,
      x: clampPopoverPosition(event.clientX + 14, SIZE.Width - 210),
      y: clampPopoverPosition(event.clientY + 14, SIZE.Height - 104),
      pinned,
    });
  };

  const moveLocationTooltip = (event: React.MouseEvent) => {
    if (!locationTooltip || locationTooltip.pinned) return;
    setLocationTooltip((current) =>
      current
        ? {
            ...current,
            x: clampPopoverPosition(event.clientX + 14, SIZE.Width - 210),
            y: clampPopoverPosition(event.clientY + 14, SIZE.Height - 104),
          }
        : null,
    );
  };

  const hideLocationTooltip = () => {
    setLocationTooltip((current) => (current?.pinned ? current : null));
  };

  const openLocationInMap = async (location: ChatLocation) => {
    const payload = {
      sharedLocation: {
        ...location,
        id: `shared-location-${location.zoneId}-${location.x}-${location.y}-${Date.now()}`,
      },
    };

    writeWindowExtraData(payload);
    window.dispatchEvent(
      new CustomEvent("btui-window-extra-data", { detail: payload }),
    );

    if (isTauri) {
      await openWindow({ WindowName: "Map" }, payload);
    } else {
      window.open("/btui/map", "btui-map");
    }
  };

  const updateWindowOpacity = (value: number) => {
    const nextOpacity = Math.min(1, Math.max(0.2, value));
    setWindowOpacity(nextOpacity);
    localStorage.setItem("btuiChatOpacity", String(nextOpacity));
  };

  const saveTabs = (nextTabs: ChatTab[]) => {
    setTabs(nextTabs);
    localStorage.setItem(BT_CHAT_TABS_STORAGE_KEY, JSON.stringify(nextTabs));
  };

  const updateChatSettings = (nextSettings: ChatSettings) => {
    setChatSettings(nextSettings);
    localStorage.setItem("btuiChatSettings", JSON.stringify(nextSettings));
  };

  const updateTab = (tabId: string, updater: (tab: ChatTab) => ChatTab) => {
    saveTabs(tabs.map((tab) => (tab.id === tabId ? updater(tab) : tab)));
  };

  const toggleActiveTabChatType = (chatType: string, checked: boolean) => {
    const currentFilters = activeTab.chatTypeFilters?.length
      ? activeTab.chatTypeFilters
      : getDefaultChatTypeFilters(activeTab, chatSettings);
    const nextFilters = checked
      ? Array.from(new Set([...currentFilters, chatType]))
      : currentFilters.filter((filter) => filter !== chatType);

    updateTab(activeTab.id, (tab) => ({
      ...tab,
      chatTypeFilters: nextFilters,
    }));
  };

  const pinMessage = (message: ChatMessage) => {
    if (!message.canPin) return;

    setPinnedMessagesByTab((current) => {
      const currentPins = current[activeTab.id] ?? [];
      if (currentPins.some((pin) => pin.id === message.id)) {
        return current;
      }

      return {
        ...current,
        [activeTab.id]: [...currentPins, message].slice(-3),
      };
    });
  };

  const unpinMessage = (messageId: number) => {
    setPinnedMessagesByTab((current) => ({
      ...current,
      [activeTab.id]: (current[activeTab.id] ?? []).filter(
        (message) => message.id !== messageId,
      ),
    }));
  };

  const showChatSettingsPopover = (event: React.MouseEvent) => {
    event.preventDefault();
    event.stopPropagation();
    setPlayerContextMenu(null);
    setTabContextMenu(null);
    setPlayerInfoPopover(null);
    setHotlinkTooltip(null);
    setLocationTooltip(null);
    setChatSettingsPopover({
      x: clampPopoverPosition(event.clientX, SIZE.Width - 190),
      y: clampPopoverPosition(event.clientY, SIZE.Height - 78),
    });
  };

  const showTabContextMenu = (tabId: string, event: React.MouseEvent) => {
    event.preventDefault();
    event.stopPropagation();
    setChatSettingsPopover(null);
    setPlayerContextMenu(null);
    setTabContextMenu({
      tabId,
      x: clampPopoverPosition(event.clientX, SIZE.Width - 150),
      y: clampPopoverPosition(event.clientY, SIZE.Height - 92),
    });
  };

  const deleteTab = (tabId: string) => {
    if (tabs.length <= 1) return;
    const nextTabs = tabs.filter((tab) => tab.id !== tabId);
    saveTabs(nextTabs);
    if (activeTabId === tabId) {
      setActiveTabId(nextTabs[0].id);
    }
    setTabContextMenu(null);
  };

  const createTab = () => {
    const friendName = newTabFriend.trim();
    if (newTabKind === "friend" && !friendName) {
      setSendError("Choose a friend name for the new tab.");
      return;
    }

    const label = newTabKind === "friend" ? friendName : newTabChannel;
    const id = `${newTabKind}-${label.toLowerCase().replace(/[^a-z0-9]+/g, "-")}-${Date.now()}`;
    const nextTab: ChatTab =
      newTabKind === "friend"
        ? {
            id,
            label,
            kind: "friend",
            friendName,
            showSystem: true,
            showTells: true,
          }
        : {
            id,
            label,
            kind: "channel",
            channel: newTabChannel,
            showSystem: true,
            showTells: true,
          };

    const nextTabs = [...tabs, nextTab];
    saveTabs(nextTabs);
    setActiveTabId(id);
    setShowCreateTabPanel(false);
    setNewTabFriend("");
    setSendError(null);
    window.requestAnimationFrame(() => inputRef.current?.focus());
  };

  const selectCommand = (command: ChatCommand) => {
    const nextValue = `${command.command}${command.args ? " " : ""}`;
    setInput(nextValue);
    setSelectedSuggestion(0);
    window.requestAnimationFrame(() => inputRef.current?.focus());
  };

  const selectItemSuggestion = (item: ChatItem) => {
    if (!activeItemQuery) return;

    const before = input.slice(0, activeItemQuery.start);
    const after = input.slice(
      activeItemQuery.start + "[item:".length + activeItemQuery.query.length,
    );
    const separator = after.startsWith(" ") || after.length === 0 ? "" : " ";
    setInput(`${before}${buildItemLink(item)}${separator}${after}`);
    setSelectedSuggestion(0);
    window.requestAnimationFrame(() => inputRef.current?.focus());
  };

  const setInputFromHistory = (value: string) => {
    setInput(value);
    setSelectedSuggestion(0);
    window.requestAnimationFrame(() => {
      inputRef.current?.focus();
      const position = value.length;
      inputRef.current?.setSelectionRange(position, position);
    });
  };

  const recallSentMessage = (direction: "older" | "newer") => {
    if (sentMessageHistory.length === 0) return;

    if (direction === "older") {
      const nextIndex =
        sentHistoryIndex === null
          ? sentMessageHistory.length - 1
          : Math.max(0, sentHistoryIndex - 1);

      if (sentHistoryIndex === null) {
        sentHistoryDraftRef.current = input;
      }

      setSentHistoryIndex(nextIndex);
      setInputFromHistory(sentMessageHistory[nextIndex]);
      return;
    }

    if (sentHistoryIndex === null) return;

    const nextIndex = sentHistoryIndex + 1;
    if (nextIndex >= sentMessageHistory.length) {
      setSentHistoryIndex(null);
      setInputFromHistory(sentHistoryDraftRef.current);
      sentHistoryDraftRef.current = "";
      return;
    }

    setSentHistoryIndex(nextIndex);
    setInputFromHistory(sentMessageHistory[nextIndex]);
  };

  const sendMessage = async () => {
    const trimmedInput = input.trim();
    if (!trimmedInput || isSending) return;

    const commandMatch = commands.find((candidate) =>
      isCommandInvocation(trimmedInput, candidate.command),
    );
    const channel = commandMatch?.channel || activeChannel;
    const gameText =
      activeTab.kind === "friend" && !trimmedInput.startsWith("/")
        ? `/send ${activeTab.friendName} ${getGameChatText(trimmedInput)}`
        : getGameChatText(trimmedInput);

    setIsSending(true);
    setSendError(null);
    try {
      await signalRService.sendChatMessage({
        channel,
        message: gameText,
      });
    } catch (error) {
      const message =
        error instanceof Error ? error.message : "Could not send chat";
      setSendError(message);
      setIsSending(false);
      return;
    }
    setSentMessageHistory((history) => [...history.slice(-49), trimmedInput]);
    setSentHistoryIndex(null);
    sentHistoryDraftRef.current = "";
    setInput("");
    setSelectedSuggestion(0);
    setIsSending(false);
    focusChatInput();
  };

  const onInputKeyDown = (event: React.KeyboardEvent<HTMLInputElement>) => {
    if (event.shiftKey && event.key === "ArrowUp") {
      event.preventDefault();
      recallSentMessage("older");
      return;
    }

    if (event.shiftKey && event.key === "ArrowDown") {
      event.preventDefault();
      recallSentMessage("newer");
      return;
    }

    if (itemSuggestions.length > 0) {
      if (event.key === "ArrowDown") {
        event.preventDefault();
        setSelectedSuggestion((value) =>
          Math.min(itemSuggestions.length - 1, value + 1),
        );
        return;
      }
      if (event.key === "ArrowUp") {
        event.preventDefault();
        setSelectedSuggestion((value) => Math.max(0, value - 1));
        return;
      }
      if (event.key === "Tab") {
        event.preventDefault();
        selectItemSuggestion(itemSuggestions[selectedSuggestion]);
        return;
      }
    }

    if (commandSuggestions.length > 0) {
      if (event.key === "ArrowDown") {
        event.preventDefault();
        setSelectedSuggestion((value) =>
          Math.min(commandSuggestions.length - 1, value + 1),
        );
        return;
      }
      if (event.key === "ArrowUp") {
        event.preventDefault();
        setSelectedSuggestion((value) => Math.max(0, value - 1));
        return;
      }
      if (event.key === "Tab") {
        event.preventDefault();
        selectCommand(commandSuggestions[selectedSuggestion]);
        return;
      }
    }

    if (event.key === "Enter") {
      event.preventDefault();
      if (commandSuggestions.length > 0) {
        selectCommand(commandSuggestions[selectedSuggestion]);
        return;
      }
      if (itemSuggestions.length > 0) {
        selectItemSuggestion(itemSuggestions[selectedSuggestion]);
        return;
      }
      void sendMessage();
    }
  };

  const showPlayerContextMenu = (
    playerName: string,
    event: React.MouseEvent,
  ) => {
    event.preventDefault();
    event.stopPropagation();
    setChatSettingsPopover(null);
    setHotlinkTooltip(null);
    setLocationTooltip(null);
    setPlayerContextMenu({
      playerName,
      x: clampPopoverPosition(event.clientX, SIZE.Width - 160),
      y: clampPopoverPosition(event.clientY, SIZE.Height - 110),
    });
  };

  const setCommandForPlayer = (command: string) => {
    setInput(command);
    setPlayerContextMenu(null);
    window.requestAnimationFrame(() => {
      inputRef.current?.focus();
      const position = command.length;
      inputRef.current?.setSelectionRange(position, position);
    });
  };

  const viewPlayerInfo = async (playerName: string) => {
    const x = playerContextMenu?.x ?? 120;
    const y = playerContextMenu?.y ?? 120;
    setPlayerContextMenu(null);
    setPlayerInfoPopover({
      playerName,
      x: clampPopoverPosition(x, SIZE.Width - 210),
      y: clampPopoverPosition(y, SIZE.Height - 120),
      loading: true,
    });

    try {
      const info = await getPublicPlayerInfo(playerName);
      setPlayerInfoPopover((current) =>
        current?.playerName === playerName
          ? {
              ...current,
              loading: false,
              info: {
                ...info,
                name: info.name || playerName,
              },
              error: info.error,
            }
          : current,
      );
    } catch (error) {
      setPlayerInfoPopover((current) =>
        current?.playerName === playerName
          ? {
              ...current,
              loading: false,
              error:
                error instanceof Error
                  ? error.message
                  : "Unable to load player information",
            }
          : current,
      );
    }
  };

  const activeTabChatTypeFilters = activeTab.chatTypeFilters?.length
    ? activeTab.chatTypeFilters
    : getDefaultChatTypeFilters(activeTab, chatSettings);

  const renderToken = (token: ChatToken, index: number) => {
    if (token.type === "item" && token.itemId) {
      const itemId = token.itemId;
      const item = itemById[token.itemId];
      return (
        <button
          key={`${token.text}-${index}`}
          onMouseEnter={(event) => showHotlinkTooltip(itemId, event)}
          onMouseMove={moveHotlinkTooltip}
          onMouseLeave={hideHotlinkTooltip}
          onClick={(event) => showHotlinkTooltip(itemId, event, true)}
          className={`${item?.rarity || "daoc-yellow"} inline cursor-pointer px-px text-left underline decoration-dotted underline-offset-2 hover:text-white`}
        >
          [{token.text}]
        </button>
      );
    }

    if (token.type === "command") {
      return (
        <span key={`${token.text}-${index}`} className="daoc-yellow">
          {token.text}
        </span>
      );
    }

    if (token.type === "location" && token.location) {
      const location = token.location;
      return (
        <button
          key={`${token.text}-${index}`}
          onMouseEnter={(event) => showLocationTooltip(location, event)}
          onMouseMove={moveLocationTooltip}
          onMouseLeave={hideLocationTooltip}
          onClick={(event) => showLocationTooltip(location, event, true)}
          className="inline cursor-pointer px-px text-left text-lime-300 underline decoration-dotted underline-offset-2 hover:text-white"
        >
          [{location.zoneName}]
        </button>
      );
    }

    return <span key={`${token.text}-${index}`}>{token.text}</span>;
  };

  return (
    <BTUIWindow
      width={SIZE.Width}
      height={SIZE.Height}
      containerClassName={`w-[${SIZE.Width}px] h-[${SIZE.Height}px]`}
      type={WindowType.Chat}
      style={{ opacity: windowOpacity }}
      stickyInputFocus
    >
      <div
        onMouseDown={(event) => {
          const target = event.target as HTMLElement | null;
          if (
            target?.closest("input, textarea, [contenteditable='true']") ||
            target?.closest("[data-btchat-no-refocus='true']")
          ) {
            return;
          }

          focusChatInput();
        }}
        onClick={() => {
          setHotlinkTooltip((current) => (current?.pinned ? null : current));
          setLocationTooltip((current) => (current?.pinned ? null : current));
          setPlayerContextMenu(null);
          setPlayerInfoPopover(null);
          setChatSettingsPopover(null);
          setTabContextMenu(null);
        }}
        onContextMenu={showChatSettingsPopover}
        className="h-full w-full select-none px-[12px] py-[10px] text-white ysabeau"
      >
        <div className="flex h-full w-full min-w-0 flex-col">
          <div className="flex h-[32px] items-end gap-[3px] overflow-hidden border-b border-yellow-900/45">
            {tabs.map((tab) => (
              <button
                key={tab.id}
                onClick={(event) => {
                  event.stopPropagation();
                  setActiveTabId(tab.id);
                  setShowCreateTabPanel(false);
                  focusChatInput();
                }}
                onContextMenu={(event) => showTabContextMenu(tab.id, event)}
                className={`h-[29px] max-w-[118px] min-w-[66px] border px-[9px] text-left text-[12px] leading-[28px] transition-colors ${
                  activeTabId === tab.id
                    ? "border-yellow-700/80 border-b-black bg-black/55 daoc-yellow"
                    : "border-yellow-950/70 bg-black/25 text-neutral-300 hover:border-yellow-800 hover:bg-black/45"
                }`}
              >
                <span className="block truncate">
                  {tab.kind === "friend"
                    ? `@${tab.label}`
                    : tab.kind === "app"
                      ? `* ${tab.label}`
                      : tab.label}
                </span>
              </button>
            ))}
            <BTTooltip tooltip="New chat tab">
              <button
                onClick={(event) => {
                  event.stopPropagation();
                  if (isAppTab) {
                    const firstChatTab = tabs.find((tab) => tab.kind !== "app");
                    if (firstChatTab) {
                      setActiveTabId(firstChatTab.id);
                    }
                  }
                  setShowCreateTabPanel((value) => !value);
                  setTabContextMenu(null);
                }}
                className="mb-0 h-[25px] w-[28px] border border-yellow-950/70 bg-black/25 text-[18px] leading-[20px] text-neutral-300 hover:border-yellow-800 hover:bg-black/45 hover:text-white"
              >
                +
              </button>
            </BTTooltip>
          </div>

          <div
            className={`mt-[6px] w-full overflow-hidden border border-black/45 bg-black/20 p-[6px] ${
              isAppTab ? "h-[385px]" : "h-[308px]"
            }`}
          >
            <div
              ref={scrollContainerRef}
              className="custom-scrollbar h-full overflow-y-auto px-[6px] py-[5px] text-left text-[14px] leading-[18px]"
              onScroll={(event) => {
                const element = event.currentTarget;
                const distanceFromBottom =
                  element.scrollHeight -
                  element.scrollTop -
                  element.clientHeight;
                shouldStickToBottomRef.current = distanceFromBottom < 24;
              }}
            >
              {isAppTab ? (
                <BTChatAppTab jsxSource={activeTab.jsxSource || "<div />"} />
              ) : (
                <>
                  {pinnedMessages.length > 0 && (
                    <div className="mb-[7px] border border-yellow-800/70 bg-yellow-950/20 p-[6px] text-[13px]">
                      <div className="mb-[4px] flex items-center justify-between border-b border-yellow-900/45 pb-[3px]">
                        <span className="daoc-yellow">Pinned</span>
                        <span className="text-[11px] text-neutral-500">
                          {activeTab.label}
                        </span>
                      </div>
                      {pinnedMessages.map((message) => (
                        <div
                          key={`pinned-${message.id}`}
                          className="mb-[3px] flex min-h-[20px] items-start gap-[5px]"
                        >
                          <div className="min-w-0 flex-1">
                            <span className={getChannelColor(message.channel)}>
                              [{message.channel}]
                            </span>{" "}
                            {message.from && (
                              <span className="text-cyan-200">
                                {message.from}:
                              </span>
                            )}{" "}
                            {message.tokens.map(renderToken)}
                          </div>
                          <BTTooltip tooltip="Unpin message">
                            <button
                              className="h-[18px] w-[18px] shrink-0 border border-neutral-700 text-[11px] text-neutral-300 hover:border-yellow-800 hover:text-white"
                              onClick={() => unpinMessage(message.id)}
                            >
                              x
                            </button>
                          </BTTooltip>
                        </div>
                      ))}
                    </div>
                  )}
                  {showCreateTabPanel && (
                    <div
                      className="mb-[8px] border border-yellow-900/70 bg-black/65 p-[8px] text-[13px] text-neutral-200"
                      onClick={(event) => event.stopPropagation()}
                      data-btchat-no-refocus="true"
                    >
                      <div className="mb-[7px] flex items-center justify-between border-b border-yellow-900/45 pb-[4px]">
                        <span className="daoc-yellow">New Chat Tab</span>
                        <button
                          className="text-neutral-400 hover:text-white"
                          onClick={() => setShowCreateTabPanel(false)}
                        >
                          x
                        </button>
                      </div>
                      <div className="mb-[8px] flex gap-[5px]">
                        <button
                          className={`h-[25px] w-[78px] border text-[12px] ${
                            newTabKind === "channel"
                              ? "border-yellow-700 bg-yellow-900/30 daoc-yellow"
                              : "border-neutral-700 bg-black/35 text-neutral-300"
                          }`}
                          onClick={() => setNewTabKind("channel")}
                        >
                          Channel
                        </button>
                        <button
                          className={`h-[25px] w-[78px] border text-[12px] ${
                            newTabKind === "friend"
                              ? "border-yellow-700 bg-yellow-900/30 daoc-yellow"
                              : "border-neutral-700 bg-black/35 text-neutral-300"
                          }`}
                          onClick={() => setNewTabKind("friend")}
                        >
                          Friend
                        </button>
                      </div>
                      {newTabKind === "channel" ? (
                        <div className="grid grid-cols-3 gap-[4px]">
                          {(
                            [
                              "Say",
                              "Group",
                              "Guild",
                              "Alliance",
                              "Trade",
                              "Loyalist",
                            ] as ChatChannel[]
                          ).map((channel) => (
                            <button
                              key={channel}
                              className={`h-[25px] border text-[12px] ${
                                newTabChannel === channel
                                  ? "border-yellow-700 bg-yellow-900/30 daoc-yellow"
                                  : "border-neutral-700 bg-black/35 text-neutral-300"
                              }`}
                              onClick={() => setNewTabChannel(channel)}
                            >
                              {channel}
                            </button>
                          ))}
                        </div>
                      ) : (
                        <div>
                          <div className="mb-[5px] flex gap-[5px]">
                            <input
                              value={newTabFriend}
                              onChange={(event) =>
                                setNewTabFriend(event.target.value)
                              }
                              className="h-[26px] w-[220px] border border-neutral-700 bg-black/50 px-[7px] text-[13px] text-white outline-none"
                              placeholder="Friend name"
                            />
                            <button
                              className="h-[26px] w-[58px] border border-yellow-800 bg-black/45 text-[12px] daoc-yellow hover:bg-yellow-900/25"
                              onClick={createTab}
                            >
                              Add
                            </button>
                          </div>
                          {friendSuggestions.length > 0 && (
                            <div className="flex flex-wrap gap-[4px]">
                              {friendSuggestions.map((friend) => (
                                <button
                                  key={friend}
                                  className="border border-neutral-700 bg-black/35 px-[6px] py-[2px] text-[12px] text-cyan-200 hover:border-yellow-800"
                                  onClick={() => setNewTabFriend(friend)}
                                >
                                  {friend}
                                </button>
                              ))}
                            </div>
                          )}
                        </div>
                      )}
                      {newTabKind === "channel" && (
                        <button
                          className="mt-[8px] h-[26px] w-[92px] border border-yellow-800 bg-black/45 text-[12px] daoc-yellow hover:bg-yellow-900/25"
                          onClick={createTab}
                        >
                          Create
                        </button>
                      )}
                    </div>
                  )}
                  {filteredMessages.length === 0 &&
                    pinnedMessages.length === 0 &&
                    !showCreateTabPanel && (
                      <div className="flex h-full min-h-[120px] items-center justify-center px-[16px] text-center text-[13px] text-neutral-400">
                        <div className="max-w-[360px]">
                          <div className="ysabeauBold text-[15px] daoc-yellow">
                            No messages in {activeTab.label}
                          </div>
                          <div className="mt-[4px] text-[12px] leading-[16px] text-neutral-500">
                            {activeTab.kind === "friend"
                              ? `Messages to ${activeTab.friendName || "this friend"} will appear here.`
                              : `${getTabRouteLabel(activeTab)} chat will appear here.`}
                          </div>
                        </div>
                      </div>
                    )}
                  {filteredMessages.map((message) => (
                    <div
                      key={message.id}
                      className={`group flex items-start gap-[5px] ${chatSettings.compactRows ? "min-h-[16px] text-[13px] leading-[16px]" : "min-h-[18px]"}`}
                    >
                      <div className="min-w-0 flex-1">
                        {chatSettings.showTimestamps && (
                          <>
                            <span className="text-neutral-500">
                              {message.time}
                            </span>{" "}
                          </>
                        )}
                        <span className={getChannelColor(message.channel)}>
                          [{message.channel}]
                        </span>{" "}
                        {message.from && (
                          <button
                            onContextMenu={(event) =>
                              showPlayerContextMenu(message.from || "", event)
                            }
                            className="text-cyan-200 hover:text-white"
                          >
                            {message.from}:
                          </button>
                        )}{" "}
                        {message.tokens.map(renderToken)}
                      </div>
                      {message.canPin && (
                        <BTTooltip tooltip="Pin message">
                          <button
                            className="hidden h-[17px] w-[28px] shrink-0 border border-yellow-900/70 bg-black/35 text-[10px] text-yellow-200 hover:border-yellow-600 group-hover:block"
                            onClick={() => pinMessage(message)}
                          >
                            PIN
                          </button>
                        </BTTooltip>
                      )}
                    </div>
                  ))}
                </>
              )}
            </div>
          </div>

          {!isAppTab && (
            <div className="relative mt-[7px] h-[70px]">
              {commandSuggestions.length > 0 && (
                <div className="absolute bottom-[43px] left-0 z-20 w-[594px] border border-yellow-900/70 bg-black/95 p-[4px] text-left shadow-xl">
                  {commandSuggestions.map((candidate, index) => (
                    <button
                      key={candidate.command}
                      onMouseDown={(event) => event.preventDefault()}
                      onClick={() => selectCommand(candidate)}
                      className={`grid h-[32px] w-full grid-cols-[118px_minmax(0,1fr)] items-center px-[6px] text-left text-[13px] ${
                        selectedSuggestion === index
                          ? "bg-yellow-800/35 daoc-yellow"
                          : "text-neutral-200 hover:bg-white/10"
                      }`}
                    >
                      <span className="font-bold">
                        {candidate.command}{" "}
                        <span className="font-normal text-neutral-400">
                          {candidate.args}
                        </span>
                      </span>
                      <span className="truncate text-neutral-300">
                        {candidate.description}
                      </span>
                    </button>
                  ))}
                </div>
              )}

              {itemSuggestions.length > 0 && (
                <div className="absolute bottom-[43px] left-0 z-20 w-[430px] border border-yellow-900/70 bg-black/95 p-[4px] text-left shadow-xl">
                  <div className="flex h-[22px] items-center justify-between border-b border-yellow-900/45 px-[6px] text-[11px] text-neutral-500">
                    <span>Inventory Links</span>
                    <span>Tab to link</span>
                  </div>
                  {itemSuggestions.map((item, index) => (
                    <button
                      key={getItemLinkId(item)}
                      onMouseDown={(event) => event.preventDefault()}
                      onClick={() => selectItemSuggestion(item)}
                      className={`flex h-[34px] w-full items-center gap-[7px] px-[6px] text-left text-[13px] ${
                        selectedSuggestion === index
                          ? "bg-yellow-800/35 daoc-yellow"
                          : "text-neutral-200 hover:bg-white/10"
                      }`}
                    >
                      <span
                        className="h-[26px] w-[26px] shrink-0"
                        style={{
                          background: getItemImageUrl2(item.model, 0.8125),
                        }}
                      />
                      <span className="min-w-0 flex-1">
                        <span
                          className={`${item.rarity || "daoc-yellow"} block truncate leading-[16px]`}
                        >
                          [{item.name}]
                        </span>
                        <span className="block truncate text-[11px] leading-[12px] text-neutral-500">
                          {getItemSuggestionMeta(item) || "Inventory item"}
                        </span>
                      </span>
                    </button>
                  ))}
                </div>
              )}

              <div className="flex h-[34px] items-center gap-[5px]">
                <div
                  className={`h-[34px] w-full border px-[12px] ${
                    sendError
                      ? "border-red-900/80 bg-red-950/20"
                      : isSending
                        ? "border-yellow-900/80 bg-yellow-950/15"
                        : "border-black/55 bg-black/35"
                  }`}
                >
                  <BTInput
                    ref={inputRef}
                    value={input}
                    onChange={(event) => {
                      setInput(event.target.value);
                      setSelectedSuggestion(0);
                      setSentHistoryIndex(null);
                    }}
                    onKeyDown={onInputKeyDown}
                    placeholder="Type / for commands"
                    spellCheck={false}
                    className="h-full w-full bg-transparent text-[14px] text-white outline-none placeholder:text-neutral-500"
                  />
                </div>
              </div>

              <div
                className={`mt-[4px] h-[24px] overflow-hidden text-left text-[12px] ${
                  sendError ? "text-red-300" : "text-neutral-400"
                }`}
              >
                {sendError ||
                  (isSending
                    ? "Sending..."
                    : renderInputPreview(input) ||
                      `${getTabRouteLabel(activeTab)} message`)}
              </div>
            </div>
          )}
        </div>

        {tooltipItem && hotlinkTooltip && (
          <div
            className="pointer-events-none absolute z-40 text-left"
            style={{
              left: hotlinkTooltip.x,
              top: hotlinkTooltip.y,
            }}
          >
            <ItemTooltip item={tooltipItem} showIcon playerLevel={50} />
          </div>
        )}

        {locationTooltip && (
          <div
            className="absolute z-40 w-[204px] border border-lime-800/80 bg-black/95 p-[8px] text-left text-[13px] text-neutral-200 shadow-xl"
            style={{
              left: locationTooltip.x,
              top: locationTooltip.y,
            }}
            onClick={(event) => event.stopPropagation()}
            data-btchat-no-refocus="true"
          >
            <div className="mb-[5px] border-b border-lime-900/60 pb-[4px] text-lime-300">
              {locationTooltip.location.zoneName}
            </div>
            <div className="mb-[7px] text-[12px] text-neutral-400">
              X {locationTooltip.location.x} - Y {locationTooltip.location.y} -
              Z {locationTooltip.location.z}
            </div>
            <button
              className="h-[26px] w-full border border-lime-800/80 bg-black/60 text-lime-200 hover:bg-lime-950/40"
              onClick={() => void openLocationInMap(locationTooltip.location)}
            >
              Open in Map
            </button>
          </div>
        )}

        {playerContextMenu && (
          <div
            className="absolute z-50 w-[154px] border border-yellow-900/70 bg-black/95 p-[4px] text-left text-[13px] text-neutral-200 shadow-xl"
            style={{
              left: playerContextMenu.x,
              top: playerContextMenu.y,
            }}
            onClick={(event) => event.stopPropagation()}
            data-btchat-no-refocus="true"
          >
            <div className="border-b border-yellow-900/50 px-[6px] py-[4px] daoc-yellow">
              {playerContextMenu.playerName}
            </div>
            <button
              className="block h-[26px] w-full px-[6px] text-left hover:bg-white/10"
              onClick={() =>
                setCommandForPlayer(`/send ${playerContextMenu.playerName} `)
              }
            >
              Send Message
            </button>
            <button
              className="block h-[26px] w-full px-[6px] text-left hover:bg-white/10"
              onClick={() =>
                setCommandForPlayer(`/invite ${playerContextMenu.playerName} `)
              }
            >
              Invite to Group
            </button>
            <button
              className="block h-[26px] w-full px-[6px] text-left hover:bg-white/10"
              onClick={() => viewPlayerInfo(playerContextMenu.playerName)}
            >
              View Player Info
            </button>
          </div>
        )}

        {tabContextMenu && (
          <div
            className="absolute z-50 w-[146px] border border-yellow-900/70 bg-black/95 p-[4px] text-left text-[13px] text-neutral-200 shadow-xl"
            style={{
              left: tabContextMenu.x,
              top: tabContextMenu.y,
            }}
            onClick={(event) => event.stopPropagation()}
            onContextMenu={(event) => {
              event.preventDefault();
              event.stopPropagation();
            }}
            data-btchat-no-refocus="true"
          >
            <button
              className="block h-[26px] w-full px-[6px] text-left hover:bg-white/10"
              onClick={() => {
                setIsSettingsModalOpen(true);
                setTabContextMenu(null);
              }}
            >
              Settings
            </button>
            <button
              className="block h-[26px] w-full px-[6px] text-left text-red-200 hover:bg-red-950/40"
              onClick={() => deleteTab(tabContextMenu.tabId)}
              disabled={tabs.length <= 1}
            >
              Delete Tab
            </button>
          </div>
        )}

        {playerInfoPopover && (
          <div
            className="absolute z-50 w-[204px] border border-yellow-900/70 bg-black/95 p-[8px] text-left text-[13px] text-neutral-200 shadow-xl"
            style={{
              left: playerInfoPopover.x,
              top: playerInfoPopover.y,
            }}
            onClick={(event) => event.stopPropagation()}
            data-btchat-no-refocus="true"
          >
            <div className="mb-[5px] border-b border-yellow-900/50 pb-[4px] daoc-yellow">
              {playerInfoPopover.playerName}
            </div>
            {playerInfoPopover.loading && (
              <div className="text-neutral-400">Loading...</div>
            )}
            {!playerInfoPopover.loading && playerInfoPopover.error && (
              <div className="text-red-300">{playerInfoPopover.error}</div>
            )}
            {!playerInfoPopover.loading &&
              !playerInfoPopover.error &&
              playerInfoPopover.info && (
                <div className="space-y-[3px]">
                  <div>
                    <span className="text-neutral-400">Name:</span>{" "}
                    {playerInfoPopover.info.name}
                  </div>
                  <div>
                    <span className="text-neutral-400">Level:</span>{" "}
                    {playerInfoPopover.info.level ?? "Unknown"}
                  </div>
                  <div>
                    <span className="text-neutral-400">Zone:</span>{" "}
                    {playerInfoPopover.info.anonymous ||
                    playerInfoPopover.info.isAnonymous
                      ? "Anonymous"
                      : playerInfoPopover.info.zoneName || "Unknown"}
                  </div>
                </div>
              )}
          </div>
        )}

        {chatSettingsPopover && (
          <div
            className="absolute z-50 w-[184px] border border-yellow-900/70 bg-black/95 p-[8px] text-left text-[13px] text-neutral-200 shadow-xl"
            style={{
              left: chatSettingsPopover.x,
              top: chatSettingsPopover.y,
            }}
            onClick={(event) => event.stopPropagation()}
            onContextMenu={(event) => {
              event.preventDefault();
              event.stopPropagation();
            }}
            data-btchat-no-refocus="true"
          >
            <div className="mb-[7px] border-b border-yellow-900/50 pb-[4px] daoc-yellow">
              Chat Opacity
            </div>
            <div className="flex items-center gap-[8px]">
              <input
                type="range"
                min="20"
                max="100"
                value={Math.round(windowOpacity * 100)}
                onChange={(event) =>
                  updateWindowOpacity(Number(event.target.value) / 100)
                }
                className="h-[18px] w-[124px] accent-yellow-500"
              />
              <span className="w-[34px] text-right text-[12px] text-neutral-300">
                {Math.round(windowOpacity * 100)}%
              </span>
            </div>
          </div>
        )}

        {isSettingsModalOpen && (
          <div
            className="absolute inset-0 z-[60] flex items-center justify-center bg-black/35"
            onClick={() => setIsSettingsModalOpen(false)}
            data-btchat-no-refocus="true"
          >
            <div
              className="custom-scrollbar max-h-[392px] w-[360px] overflow-y-auto border border-yellow-900/80 bg-black/95 p-[12px] text-left text-[13px] text-neutral-200 shadow-2xl"
              onClick={(event) => event.stopPropagation()}
            >
              <div className="mb-[10px] flex items-center justify-between border-b border-yellow-900/55 pb-[6px]">
                <div>
                  <div className="daoc-yellow">Chat Settings</div>
                  <div className="text-[12px] text-neutral-500">
                    {activeTab.label} - {getTabRouteLabel(activeTab)}
                  </div>
                </div>
                <button
                  className="h-[22px] w-[22px] border border-neutral-700 text-neutral-300 hover:border-yellow-800 hover:text-white"
                  onClick={() => setIsSettingsModalOpen(false)}
                >
                  x
                </button>
              </div>

              {[
                {
                  key: "showTimestamps",
                  label: "Show timestamps",
                },
                {
                  key: "showSystemMessages",
                  label: "Show system messages in tabs",
                },
                {
                  key: "showTellsInChannelTabs",
                  label: "Show tells in channel tabs",
                },
                {
                  key: "compactRows",
                  label: "Compact message rows",
                },
              ].map((option) => (
                <label
                  key={option.key}
                  className="mb-[7px] flex h-[24px] items-center gap-[8px]"
                >
                  <input
                    type="checkbox"
                    checked={
                      chatSettings[option.key as keyof ChatSettings] as boolean
                    }
                    onChange={(event) =>
                      updateChatSettings({
                        ...chatSettings,
                        [option.key]: event.target.checked,
                      })
                    }
                    className="accent-yellow-600"
                  />
                  <span>{option.label}</span>
                </label>
              ))}

              <div className="mt-[10px] border-t border-yellow-900/45 pt-[9px]">
                <div className="mb-[6px] flex items-center justify-between">
                  <div className="text-[12px] text-neutral-500">
                    eChatType filters
                  </div>
                  <button
                    className="h-[21px] border border-neutral-700 px-[6px] text-[11px] text-neutral-300 hover:border-yellow-800 hover:text-white"
                    onClick={() =>
                      updateTab(activeTab.id, (tab) => ({
                        ...tab,
                        chatTypeFilters: getDefaultChatTypeFilters(
                          tab,
                          chatSettings,
                        ),
                      }))
                    }
                  >
                    Reset
                  </button>
                </div>
                <div className="custom-scrollbar grid max-h-[116px] grid-cols-2 gap-x-[8px] overflow-y-auto border border-black/60 bg-black/35 p-[6px]">
                  {chatTypeOptions.map((chatType) => (
                    <BTTooltip key={chatType} tooltip={chatType}>
                      <label className="flex h-[22px] min-w-0 items-center gap-[6px] text-[12px]">
                        <input
                          type="checkbox"
                          checked={activeTabChatTypeFilters.includes(chatType)}
                          onChange={(event) =>
                            toggleActiveTabChatType(
                              chatType,
                              event.target.checked,
                            )
                          }
                          className="accent-yellow-600"
                        />
                        <span className="truncate">
                          {chatType.replace("CT_", "")}
                        </span>
                      </label>
                    </BTTooltip>
                  ))}
                </div>
              </div>

              <div className="mt-[11px] border-t border-yellow-900/45 pt-[9px]">
                <div className="mb-[5px] text-[12px] text-neutral-500">
                  Window opacity
                </div>
                <div className="flex items-center gap-[8px]">
                  <input
                    type="range"
                    min="20"
                    max="100"
                    value={Math.round(windowOpacity * 100)}
                    onChange={(event) =>
                      updateWindowOpacity(Number(event.target.value) / 100)
                    }
                    className="h-[18px] w-[272px] accent-yellow-500"
                  />
                  <span className="w-[38px] text-right text-[12px] text-neutral-300">
                    {Math.round(windowOpacity * 100)}%
                  </span>
                </div>
              </div>
            </div>
          </div>
        )}
      </div>
    </BTUIWindow>
  );
}
