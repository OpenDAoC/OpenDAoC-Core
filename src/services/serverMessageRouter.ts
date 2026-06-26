import { emit as tauriEmit } from "@tauri-apps/api/event";
import { invoke } from "@tauri-apps/api/core";
import { isTauri } from "../http/http";
import { MessageType } from "../websockets/MessageType";
import { openWindow } from "../websockets/handlers/OpenWindowHandler";
import { handleOpenLink } from "../websockets/handlers/OpenLinkHandler";

const BT_CHAT_TABS_STORAGE_KEY = "btuiChatTabs";
const BT_CHAT_ACTIVE_TAB_STORAGE_KEY = "btuiChatActiveTabId";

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
  if (isTauri) {
    tauriEmit(event, payload);
  } else {
    window.dispatchEvent(new CustomEvent(event, { detail: payload }));
  }
}

export function handleServerMessage(message: any): void {
  if (!message?.Type) {
    console.log("[Realtime] Message without type received");
    return;
  }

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

  emit("websocketmessage", message);
  console.log("[Realtime] Processing message type:", message.Type, message);

  switch (message.Type) {
    case MessageType.OpenWindow:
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
      openWindow(message.Data, message.ExtraData, { forceShow: true });
      break;
    case MessageType.OpenLink:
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
    case MessageType.BTChatTab:
      console.info("[Realtime] Emitting BT chat tab update", {
        data: message.Data,
      });
      persistBtChatAppTab(message.Data);
      emit("btwebsocketmessage", message);
      if (isTauri) {
        void openWindow({ WindowName: "Chat" });
      } else if (!window.location.pathname.startsWith("/btui/chat")) {
        window.open("/btui/chat", "btui-chat");
      }
      break;
    case MessageType.QueueStateUpdate:
      emit("queuestateupdate", message.Data);
      break;
    default:
      emit("btwebsocketmessage", message);
  }
}
