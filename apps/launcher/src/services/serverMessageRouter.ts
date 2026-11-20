import { emit as runtimeEmit, invoke } from "../runtime";
import { isCefInGame, isTauri } from "../http/http";
import { FIXED_NAMEPLATE_PLAYER_RANGE } from "../models/config";
import { MessageType } from "../websockets/MessageType";
import {
  closeWindow,
  hideWindow,
  extractWindowPayload,
  getCefWindowRoute,
  openWindow,
  withRouteTab,
} from "../websockets/handlers/OpenWindowHandler";
import { writeWindowExtraData } from "../btui/windowExtraData";
import { QUEST_TRACKER_WINDOW } from "../btui/api/questTracker";
import { handleOpenLink } from "../websockets/handlers/OpenLinkHandler";
import { getBTRealtimeEventName } from "./cefRealtimeBridge";
import { setBtuiMenuOnLoginEnabled } from "./btuiMenuOnLogin";
import { setSharedPlayerInfo } from "./playerInfoSource";
import type * as InventorySource from "./inventorySource";
import {
  CHARACTER_INVENTORY_CONTAINER,
  consignmentContainerKey,
  houseVaultContainerKey,
  resetInventoryRevisions,
  shouldApplyInventoryPush,
  vaultContainerKey,
} from "./inventoryRevisions";

export const REALTIME_RECONNECTED_TYPE = "RealtimeReconnected";

/**
 * The shared inventory copy is loaded on the first message that needs it.
 *
 * It brings the shared store, and with it immer and zustand, and this module is
 * on the launcher's startup path — where none of that is wanted before the
 * login screen has painted. Callbacks run in the order they were queued, so a
 * burst of pushes still applies in sequence, and every call after the first is
 * synchronous.
 */
let inventorySource: typeof InventorySource | null = null;
let inventorySourceLoad: Promise<typeof InventorySource> | null = null;

function withInventorySource(
  run: (source: typeof InventorySource) => void,
): void {
  if (inventorySource) {
    run(inventorySource);
    return;
  }
  inventorySourceLoad ??= import("./inventorySource").then((loaded) => {
    inventorySource = loaded;
    return loaded;
  });
  void inventorySourceLoad.then(run).catch((error) => {
    console.error("[Realtime] shared inventory unavailable", error);
  });
}

const BT_CHAT_TABS_STORAGE_KEY = "btuiChatTabs";
const BT_CHAT_ACTIVE_TAB_STORAGE_KEY = "btuiChatActiveTabId";
const NAMEPLATE_DISTANCE_PATCH_TYPE = "NameplateDistancePatch";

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

// Which container an inventory push belongs to, or null when the message is not
// an inventory push (or doesn't identify its container).
function inventoryContainerForMessage(message: any): string | null {
  const data = message?.Data;
  switch (message?.Type) {
    case MessageType.PartialInventoryUpdate:
      return CHARACTER_INVENTORY_CONTAINER;
    case "AccountVaultUpdated":
      return typeof data?.vaultType === "string"
        ? vaultContainerKey(data.vaultType)
        : null;
    case "HouseVaultUpdated":
      return data?.houseNumber != null && data?.vaultIndex != null
        ? houseVaultContainerKey(data.houseNumber, data.vaultIndex)
        : null;
    case "ConsignmentMerchantUpdated":
      return data?.houseNumber != null
        ? consignmentContainerKey(data.houseNumber)
        : null;
    default:
      return null;
  }
}

