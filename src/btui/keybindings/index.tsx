import { useEffect, useRef, useState } from "react";
import { invoke } from "../../runtime";
import { getCurrentWebviewWindow } from "../../runtime";
import BTUIWindow from "../components/BTUIWindow";
import KeyBindingsPanel from "../../login/KeyBindingsPanel";
import { isBTUIRuntime, isTauri } from "../../http/http";
import {
  Config,
  FIXED_NAMEPLATE_PLAYER_RANGE,
  LogFilter,
} from "../../models/config";
import {
  DEFAULT_KEY_BINDINGS,
  buildRuntimeHotkeyBindings,
  normalizeKeyBindings,
} from "../../hotkeys/hotkeyActions";
import { WindowType } from "../../util";
import {
  commitConfigChange,
  readLauncherConfigFile,
} from "../../launcherConfig";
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
  if (!isBTUIRuntime) return DEFAULT_CONFIG;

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
    keyBindings: normalizeKeyBindings(config.keyBindings),
  };
}

function KeyBindingsWindow() {
  const [config, setConfig] = useState<Config>(DEFAULT_CONFIG);
  const [keyBindings, setKeyBindings] = useState(
    normalizeKeyBindings(DEFAULT_CONFIG.keyBindings),
  );
  const [error, setError] = useState("");
  // See the settings window: saves carry this window's own changes over the
  // file as it stands, so the other windows' settings are not reverted.
  const savedConfig = useRef<Config>(DEFAULT_CONFIG);

  useEffect(() => {
    readConfig()
      .then((nextConfig) => {
        savedConfig.current = nextConfig;
        setConfig(nextConfig);
        setKeyBindings(normalizeKeyBindings(nextConfig.keyBindings));
      })
      .catch((err) => {
        console.warn("[KeyBindings] Failed to load config", err);
        setError("Could not load launcher config.");
      });
  }, []);

  const updateRuntimeHotkeys = (bindings: Config["keyBindings"]) => {
    if (!isBTUIRuntime) return;

    const runtimeBindings = buildRuntimeHotkeyBindings(bindings);

    return invoke("set_runtime_hotkeys", { bindings: runtimeBindings });
  };

  const saveConfig = async (nextConfig: Config) => {
    if (!isBTUIRuntime) return;

    const normalizedConfig = {
      ...nextConfig,
      keyBindings: normalizeKeyBindings(nextConfig.keyBindings),
    };

    const previous = savedConfig.current;
    console.info("[KeyBindings] saving bindings", {
      bindings: normalizedConfig.keyBindings,
    });
    const saved = await commitConfigChange(previous, normalizedConfig);
    savedConfig.current = saved;
    console.info("[KeyBindings] config saved; updating runtime hotkeys");
    await updateRuntimeHotkeys(normalizedConfig.keyBindings);
    console.info("[KeyBindings] runtime hotkeys updated");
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
