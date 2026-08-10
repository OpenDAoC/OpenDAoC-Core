import { emit as runtimeEmit, invoke } from "../runtime";
import { isCefInGame, isTauri } from "../http/http";
import { FIXED_NAMEPLATE_PLAYER_RANGE } from "../models/config";
import { MessageType } from "../websockets/MessageType";
import {
  getCefWindowRoute,
  openWindow,
} from "../websockets/handlers/OpenWindowHandler";
import { writeWindowExtraData } from "../btui/windowExtraData";
import { handleOpenLink } from "../websockets/handlers/OpenLinkHandler";
import { getBTRealtimeEventName } from "./cefRealtimeBridge";
import { setBtuiMenuOnLoginEnabled } from "./btuiMenuOnLogin";
import { setSharedPlayerInfo } from "./playerInfoSource";

const BT_CHAT_TABS_STORAGE_KEY = "btuiChatTabs";
const BT_CHAT_ACTIVE_TAB_STORAGE_KEY = "btuiChatActiveTabId";
const NAMEPLATE_DISTANCE_PATCH_TYPE = "NameplateDistancePatch";
const HIGH_FREQUENCY_MESSAGE_TYPES = new Set<number>([
  MessageType.AllMapObjects,
  MessageType.UpdateMapObjects,
  MessageType.EntityInfluences,
  MessageType.RefetchExplorationPolygons,
]);

const normalizeBtChatAppTabId = (name: string) =>
  `app-${
    name
      .trim()
      .toLowerCase()
      .replace(/[^a-z0-9_-]+/g, "-") || "tab"
  }`;

function persistBtChatAppTab(data: any): void {
  const tabName =
    typeof data?.tabName === "string"
      ? data.tabName
      : typeof data?.TabName === "string"
        ? data.TabName
        : typeof data?.name === "string"
          ? data.name
          : typeof data?.Name === "string"
            ? data.Name
            : undefined;
  const jsxSource =
    typeof data?.jsxSource === "string"
      ? data.jsxSource
      : typeof data?.JsxSource === "string"
        ? data.JsxSource
        : typeof data?.jsx === "string"
          ? data.jsx
          : typeof data?.Jsx === "string"
            ? data.Jsx
            : undefined;

  if (!tabName || !jsxSource) {
    console.warn("[Realtime] Cannot persist BT chat app tab; missing data", {
      data,
    });
    return;
  }

  const id = normalizeBtChatAppTabId(tabName);
  const label =
    (typeof data?.label === "string" && data.label.trim()) ||
    (typeof data?.Label === "string" && data.Label.trim()) ||
    tabName;

  try {
    const storedTabs = localStorage.getItem(BT_CHAT_TABS_STORAGE_KEY);
    const parsedTabs = storedTabs ? JSON.parse(storedTabs) : [];
    const tabs = Array.isArray(parsedTabs) ? parsedTabs : [];
    const nextTabs = [
      ...tabs.filter((tab) => tab?.id !== id),
      {
        id,
        label,
        kind: "app",
        jsxSource,
      },
    ];

    localStorage.setItem(BT_CHAT_TABS_STORAGE_KEY, JSON.stringify(nextTabs));
    localStorage.setItem(BT_CHAT_ACTIVE_TAB_STORAGE_KEY, id);
    console.info("[Realtime] Persisted BT chat app tab", {
      id,
      label,
      tabCount: nextTabs.length,
    });
  } catch (error) {
    console.error("[Realtime] Failed to persist BT chat app tab", error);
  }
}

function emit(event: string, payload?: any): void {
  if (isTauri || window.blackthorn) {
    void runtimeEmit(event, payload);
  } else {
    window.dispatchEvent(new CustomEvent(event, { detail: payload }));
  }
}

function clampMonsterNameplateRange(value: number): number {
  if (!Number.isFinite(value)) {
    return 1200;
  }

  return Math.min(4000, Math.max(1200, value));
}

