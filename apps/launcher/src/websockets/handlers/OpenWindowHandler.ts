import { invoke } from "../../runtime";
import {
  isCefInGame,
  isLauncherCefMode,
  isTauri,
  setLauncherBtuiPresentation,
} from "../../http/http";
import { errorReportingService } from "../../services/errorReportingService";
import cefWindowManifest from "../../btui/runtime/cefWindowManifest.json";
import { isCefOverlayWindowKey } from "../../btui/runtime/cefOverlaySurfaces";
import { writeWindowExtraData } from "../../btui/windowExtraData";
import {
  COMPASS_ENABLED,
  COMPASS_WINDOW_ALIASES,
} from "../../btui/ezcompass/compassEnabled";

type WindowRoute = {
  path: string;
  tab?: string;
  localStorage?: Record<string, unknown>;
};

type OpenWindowOptions = {
  forceShow?: boolean;
};

type LauncherWindowBackend = "cef" | "companion";
const LAUNCHER_BACKEND_QUERY_TIMEOUT_MS = 1_000;

type CefWindowAlias = {
  windowName: string;
  tab?: string;
  toggle?: boolean;
  localStorage?: Record<string, unknown>;
};

type CefWindowDefinition = {
  key: string;
  path: string;
  width: number;
  height: number;
  x: number;
  y: number;
  aliases: CefWindowAlias[];
};

const WINDOW_ROUTES: Record<string, WindowRoute | undefined> = {
  Items: { path: "/btui/itemdatabase" },
  MarketExplorer: { path: "/btui/auctionhouse" },
  Inventory: { path: "/btui/inventory" },
  CharacterBags: { path: "/btui/characterbags" },
  CharacterEquipment: { path: "/btui/character/equipment" },
  CharacterBonuses: { path: "/btui/character/bonuses" },
  CharacterStorage: { path: "/btui/character/bags" },
  CharacterTitles: { path: "/btui/character/titles" },
  CharacterVault: { path: "/btui/character/vault" },
  Pattern: { path: "/btui/patterns" },
  Patterns: { path: "/btui/patterns" },
  PatchNotes: { path: "/btui/patchnotes" },
  Merchant: { path: "/btui/merchant" },
  LootChest: { path: "/btui/lootchest" },
  Buyback: { path: "/btui/buyback" },
  Bestiary: { path: "/btui/bestiary" },
  LootRoll: { path: "/btui/lootroll" },
  ScoutReport: { path: "/btui/scoutreport" },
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
  TimeTrials: { path: "/btui/timetrials" },
  RealmWar: { path: "/btui/realmwar" },
  GmNpc: { path: "/btui/gmnpc" },
  TrainingDummy: { path: "/btui/trainingdummy" },
  GMNpc: { path: "/btui/gmnpc" },
  GameNPC: { path: "/btui/gmnpc" },
  Chat: { path: "/btui/chat" },
  CommandCenter: { path: "/btui/commandcenter" },
  "Command Centre": { path: "/btui/commandcenter" },
  Commands: { path: "/btui/commandcenter" },
  InGameSettings: { path: "/btui/ingamesettings" },
  Keybindings: { path: "/btui/keybindings" },
  KeyBindings: { path: "/btui/keybindings" },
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
  Wiki: { path: "/btui/wiki" },
  Help: { path: "/btui/help" },
  PositiveEffects: { path: "/btui/positiveeffects" },
  NegativeEffects: { path: "/btui/negativeeffects" },
  EzCompass: { path: "/btui/ezcompass" },
  Compass: { path: "/btui/ezcompass" },
  FloatingUI: { path: "/btui/floating-ui" },
  FloatingUiPositionEditor: { path: "/btui/floating-ui-position-editor" },
};

export function getCefWindowRoute(
  windowName: string,
):
  | { route: WindowRoute; toggle: boolean; definition: CefWindowDefinition }
  | undefined {
  const definitions = cefWindowManifest.windows as CefWindowDefinition[];
  for (const definition of definitions) {
    const alias = definition.aliases.find(
      (candidate) => candidate.windowName === windowName,
    );
    if (alias) {
      return {
        definition,
        route: {
          path: definition.path,
          tab: alias.tab,
          localStorage: alias.localStorage,
        },
        toggle: alias.toggle === true,
      };
    }
  }
  return undefined;
}

function getWebRoute(windowName: string): WindowRoute | undefined {
  return WINDOW_ROUTES[windowName];
}

