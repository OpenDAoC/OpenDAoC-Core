import { invoke } from "@tauri-apps/api/core";
import { isTauri } from "../../http/http";
import { errorReportingService } from "../../services/errorReportingService";
import { writeWindowExtraData } from "../../btui/windowExtraData";

type WindowRoute = {
  path: string;
  tab?: string;
  localStorage?: Record<string, unknown>;
};

type OpenWindowOptions = {
  forceShow?: boolean;
};

const WINDOW_ROUTES: Record<string, WindowRoute | undefined> = {
  Items: { path: "/btui/itemdatabase" },
  MarketExplorer: { path: "/btui/auctionhouse" },
  Inventory: { path: "/btui/inventory" },
  Pattern: { path: "/btui/patterns" },
  Patterns: { path: "/btui/patterns" },
  PatchNotes: { path: "/btui/patchnotes" },
  Merchant: { path: "/btui/merchant" },
  LootChest: { path: "/btui/lootchest" },
  LootRoll: { path: "/btui/lootroll" },
  Craft: { path: "/btui/craft", tab: "Craft" },
  Enhance: { path: "/btui/craft", tab: "Enhance" },
  // The template builder and keep forge are craft window tabs; older servers
  // still send them as windows of their own.
  Template: { path: "/btui/craft", tab: "Template" },
  KeepReforge: { path: "/btui/craft", tab: "KeepReforge" },
  Reforge: { path: "/btui/craft", tab: "KeepReforge" },
  LFG: { path: "/btui/lfg" },
  Group: { path: "/btui/group" },
  GuildFinder: { path: "/btui/guildfinder" },
  Guild: { path: "/btui/guild" },
  RealmWar: { path: "/btui/realmwar" },
  GmNpc: { path: "/btui/gmnpc" },
  GMNpc: { path: "/btui/gmnpc" },
  GameNPC: { path: "/btui/gmnpc" },
  Chat: { path: "/btui/chat" },
  CommandCenter: { path: "/btui/commandcenter" },
  "Command Centre": { path: "/btui/commandcenter" },
  Commands: { path: "/btui/commandcenter" },
  KeyBindings: { path: "/btui/keybindings" },
  Keybindings: { path: "/btui/keybindings" },
  Keys: { path: "/btui/keybindings" },
  InGameSettings: { path: "/btui/ingamesettings" },
  Settings: { path: "/btui/ingamesettings" },
  Customise: { path: "/btui/charactercustomiser" },
  CharacterCustomiser: { path: "/btui/charactercustomiser" },
  CharacterPage: { path: "/btui/character" },
  Bug: { path: "/btui/bugs" },
  Feedback: { path: "/btui/feedback" },
  Journal: { path: "/btui/map" },
  Map: { path: "/btui/map" },
  QuestLog: { path: "/btui/questlog" },
  Form: { path: "/btui/form" },
  BTForm: { path: "/btui/form" },
  RealmWarMap: {
    path: "/btui/map",
    localStorage: { Map: { map: "Frontiers" } },
  },
  Basic: { path: "/btui/basic" },
  Sequences: { path: "/btui/sequences" },
  Menu: { path: "/btui/menu" },
  BTMenu: { path: "/btui/menu?variant=bt" },
  // Compatibility for older server commands: the legacy B button is retired.
  MiniMenuToggle: { path: "/btui/menu?variant=bt" },
  MiniMenu: { path: "/btui/minimenu" },
  RealmHonor: { path: "/btui/realmhonormenu" },
  Loyalty: { path: "/btui/loyalty" },
  RealmLoyalty: { path: "/btui/loyalty" },
  Tips: { path: "/btui/tips" },
  PositiveEffects: { path: "/btui/positiveeffects" },
  NegativeEffects: { path: "/btui/negativeeffects" },
  FloatingUI: { path: "/btui/floating-ui" },
  FloatingUiPositionEditor: { path: "/btui/floating-ui-position-editor" },
};

function getWebRoute(windowName: string): WindowRoute | undefined {
  return WINDOW_ROUTES[windowName];
}

function persistWebWindowData(route: WindowRoute, extraData?: any) {
  if (route.tab) {
    localStorage.setItem("Tab", JSON.stringify({ tab: route.tab }));
    window.dispatchEvent(
      new CustomEvent("btui-tab-updated", { detail: { tab: route.tab } }),
    );
  }

  Object.entries(route.localStorage ?? {}).forEach(([key, value]) => {
    localStorage.setItem(key, JSON.stringify(value));
  });

  const payload =
    extraData == null
      ? undefined
      : "payload" in extraData
        ? extraData.payload
        : "scale" in extraData
          ? Object.fromEntries(
              Object.entries(extraData).filter(([key]) => key !== "scale"),
            )
          : extraData;

  if (payload == null) {
    writeWindowExtraData(null);
    window.dispatchEvent(new CustomEvent("btui-window-extra-data"));
    return;
  }

  writeWindowExtraData(payload);
  window.dispatchEvent(
    new CustomEvent("btui-window-extra-data", { detail: payload }),
  );
}

function navigateWebShell(path: string) {
  if (window.location.pathname !== path) {
    window.history.pushState({}, "", path);
  }

  window.dispatchEvent(new PopStateEvent("popstate", { state: {} }));
}

export const openWindow = async (
  dto: Dto,
  extraData?: any,
  options: OpenWindowOptions = {},
) => {
  console.log(
    `[${new Date().toISOString()}] openWindow Rust ${dto.WindowName}`,
    { extraData, options },
  );

  if (!isTauri) {
    const route = getWebRoute(dto.WindowName);
    if (!route) {
      const message = `Internal launcher error: no BTUI route registered for server window '${dto.WindowName}'`;
      console.warn("[WindowHandler] no web route for window", {
        dto,
        extraData,
      });
      void errorReportingService.reportError(
        message,
        JSON.stringify({ dto, extraData, options }),
      );
      return;
    }

    persistWebWindowData(route, extraData);
    navigateWebShell(route.path);
    return;
  }

  try {
    const rustExtraData =
      extraData == null
        ? options.forceShow
          ? { forceShow: true }
          : undefined
        : "payload" in extraData
          ? { ...extraData, forceShow: options.forceShow }
          : "scale" in extraData
            ? {
                scale: extraData.scale,
                forceShow: options.forceShow,
                payload: Object.fromEntries(
                  Object.entries(extraData).filter(([key]) => key !== "scale"),
                ),
              }
            : { payload: extraData, forceShow: options.forceShow };

    console.log("[WindowHandler] invoking open_webview_window", {
      dto,
      rustExtraData,
    });
    // Mapping to Rust command arguments: dto, extra_data
    // Tauri typically handles camelCase serialization for arguments.
    // We pass the structure that matches OpenWindowDto and OpenWindowExtra
    await invoke("open_webview_window", {
      dto: dto,
      extraData: rustExtraData,
    });
    console.info("[WindowHandler] open_webview_window completed", {
      dto,
      rustExtraData,
    });
  } catch (e) {
    const message = `Internal launcher error opening ${dto.WindowName}: ${e}`;
    console.error(`[WindowHandler] got error opening ${dto.WindowName}: ${e}`);
    void errorReportingService.reportError(
      message,
      e instanceof Error ? (e.stack ?? e.message) : String(e),
    );
  }
};

class Dto {
  WindowName!: string;
}