function isNameplateDistancePatchMessage(message: any): boolean {
  if (!message || typeof message !== "object") {
    return false;
  }

  if (message.Type === NAMEPLATE_DISTANCE_PATCH_TYPE) {
    return true;
  }

  const data = message.Data;
  if (!data || typeof data !== "object") {
    return false;
  }

  const hasMonsterRange =
    typeof data.monsterRange !== "undefined" ||
    typeof data.MonsterRange !== "undefined";
  const dataKeys = Object.keys(data);

  return hasMonsterRange && dataKeys.length <= 2;
}

interface HandleServerMessageOptions {
  relayToCefWindows?: boolean;
  executeGlobalActions?: boolean;
}

function applyTargetedCefWindowExtraData(message: any): void {
  if (!isCefInGame || typeof message?.Data?.WindowName !== "string") return;

  const target = getCefWindowRoute(message.Data.WindowName);
  const surfaceKey = new URLSearchParams(window.location.search).get(
    "btuiSurfaceKey",
  );
  if (!target || target.definition.key !== surfaceKey) return;

  // A payload-less OpenWindow is a visibility/toggle request. Keep the
  // surface's existing state; clearing it makes persistent windows such as
  // PatchNotes flash their content and then fall back to an empty state.
  if (message.ExtraData == null) return;
  const payload = message.ExtraData;
  writeWindowExtraData(payload);
  window.dispatchEvent(
    new CustomEvent("btui-window-extra-data", { detail: payload }),
  );
}

