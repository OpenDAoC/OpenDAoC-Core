import { useEffect, useState } from "react";
import { readTextFile, writeTextFile } from "@tauri-apps/plugin-fs";
import { invoke } from "@tauri-apps/api/core";
import { getCurrentWebviewWindow } from "@tauri-apps/api/webviewWindow";
import BTUIWindow from "../components/BTUIWindow";
import KeyBindingsPanel from "../../login/KeyBindingsPanel";
import { isTauri } from "../../http/http";
import {
  Config,
  FIXED_NAMEPLATE_PLAYER_RANGE,
  LogFilter,
} from "../../models/config";
import {
  DEFAULT_KEY_BINDINGS,
  HOTKEY_ACTIONS,
  normalizeHotkeyBinding,
  normalizeKeyBindings,
} from "../../hotkeys/hotkeyActions";
import { WindowType } from "../../util";
import { launcherConfigBaseDir } from "../../storage";
import { DEFAULT_FLOATING_UI_APPEARANCE } from "../floating-ui/settings";

const SIZE = {
  Width: 900,
  Height: 650,
};

const DEFAULT_CONFIG: Config = {
  gamePath: "",
  devOptions: { logLevel: LogFilter.Info, localServer: false },
  loginOptions: { autoLogin: false },
  uiOptions: {
    keepBtuiVisibleOnBlur: false,
    btuiWindowMode: "companion",
    linuxGameLaunchMode: "manual",
    linuxGameCustomCommand: "",
    floatingUiAppearance: DEFAULT_FLOATING_UI_APPEARANCE,
    nameplateDistancePatch: {
      enabled: true,
      playerRange: FIXED_NAMEPLATE_PLAYER_RANGE,
      monsterRange: 1200,
    },
  },
  keyBindings: DEFAULT_KEY_BINDINGS,
};

async function readConfig(): Promise<Config> {
  if (!isTauri) return DEFAULT_CONFIG;

  const contents = await readTextFile("config.json", {
    baseDir: launcherConfigBaseDir(),
  });
  const config = JSON.parse(contents) as Config;

  return {
    ...DEFAULT_CONFIG,
    ...config,
    devOptions: config.devOptions ?? DEFAULT_CONFIG.devOptions,
    loginOptions: config.loginOptions ?? DEFAULT_CONFIG.loginOptions,
    uiOptions: {
      ...DEFAULT_CONFIG.uiOptions,
      ...(config.uiOptions ?? {}),
    },
    keyBindings: normalizeKeyBindings(config.keyBindings),
  };
}

function KeyBindingsWindow() {
  const [config, setConfig] = useState<Config>(DEFAULT_CONFIG);
  const [keyBindings, setKeyBindings] = useState(
    normalizeKeyBindings(DEFAULT_CONFIG.keyBindings),
  );
  const [error, setError] = useState("");

  useEffect(() => {
    readConfig()
      .then((nextConfig) => {
        setConfig(nextConfig);
        setKeyBindings(normalizeKeyBindings(nextConfig.keyBindings));
      })
      .catch((err) => {
        console.warn("[KeyBindings] Failed to load config", err);
        setError("Could not load launcher config.");
      });
  }, []);

  const updateRuntimeHotkeys = (bindings: Config["keyBindings"]) => {
    if (!isTauri) return;

    const runtimeBindings = Object.fromEntries(
      HOTKEY_ACTIONS.flatMap((action) => {
        const binding = normalizeHotkeyBinding(bindings[action.id] ?? "");
        if (!/^[A-Z0-9]$/.test(binding)) return [];
        return [[binding, action.id]];
      }),
    );

    invoke("set_runtime_hotkeys", { bindings: runtimeBindings }).catch(
      (err) => {
        console.warn("[KeyBindings] Failed to update runtime hotkeys", err);
      },
    );
  };

  const saveConfig = (nextConfig: Config) => {
    if (!isTauri) return;

    const normalizedConfig = {
      ...nextConfig,
      keyBindings: normalizeKeyBindings(nextConfig.keyBindings),
    };

    writeTextFile("config.json", JSON.stringify(normalizedConfig), {
      baseDir: launcherConfigBaseDir(),
    });
    updateRuntimeHotkeys(normalizedConfig.keyBindings);
    invoke("set_config", { val: normalizedConfig }).catch((err) => {
      console.warn("[KeyBindings] Failed to update runtime config", err);
    });
  };

  const closeWindow = () => {
    if (isTauri) {
      void getCurrentWebviewWindow().hide();
    } else {
      window.history.back();
    }
  };

  return (
    <BTUIWindow
      width={SIZE.Width}
      height={SIZE.Height}
      type={WindowType.KeyBindings}
      containerClassName={`w-[${SIZE.Width}px] h-[${SIZE.Height}px]`}
      stickyInputFocus
      showCornerIcons
    >
      <KeyBindingsPanel
        keyBindings={keyBindings}
        config={config}
        error={error}
        setError={setError}
        onConfigChange={setConfig}
        onKeyBindingsChange={setKeyBindings}
        onSaveConfig={saveConfig}
        onBack={closeWindow}
        inWindow
      />
    </BTUIWindow>
  );
}

export default KeyBindingsWindow;
