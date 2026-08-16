import "./../shared.css";

import { useCallback, useEffect, useRef, useState } from "react";

import { BTPanel, BTText, BTTextButton, BTWindowShell } from "../design-system";
import { usePlayerInfo } from "../components/PlayerInfoProvider";
import { useListen } from "../../hooks/useListen";
import { MessageType } from "../../websockets/MessageType";
import {
  Config,
  FIXED_NAMEPLATE_PLAYER_RANGE,
  LogFilter,
} from "../../models/config";
import { DEFAULT_MENU_ITEM_GAP, DEFAULT_MENU_SCALE } from "../menuLayout";
import { DEFAULT_FLOATING_UI_APPEARANCE } from "../floating-ui/settings";
import {
  canPersistLauncherConfig,
  commitConfigChange,
  readLauncherConfigFile,
} from "../../launcherConfig";
import { readWindowExtraData } from "../windowExtraData";
import { WindowType } from "../../util";
import {
  parseSettingsCategory,
  SHARED_SETTINGS_CATEGORIES,
} from "../../settings/categories";
import {
  MIN_MONSTER_NAMEPLATE_RANGE,
  SharedSettingsPanel,
} from "../../settings/panels";
import { useSettingsRefresh } from "../../settings/refresh";
import { SettingsSkinProvider } from "../../settings/skin";
import { BTUI_SETTINGS_SKIN, NINE_SLICE_FRAME_STYLE } from "./skin";

const SIZE = {
  Width: 900,
  Height: 620,
};

const DEFAULT_CONFIG: Config = {
  gamePath: "",
  devOptions: { logLevel: LogFilter.Info, localServer: false },
  loginOptions: { autoLogin: false },
  uiOptions: {
    disableMapPatching: false,
    keepBtuiVisibleOnBlur: false,
    btuiPresentation: { mode: "inGame" },
    btuiMenuOrientation: "horizontal",
    btuiMenuItemGap: DEFAULT_MENU_ITEM_GAP,
    btuiMenuScale: DEFAULT_MENU_SCALE,
    btuiWindowMode: "companion",
    linuxGameLaunchMode: "manual",
    linuxGameCustomCommand: "",
    floatingUiEnabled: false,
    floatingUiAppearance: DEFAULT_FLOATING_UI_APPEARANCE,
    nameplateDistancePatch: {
      enabled: true,
      playerRange: FIXED_NAMEPLATE_PLAYER_RANGE,
      monsterRange: MIN_MONSTER_NAMEPLATE_RANGE,
    },
    clipboardPasteEnabled: true,
  },
  keyBindings: {},
};

async function readConfig(): Promise<Config> {
  // In game this window is a CEF surface rather than a launcher window, and it
  // reaches config.json over the relay like any other. Gating on `isTauri` left
  // every panel showing the defaults there and, worse, showing a window as
  // enabled that the player had turned off.
  if (!canPersistLauncherConfig) return DEFAULT_CONFIG;

  const config = (await readLauncherConfigFile()) as Config;

  return {
    ...DEFAULT_CONFIG,
    ...config,
    devOptions: config.devOptions ?? DEFAULT_CONFIG.devOptions,
    loginOptions: config.loginOptions ?? DEFAULT_CONFIG.loginOptions,
    uiOptions: {
      ...DEFAULT_CONFIG.uiOptions,
      ...(config.uiOptions ?? {}),
    },
  };
}

function readRequestedCategory(): string | undefined {
  return parseSettingsCategory(
    readWindowExtraData(),
    SHARED_SETTINGS_CATEGORIES,
  );
}