export function handleServerMessage(
  message: any,
  options: HandleServerMessageOptions = {},
): void {
  if (!message?.Type) {
    console.log("[Realtime] Message without type received");
    return;
  }

  if (isNameplateDistancePatchMessage(message)) {
    message.Type = NAMEPLATE_DISTANCE_PATCH_TYPE;
  }

  if (options.relayToCefWindows !== false) {
    if (isTauri) {
      void runtimeEmit("cef-realtime-server-message", message);
    }
  }

  const highFrequency = HIGH_FREQUENCY_MESSAGE_TYPES.has(Number(message.Type));
  if (!highFrequency) {
    console.info("[Realtime] received server message", {
      type: message.Type,
      dataKeys:
        message.Data && typeof message.Data === "object"
          ? Object.keys(message.Data)
          : [],
      hasExtraData: Boolean(message.ExtraData),
      path: window.location.pathname,
      isTauri,
    });
  }

  emit("websocketmessage", message);
  emit(getBTRealtimeEventName(message.Type), message);
  if (!highFrequency) {
    console.log("[Realtime] Processing message type:", message.Type, message);
  }

  switch (message.Type) {
    case MessageType.OpenWindow:
      if (options.executeGlobalActions === false) {
        applyTargetedCefWindowExtraData(message);
        break;
      }
      // Older game-server builds use MiniMenuToggle for /bto.  That used to
      // create the parked blue B button; keep the protocol compatible while
      // rendering the current BT menu instead.
      if (message.Data?.WindowName === "MiniMenuToggle") {
        message.Data = { ...message.Data, WindowName: "BTMenu" };
      }
      if (message.Data.Scale) {
        console.log(`[Realtime] opening scale: ${message.Data.Scale}`);
        if (!message.ExtraData) {
          message.ExtraData = {};
        }
        message.ExtraData.scale = message.Data.Scale;
      }
      console.info("[Realtime] Opening BTUI window", {
        data: message.Data,
        extraData: message.ExtraData,
      });
      openWindow(message.Data, message.ExtraData, {
        forceShow: true,
      });
      break;
    case MessageType.OpenLink:
      if (options.executeGlobalActions === false) break;
      console.info("[Realtime] Handling OpenLink message", {
        data: message.Data,
        extraData: message.ExtraData,
      });
      handleOpenLink(message.Data);
      break;
    case MessageType.LootRollUpdate:
      emit("lootrollupdate", message.Data);
      break;
    case MessageType.ClientState:
      console.debug(
        `[Realtime] client state update ${JSON.stringify(message)}`,
      );
      const state = message.Data.state ?? message.Data.State;
      if (isTauri) {
        const clientState = Number(state);
        if ([2, 3].includes(clientState)) {
          invoke("apply_nameplate_distance_patch_for_client_state", {
            clientState,
          }).catch((error) => {
            console.warn(
              "[Realtime] failed to apply nameplate patch for client state",
              error,
            );
          });
        }
      }
      emit("clientstateupdate", { payload: state });
      break;
    case NAMEPLATE_DISTANCE_PATCH_TYPE: {
      if (!isTauri) {
        console.warn(
          "[Realtime] NameplateDistancePatch received outside Tauri; skipping patch.",
        );
        break;
      }

      const nextMonsterRange = clampMonsterNameplateRange(
        Number(message.Data?.monsterRange ?? message.Data?.MonsterRange),
      );
      console.info("[Realtime] Applying server-driven nameplate distance", {
        originalType: message.Type,
        nextMonsterRange,
        data: message.Data,
      });
      emit("nameplatedistanceupdate", { monsterRange: nextMonsterRange });

      void invoke("apply_nameplate_distance_patch", {
        playerRange: FIXED_NAMEPLATE_PLAYER_RANGE,
        monsterRange: nextMonsterRange,
      }).catch((error) => {
        console.error(
          "[Realtime] failed to apply server-driven nameplate patch",
          error,
        );
      });
      break;
    }
    case MessageType.SpecSwap:
      if (!isTauri) {
        console.warn(
          "[Realtime] SpecSwap received outside Tauri; skipping INI sync.",
        );
        break;
      }

      invoke("handle_spec_swap_ini", {
        characterName: message.Data.characterName,
        previousSpecSwapId: message.Data.previousSpecSwapId,
        newSpecSwapId: message.Data.newSpecSwapId,
      })
        .then((result) => {
          console.log("[Realtime] SpecSwap INI handling result:", result);
          emit("specswapiniupdated", { payload: result });
        })
        .catch((error) => {
          console.error("[Realtime] SpecSwap INI handling failed:", error);
        });
      break;
    case MessageType.AccountHomeUpdate:
      emit("accounthomeupdate", {});
      break;
    case "AccountVaultUpdated":
      emit("accountvaultupdated", message.Data);
      break;
    case "HouseVaultUpdated":
      emit("housevaultupdated", message.Data);
      break;
    case "HouseVaultSelected":
      emit("housevaultselected", message.Data);
      break;
    case "ConsignmentMerchantUpdated":
      emit("consignmentmerchantupdated", message.Data);
      break;
    case "ConsignmentMerchantSelected":
      emit("consignmentmerchantselected", message.Data);
      break;
    case MessageType.BTChatTab:
      console.info("[Realtime] Emitting BT chat tab update", {
        data: message.Data,
      });
      emit("btwebsocketmessage", message);
      if (options.executeGlobalActions === false) break;
      persistBtChatAppTab(message.Data);
      if (isTauri) {
        void openWindow({ WindowName: "Chat" });
      } else if (!window.location.pathname.startsWith("/btui/chat")) {
        window.open("/btui/chat", "btui-chat");
      }
      break;
    case "StatusEffectsUpdated":
      emit("statuseffectsupdated", message.Data);
      break;
    case "StatusEffectsChanged":
      emit("statuseffectschanged", message.Data);
      break;
    case MessageType.QueueStateUpdate:
      emit("queuestateupdate", message.Data);
      break;
    case MessageType.FloatingUiEvent:
      emit("floatinguievent", message.Data);
      break;
    case MessageType.PlayerInfo:
      // Cache the login preference for the auto-open paths, which run outside
      // React and so cannot reach the PlayerInfo context.
      setBtuiMenuOnLoginEnabled(message.Data?.isBtuiMenuEnabled);
      // A pushed payload is as good as a fetched one, so it becomes the
      // snapshot a surface asking to refresh is answered from.
      setSharedPlayerInfo(message.Data);
      emit("btwebsocketmessage", message);
      break;
    default:
      emit("btwebsocketmessage", message);
  }
}