// True when the push may be handed to the surfaces. A push that doesn't follow
// on from the revision this renderer holds is dropped instead of applied — the
// slots it carries are correct, but the ones it doesn't carry are not — and the
// container refetches.
function passesInventoryRevisionCheck(message: any): boolean {
  const container = inventoryContainerForMessage(message);
  if (!container) {
    return true;
  }

  const applied = shouldApplyInventoryPush(
    container,
    message.Revision,
    message.PrevRevision,
  );
  if (!applied) {
    console.warn("[Realtime] dropping inventory push out of sequence", {
      container,
      type: message.Type,
      revision: message.Revision,
      prevRevision: message.PrevRevision,
    });
  }
  return applied;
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
  // A tab hint is the exception: the launcher drives this surface with a bare
  // show command, so the alias' tab (Enhance, say) only reaches the window that
  // has to act on it through the relayed message.
  if (message.ExtraData == null && !target.route.tab) return;
  const payload = withRouteTab(
    extractWindowPayload(message.ExtraData),
    target.route.tab,
  );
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
    console.warn("[Realtime] Message without type received");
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

  // Relayed first: every window anchors on the fetches it made itself, so each
  // one decides for itself whether the push follows on from what it holds.
  if (!passesInventoryRevisionCheck(message)) {
    return;
  }

  emit("websocketmessage", message);
  emit(getBTRealtimeEventName(message.Type), message);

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
    case MessageType.CloseWindow:
      // Like an open, a close is a launcher-level action: companion surfaces
      // keep their feed but must not each act on it.
      if (options.executeGlobalActions === false) break;
      if (message.Data?.WindowName === QUEST_TRACKER_WINDOW) {
        // "/quests" toggling the tracker off is the player's own choice, not
        // the server tidying up an NPC window, so it hides the tracker in
        // companion mode too.
        void hideWindow(QUEST_TRACKER_WINDOW);
      } else if (message.Data?.WindowName) {
        void closeWindow(message.Data.WindowName);
      }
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
    case MessageType.ScoutReportUpdate:
      emit("scoutreportupdate", message.Data);
      break;
    case MessageType.ClientState:
      console.debug(
        `[Realtime] client state update ${JSON.stringify(message)}`,
      );
      const state = message.Data.state ?? message.Data.State;
      if (Number(state) === 4 && options.executeGlobalActions !== false) {
        // Entering the world covers a login, a character switch and a zone,
        // which the client cannot tell apart. One read here answers all of
        // them for every surface, instead of each one asking on its own.
        withInventorySource((source) =>
          source.refreshSharedInventory("entered-world"),
        );
      }
      if (Number(state) === 4) {
        // A character just loaded, and its revision counter started over. The
        // surfaces refetch off their own character-change handling, so this
        // only drops the anchors that are no longer comparable.
        resetInventoryRevisions("resync-character-change");
      }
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
      // CEF receives a relay of the launcher's event. Desktop companion
      // windows can instead be the server's direct recipient for this token.
      if (isCefInGame && options.executeGlobalActions === false) break;
      invoke("handle_spec_swap_ini", {
        characterName: message.Data.characterName,
        previousSpecSwapId: message.Data.previousSpecSwapId,
        newSpecSwapId: message.Data.newSpecSwapId,
        swapId: message.Data.swapId,
      })
        .then((result) => {
          console.log("[Realtime] SpecSwap INI handling result:", result);
          emit("specswapiniupdated", { payload: result });
        })
        .catch((error) => {
          console.error("[Realtime] SpecSwap INI handling failed:", error);
        });
      break;
    case MessageType.PartialInventoryUpdate:
      // Merged into the shared copy once, by the window that owns the stream;
      // the store patch is what the other surfaces apply. The message still
      // goes out for the surfaces that hold their own state (vaults, equipped
      // gear, pattern previews).
      if (options.executeGlobalActions !== false) {
        const updates = Array.isArray(message.Data) ? message.Data : [];
        withInventorySource((source) =>
          source.applySharedInventoryUpdates(updates),
        );
      }
      emit("btwebsocketmessage", message);
      break;
    case MessageType.UpdateInventory:
      // A blanket "your inventory changed" with no slots attached: the server
      // sends it only for a change the push stream does not carry, so it is
      // taken at its word. The vault containers each surface holds re-anchor
      // from their own fetch; the carried items are one copy, read once.
      resetInventoryRevisions("resync-inventory-updated", {
        requestResync: true,
        skipResyncFor: [CHARACTER_INVENTORY_CONTAINER],
      });
      if (options.executeGlobalActions !== false) {
        withInventorySource((source) =>
          source.refreshSharedInventory("inventory-updated", { maxAgeMs: 0 }),
        );
      }
      emit("btwebsocketmessage", message);
      break;
    case REALTIME_RECONNECTED_TYPE:
      // Pushes sent while the hub was away are gone, so this one always reads,
      // and every surface re-anchors what it holds itself — equipped gear
      // included. Nothing is skipped here: unlike the blanket signal, there is
      // no push stream to have covered the break.
      resetInventoryRevisions("resync-reconnect", { requestResync: true });
      if (options.executeGlobalActions !== false) {
        withInventorySource((source) =>
          source.refreshSharedInventory("reconnect", { maxAgeMs: 0 }),
        );
      }
      emit("btwebsocketmessage", message);
      break;
    case MessageType.AccountHomeUpdate:
      emit("accounthomeupdate", {});
      break;
    case "FriendPresenceUpdated":
      emit("friendpresenceupdated", message.Data);
      break;
    case "FriendGraphUpdated":
      emit("friendgraphupdated", message.Data);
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
    case MessageType.GroupJoinRequest:
      emit("groupjoinrequest", message.Data);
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