/**
 * Windows whose in-game command is a toggle: running it again puts the window
 * away rather than raising it a second time.
 *
 * This needs its own list because the server stamps `Scale` on every OpenWindow
 * it sends - it defaults to 100 and is always serialised - and the router turns
 * that into `ExtraData.scale`. A window request therefore never arrives with an
 * empty payload, which is what the show/toggle decision below would otherwise
 * key on. Scale and forceShow are window chrome rather than something to show,
 * so for these windows they do not count as a payload.
 */
const TOGGLE_ON_REPEAT_WINDOWS = new Set<string>(COMPASS_WINDOW_ALIASES);

/**
 * A window request for a feature that is currently shelved, which is answered
 * by doing nothing at all - including for a server command, which is the one
 * caller the launcher cannot take the button away from.
 */
const isShelvedWindow = (windowName: string) =>
  !COMPASS_ENABLED &&
  (COMPASS_WINDOW_ALIASES as readonly string[]).includes(windowName);

const WINDOW_CHROME_KEYS = new Set(["scale", "forceShow"]);

const isWindowChromeOnly = (extraData: unknown) =>
  extraData != null &&
  typeof extraData === "object" &&
  !Array.isArray(extraData) &&
  Object.keys(extraData as Record<string, unknown>).every((key) =>
    WINDOW_CHROME_KEYS.has(key),
  );

/**
 * Whether this request means "toggle", rather than "put this on screen".
 *
 * A bare request with no payload is the player pressing the button again, and
 * for the windows that opt into it that means close. A caller that knows it
 * wants the window up says so with `forceShow` — auto-open on entering the
 * world, for one, which otherwise arrives as a toggle and takes back down a
 * window the server has just opened.
 */
const isToggleRequest = (
  windowName: string,
  extraData: unknown,
  forceShow = false,
) =>
  !forceShow &&
  (extraData == null ||
    (TOGGLE_ON_REPEAT_WINDOWS.has(windowName) &&
      isWindowChromeOnly(extraData)));

/**
 * The window's own payload, unwrapped from the envelope the request arrived in.
 *
 * Scale is window chrome the shell applies itself, and an already-wrapped
 * request carries the payload one level down.
 */
export function extractWindowPayload(extraData: unknown): unknown {
  if (extraData == null) return null;
  const record = extraData as Record<string, unknown>;
  if ("payload" in record) return record.payload;
  if ("scale" in record) {
    return Object.fromEntries(
      Object.entries(record).filter(([key]) => key !== "scale"),
    );
  }
  return extraData;
}

/**
 * Carry the alias' tab hint in the payload the target window receives.
 *
 * `persistWebWindowData` writes the tab into localStorage of whichever page
 * handled the server message — the target window only in the web shell. Every
 * other host puts the window in a browser of its own, so a request for e.g.
 * Enhance has to bring the tab along in the payload that reaches that window.
 */