export default function InGameSettings() {
  const { authStatus, setPlayerInfo } = usePlayerInfo();
  const [config, setConfig] = useState<Config>(DEFAULT_CONFIG);
  const [selected, setSelected] = useState<string>(
    () => readRequestedCategory() ?? "gameplay",
  );
  const [loadError, setLoadError] = useState("");

  // A later open can request a different tab. The window is only hidden, never
  // destroyed, so the payload arrives as an event rather than an initial read.
  useEffect(() => {
    const applyExtraData = (event: Event) => {
      const category = parseSettingsCategory(
        (event as CustomEvent).detail,
        SHARED_SETTINGS_CATEGORIES,
      );
      if (category) setSelected(category);
    };
    window.addEventListener("btui-window-extra-data", applyExtraData);
    return () =>
      window.removeEventListener("btui-window-extra-data", applyExtraData);
  }, []);

  // Keep player info current from the server's SignalR push, the same way the
  // other data windows do, so the Gameplay panel reflects the live tips state.
  useListen("btwebsocketmessage", (wspayload: any) => {
    const message = wspayload.payload;
    if (message?.Type === MessageType.PlayerInfo) {
      setPlayerInfo(message.Data);
    }
  });

  // What this window believes it has already written. Saves are diffed against
  // it rather than against the file, so the other windows' settings survive.
  const savedConfig = useRef<Config>(DEFAULT_CONFIG);
  // Saves still on their way to disk. A refresh landing between the change and
  // the write would read the file back without it and undo it on screen.
  const pendingSaves = useRef(0);

  const refreshConfig = useCallback(() => {
    if (pendingSaves.current > 0) return;

    readConfig()
      .then((next) => {
        if (pendingSaves.current > 0) return;
        savedConfig.current = next;
        setConfig(next);
        setLoadError("");
      })
      .catch((err) => {
        console.warn("[InGameSettings] Failed to load config", err);
        setLoadError("Could not load launcher config.");
      });
  }, []);

  // The window is hidden rather than destroyed, so an open after the first one
  // does not remount it. The launcher's own settings window writes config.json
  // in the meantime, and what is on disk is what those settings actually are,
  // so it is read again on the way back up.
  useSettingsRefresh(refreshConfig);

  // Persist config changes made from the panels.
  const onConfigChange = (next: Config) => {
    setConfig(next);
    const previous = savedConfig.current;
    savedConfig.current = next;
    pendingSaves.current += 1;
    void commitConfigChange(previous, next)
      .catch((err) => {
        console.warn("[InGameSettings] Failed to save config", err);
      })
      .finally(() => {
        pendingSaves.current -= 1;
      });
  };

  const activeCategory =
    SHARED_SETTINGS_CATEGORIES.find((c) => c.id === selected) ??
    SHARED_SETTINGS_CATEGORIES[0];

  return (
    <BTWindowShell
      authStatus={authStatus}
      type={WindowType.InGameSettings}
      width={SIZE.Width}
      height={SIZE.Height}
      background="none"
      contentClassName="relative h-full w-full overflow-hidden p-0"
      showCornerIcons
    >
      <div
        className="ysabeau nine-slice-frame h-full w-full text-white"
        style={NINE_SLICE_FRAME_STYLE}
      >
        <div className="ysabeau flex h-full w-full flex-col px-[2px] pb-[4px] pt-[6px] text-left">
          <div className="relative flex h-[34px] shrink-0 items-center justify-between px-3">
            <div className="pointer-events-none absolute inset-0 flex items-center justify-center">
              <div className="ysabeauBold text-lg text-white outlineText">
                In-Game Settings
              </div>
            </div>
          </div>

          <div className="mt-1 flex min-h-0 flex-1 gap-1">
            {/* Sidebar */}
            <BTPanel
              variant="framed"
              className="w-[168px] shrink-0 overflow-y-auto p-[4px]"
            >
              <div className="flex flex-col gap-1">
                {SHARED_SETTINGS_CATEGORIES.map((item) => (
                  <BTTextButton
                    key={item.id}
                    fullWidth
                    active={selected === item.id}
                    onClick={() => setSelected(item.id)}
                  >
                    {item.label}
                  </BTTextButton>
                ))}
              </div>
            </BTPanel>

            {/* Content */}
            <BTPanel variant="framed" className="flex min-h-0 flex-1 flex-col">
              <div className="bt-border-b px-[6px] py-[6px]">
                <BTText as="div" size="text-lg" bold>
                  {activeCategory.label}
                </BTText>
                <BTText as="div" size="text-sm" tone="muted">
                  {activeCategory.description}
                </BTText>
              </div>
              <div className="min-h-0 flex-1 overflow-y-auto px-[4px] py-1">
                {loadError && (
                  <BTText
                    as="div"
                    size="text-sm"
                    tone="danger"
                    className="mt-3"
                  >
                    {loadError}
                  </BTText>
                )}
                <SettingsSkinProvider skin={BTUI_SETTINGS_SKIN}>
                  <SharedSettingsPanel
                    category={selected}
                    config={config}
                    onConfigChange={onConfigChange}
                  />
                </SettingsSkinProvider>
              </div>
            </BTPanel>
          </div>
        </div>
      </div>
    </BTWindowShell>
  );
}