export function withRouteTab(payload: unknown, tab?: string): unknown {
  if (!tab) return payload;
  if (
    payload != null &&
    (typeof payload !== "object" || Array.isArray(payload))
  )
    return payload;
  return { ...((payload as Record<string, unknown>) ?? {}), tab };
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

  const payload = extractWindowPayload(extraData);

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

/**
 * The main process owns the launch-time presentation decision. The renderer
 * also keeps a local copy for fast paths, but it can be briefly stale when the
 * setting changes or a game launch races renderer startup. Ask the host before
 * routing launcher-originated OpenWindow messages so companion windows never
 * get sent to an inactive CEF runtime.
 */
async function getLauncherWindowBackend(): Promise<LauncherWindowBackend> {
  try {
    const backend = await Promise.race<unknown>([
      invoke<unknown>("get_btui_window_backend"),
      new Promise<undefined>((resolve) =>
        window.setTimeout(
          () => resolve(undefined),
          LAUNCHER_BACKEND_QUERY_TIMEOUT_MS,
        ),
      ),
    ]);
    if (backend === "cef") {
      setLauncherBtuiPresentation("inGame");
      return backend;
    }
    if (backend === "companion") {
      setLauncherBtuiPresentation("companion");
      return backend;
    }
  } catch (error) {
    console.debug(
      "[WindowHandler] failed to read the host BTUI backend; using renderer state",
      error,
    );
  }

  return isLauncherCefMode ? "cef" : "companion";
}

function requestCefWindow(
  windowName: string,
  route: WindowRoute,
  extraData?: unknown,
  toggle = false,
  definition?: CefWindowDefinition,
  forceShow = false,
) {
  const host = window.btuiHost;
  if (!host?.requestWindow) {
    throw new Error("CEF BTUI host does not expose requestWindow");
  }

  const isPlainToggle =
    isToggleRequest(windowName, extraData, forceShow) && toggle;
  const routeUrl = new URL(route.path, window.location.origin);
  const currentUrl = new URL(window.location.href);
  for (const parameter of [
    "btuiHost",
    "btuiController",
    "btuiRelayUrl",
    "btuiRelayCommandUrl",
    "btuiRelayToken",
  ]) {
    const value = currentUrl.searchParams.get(parameter);
    if (value != null) routeUrl.searchParams.set(parameter, value);
  }
  if (definition?.key)
    routeUrl.searchParams.set("btuiSurfaceKey", definition.key);
  const routePath = routeUrl.toString();
  const signature = JSON.stringify([
    windowName,
    isPlainToggle ? "toggle" : "show",
    extraData ?? null,
  ]);
  const payload = extractWindowPayload(extraData);

  host.requestWindow(
    routePath,
    !isPlainToggle,
    signature,
    definition?.key,
    definition?.width,
    definition?.height,
    definition?.x,
    definition?.y,
    JSON.stringify(withRouteTab(payload, route.tab)),
  );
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

  if (isShelvedWindow(dto.WindowName)) {
    console.info("[WindowHandler] ignoring request for a disabled window", {
      windowName: dto.WindowName,
    });
    return;
  }

  if (isCefInGame) {
    const cefWindow = getCefWindowRoute(dto.WindowName);
    if (!cefWindow) {
      const message = `Internal launcher error: no CEF window descriptor registered for server window '${dto.WindowName}'`;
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

    persistWebWindowData(cefWindow.route, extraData);
    try {
      requestCefWindow(
        dto.WindowName,
        cefWindow.route,
        extraData,
        cefWindow.toggle,
        cefWindow.definition,
        options.forceShow,
      );
    } catch (error) {
      const message = `Internal CEF host error opening ${dto.WindowName}: ${error}`;
      console.error("[WindowHandler] CEF window request failed", error);
      void errorReportingService.reportError(
        message,
        error instanceof Error ? (error.stack ?? error.message) : String(error),
      );
    }
    return;
  }

  const launcherBackend = isTauri
    ? dto.WindowName === "FloatingUI" && !isLauncherCefMode
      ? "companion"
      : await getLauncherWindowBackend()
    : isLauncherCefMode
      ? "cef"
      : "companion";

  if (launcherBackend === "cef") {
    const cefWindow = getCefWindowRoute(dto.WindowName);
    if (!cefWindow) {
      console.warn(
        "[WindowHandler] no CEF window descriptor for window",
        dto.WindowName,
      );
      return;
    }
    const isPlainToggle =
      isToggleRequest(dto.WindowName, extraData, options.forceShow) &&
      cefWindow.toggle;
    await invoke("request_cef_window", {
      windowKey: cefWindow.definition.key,
      action: isPlainToggle ? "toggle" : "show",
    });
    return;
  }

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
    // Menu/BTMenu is a persistent in-game surface and the server may announce
    // it repeatedly. In a plain browser there is no separate native window to
    // receive it, so routing it in this tab would continually replace the
    // launcher (or whichever web-shell page the player is using).
    if (new URL(route.path, window.location.origin).pathname === "/btui/menu") {
      return;
    }
    navigateWebShell(route.path);
    return;
  }

  try {
    // A toggle carries nothing at all, so the native side sees an empty request
    // and puts an already-visible window away instead of raising it again. The
    // scale it drops on the floor is the server's default, which these windows
    // manage themselves anyway.
    const isNativeToggle =
      TOGGLE_ON_REPEAT_WINDOWS.has(dto.WindowName) &&
      isWindowChromeOnly(extraData);

    const rustExtraData = isNativeToggle
      ? undefined
      : extraData == null
        ? options.forceShow
          ? { forceShow: true }
          : undefined
        : "payload" in extraData
          ? { ...extraData, forceShow: options.forceShow }
          : "scale" in extraData && dto.WindowName !== "ScoutReport"
            ? {
                scale: extraData.scale,
                forceShow: options.forceShow,
                payload: Object.fromEntries(
                  Object.entries(extraData).filter(([key]) => key !== "scale"),
                ),
              }
            : {
                payload:
                  dto.WindowName === "ScoutReport"
                    ? extractWindowPayload(extraData)
                    : extraData,
                forceShow: options.forceShow,
              };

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

/**
 * Put a window on screen now, for a setting the player has just turned on.
 *
 * Only in game: a settings toggle that says what happens on login has nothing to
 * act on until the player is in the world, and outside it the same request would
 * raise a launcher window nobody asked for. `forceShow` keeps this from reading
 * as the player pressing the button a second time, which would take down a
 * window they had already opened themselves.
 */
export const showWindowIfInGame = (windowName: string) => {
  const show = () =>
    openWindow({ WindowName: windowName }, undefined, {
      forceShow: true,
    }).catch((error) =>
      console.warn("[WindowHandler] failed to show window", {
        windowName,
        error,
      }),
    );

  if (isCefInGame) {
    void show();
    return;
  }

  // Launcher settings can be opened from the tray while DAoC is already
  // running. In companion mode there is no in-game CEF surface to report this
  // through, so ask the Electron host whether the game is running before
  // creating a desktop window. This keeps the setting inert on the login
  // screen while allowing Floating UI and auto-open windows to appear when
  // enabled mid-session.
  if (!isTauri) return;
  void invoke<boolean>("is_game_running")
    .then((running) => {
      if (running) return show();
    })
    .catch((error) =>
      console.debug("[WindowHandler] could not check game activity", {
        windowName,
        error,
      }),
    );
};

/**
 * Put away a window the player asked to hide from another page, e.g. the help
 * guide's Hide button. Callers only ask for a window they know is up (see the
 * `btui-visible-windows` event), which matters in game: a page there can only
 * ask the host to toggle a surface, not to hide it outright.
 */
export const hideWindow = async (windowName: string) => {
  try {
    if (isCefInGame) {
      const cefWindow = getCefWindowRoute(windowName);
      if (!cefWindow) return;
      requestCefWindow(
        windowName,
        cefWindow.route,
        undefined,
        true,
        cefWindow.definition,
      );
      return;
    }
    if (!isTauri) return;
    if ((await getLauncherWindowBackend()) === "cef") {
      await setCefWindowVisibility(windowName, false);
      return;
    }
    await invoke("hide_btui_window_by_name", { windowName });
  } catch (error) {
    console.warn("[WindowHandler] failed to hide window", {
      windowName,
      error,
    });
  }
};

/**
 * Put a window away because the server asked, e.g. the player walked out of
 * range of the NPC that opened it. Only in-game CEF surfaces can be closed this
 * way; companion windows are left to the player. A window that is not up, or
 * has no CEF surface, is a no-op.
 */
export const closeWindow = async (windowName: string) => {
  if (!isLauncherCefMode) return;
  try {
    await setCefWindowVisibility(windowName, false);
  } catch (error) {
    console.warn("[WindowHandler] failed to close window", {
      windowName,
      error,
    });
  }
};

export const setCefWindowVisibility = async (
  windowName: string,
  visible: boolean,
) => {
  if (!isLauncherCefMode) return;
  const cefWindow = getCefWindowRoute(windowName);
  if (!cefWindow) return;
  await invoke("request_cef_window", {
    windowKey: cefWindow.definition.key,
    action: visible ? "show" : "hide",
  });
};

/**
 * Put every BTUI surface away, and answer with the keys that were up.
 *
 * BTUI belongs to a character in the world. The client keeps running between
 * characters, and a surface nobody hides simply stays up — over the character
 * select screen, which has no BTUI to speak of.
 *
 * The host decides what was open rather than the launcher remembering what it
 * once showed: a window can be closed from its own page, which never reaches
 * the launcher, and guessing from here would resurrect windows the player had
 * deliberately put away. Overlays are left alone; see the native command.
 *
 * The keys come back bottom of the stack first, which is the order
 * `showCefWindows` wants.
 */
export const hideAllCefWindows = async (): Promise<string[]> => {
  if (!isLauncherCefMode) return [];

  try {
    const hidden = await invoke<string[]>("hide_all_cef_windows");
    return Array.isArray(hidden) ? hidden : [];
  } catch (error) {
    console.warn("[WindowHandler] failed to hide CEF windows", error);
    return [];
  }
};

/**
 * Raise a set of surfaces by manifest key, in the order given.
 *
 * Each show raises the window it names, so passing the keys bottom-first
 * rebuilds the stack the player was looking at.
 */
export const showCefWindows = async (windowKeys: readonly string[]) => {
  if (!isLauncherCefMode) return;

  const known = new Set(
    (cefWindowManifest.windows as CefWindowDefinition[])
      .filter((definition) => !isCefOverlayWindowKey(definition.key))
      .map((definition) => definition.key),
  );
  for (const windowKey of new Set(windowKeys)) {
    if (!known.has(windowKey)) continue;
    try {
      await invoke("request_cef_window", { windowKey, action: "show" });
    } catch (error) {
      console.warn("[WindowHandler] failed to restore CEF window", {
        key: windowKey,
        error,
      });
    }
  }
};

class Dto {
  WindowName!: string;
}
