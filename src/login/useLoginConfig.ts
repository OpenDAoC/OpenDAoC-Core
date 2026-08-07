import { useEffect, useRef, useState } from "react";
import { getVersion } from "@tauri-apps/api/app";
import { readTextFile, exists, mkdir } from "@tauri-apps/plugin-fs";
import { open } from "@tauri-apps/plugin-dialog";
import { invoke } from "@tauri-apps/api/core";
import { getCurrentWindow } from "@tauri-apps/api/window";
import { LogicalSize } from "@tauri-apps/api/window";
import {
  Config,
  FIXED_NAMEPLATE_PLAYER_RANGE,
  KeyBindings,
  LogFilter,
} from "../models/config";
import { isTauri } from "../http/http";
import * as path from "@tauri-apps/api/path";
import {
  DEFAULT_FLOATING_UI_APPEARANCE,
  normalizeFloatingUiAppearanceMap,
  writeFloatingUiEnabled,
  writeFloatingUiAppearanceSettings,
} from "../btui/floating-ui/settings";
import {
  DEFAULT_KEY_BINDINGS,
  normalizeKeyBindings,
} from "../hotkeys/hotkeyActions";
import { launcherConfigBaseDir, launcherDataBaseDir } from "../storage";
import { commitConfigChange } from "../launcherConfig";
import { useListen } from "../hooks/useListen";

const DEFAULT_CONFIG: Config = {
  gamePath: "",
  devOptions: { logLevel: LogFilter.Info, localServer: false },
  loginOptions: { autoLogin: false },
  uiOptions: {
    keepBtuiVisibleOnBlur: false,
    btuiWindowMode: "companion",
    linuxGameLaunchMode: "manual",
    linuxGameCustomCommand: "",
    floatingUiEnabled: false,
    floatingUiAppearance: DEFAULT_FLOATING_UI_APPEARANCE,
    nameplateDistancePatch: {
      enabled: true,
      playerRange: FIXED_NAMEPLATE_PLAYER_RANGE,
      monsterRange: 1200,
    },
  },
  keyBindings: DEFAULT_KEY_BINDINGS,
};

function isUnsetGamePath(value: string | null | undefined): boolean {
  const normalized = (value ?? "").trim().replace(/\\/g, "/");
  return normalized === "" || normalized === "." || normalized === "./";
}

export interface InitResult {
  dllGood: boolean;
  config: Config;
  hwid: string;
  lastUsername: string;
}

function clampMonsterNameplateRange(value: number) {
  if (!Number.isFinite(value)) return 1200;
  return Math.min(4000, Math.max(1200, value));
}

export function useLoginConfig() {
  const [config, setConfig] = useState<Config>({ ...DEFAULT_CONFIG });
  const [keyBindings, setKeyBindings] = useState<KeyBindings>({
    ...DEFAULT_KEY_BINDINGS,
  });
  const [version, setVersionState] = useState<string>(isTauri ? "" : "0.9.2");
  // Ref keeps the version current for closures (e.g. httpPost calls) without
  // waiting for a React re-render cycle.
  const versionRef = useRef<string>(isTauri ? "" : "0.9.2");
  const setVersion = (v: string) => {
    versionRef.current = v;
    setVersionState(v);
  };
  const [cVersion, setCVersion] = useState<string>(
    isTauri ? "Error getting client version" : "0.9.2",
  );
  const [executablePath, setExecutablePath] = useState<string>("notfound");
  const executableDirectory = useRef<string>("");
  const [pathError, setPathError] = useState<string>("");
  // The login window lives for the whole session while the BTUI windows write
  // config.json of their own, so a save carries this window's changes over the
  // file as it stands rather than writing its startup copy back wholesale.
  const savedConfigRef = useRef<Config>({ ...DEFAULT_CONFIG });

  useEffect(() => {
    console.debug("Updated State", JSON.stringify(config));
  }, [config]);

  const saveConfig = async (conf: Config) => {
    if (!isTauri) return;
    console.log("Config saved", conf);
    const previous = savedConfigRef.current;
    savedConfigRef.current = conf;
    await commitConfigChange(previous, conf);
  };

  useListen("nameplatedistanceupdate", (event) => {
    const monsterRange = Number(event.payload?.monsterRange);
    const nextConfig = {
      ...config,
      uiOptions: {
        ...config.uiOptions,
        keepBtuiVisibleOnBlur: config.uiOptions?.keepBtuiVisibleOnBlur ?? false,
        btuiWindowMode: config.uiOptions?.btuiWindowMode ?? "companion",
        linuxGameLaunchMode: config.uiOptions?.linuxGameLaunchMode ?? "manual",
        linuxGameCustomCommand: config.uiOptions?.linuxGameCustomCommand ?? "",
        floatingUiAppearance: normalizeFloatingUiAppearanceMap(
          config.uiOptions?.floatingUiAppearance,
        ),
        nameplateDistancePatch: {
          enabled: true,
          playerRange: FIXED_NAMEPLATE_PLAYER_RANGE,
          monsterRange: clampMonsterNameplateRange(monsterRange),
        },
      },
    };
    setConfig(nextConfig);
    setKeyBindings(normalizeKeyBindings(nextConfig.keyBindings));
    void saveConfig(nextConfig);
  });

  const getExeExists = async (selectedPath: string) => {
    console.debug(`[Login] checking "${selectedPath}" for game1127.dll`);
    let gameDllExists = false;
    if (selectedPath) {
      const gamePath = await path.join(selectedPath, "game1127.dll");
      console.debug("[Login] selected game path ", gamePath);
      gameDllExists = await exists(gamePath.toString());
      console.debug(`[Login] game1127.dll exists ${gameDllExists}`);
    }
    return gameDllExists;
  };

  const getClientVersion = async (selectedPath: string) => {
    console.debug(`[Login] Getting client version at "${selectedPath}"`);
    setCVersion("0");
    if (selectedPath) {
      const clientVersion: string = await invoke("get_client_version", {
        gamePath: await path.join(selectedPath),
      });
      console.log("clientVersion", clientVersion);
      setCVersion(clientVersion.toString());
    } else {
      setCVersion("0");
    }
  };

  const openSetGamePath = async (): Promise<string | null> => {
    if (!isTauri) {
      console.log("openSetGamePath called from browser");
      return null;
    }
    console.debug("[Login] open set game path");
    const selectedPath = await open({
      directory: true,
      multiple: false,
      defaultPath: config.gamePath || (await path.join(".")),
    });

    if (!selectedPath) {
      return null;
    }

    const normalizedPath = await path.join(selectedPath);
    const conf = {
      ...config,
      gamePath: normalizedPath,
    };
    setConfig(conf);
    await saveConfig(conf);
    await getClientVersion(normalizedPath);
    console.log("Done", selectedPath.toString());
    setPathError("");
    return normalizedPath;
  };

  const initialize = async (): Promise<InitResult> => {
    if (!isTauri) {
      return {
        dllGood: false,
        config: DEFAULT_CONFIG,
        hwid: "",
        lastUsername: "",
      };
    }

    const lastUsername = localStorage.getItem("last_username") || "";

    // Parallelize: get app version and exe path in parallel
    const [appVersion, executableDirPath] = await Promise.all([
      getVersion(),
      invoke<string>("get_exe_path"),
    ]);

    setVersion(appVersion);
    console.debug("executable", executableDirPath);
    executableDirectory.current = executableDirPath.replace(
      "BlackthornLauncher.exe",
      "",
    );
    setExecutablePath(executableDirPath);

    // Ensure data directory exists
    if (!(await exists(`data`, { baseDir: launcherDataBaseDir() }))) {
      await mkdir(`data`, { baseDir: launcherDataBaseDir() });
    }

    // Check if config exists
    const doesExist = await exists("config.json", {
      baseDir: launcherConfigBaseDir(),
    });
    if (!doesExist) {
      console.info("No config file creating default");
      await saveConfig({
        gamePath: "",
        devOptions: { logLevel: LogFilter.Info, localServer: false },
        loginOptions: { autoLogin: false },
        uiOptions: {
          keepBtuiVisibleOnBlur: false,
          btuiWindowMode: "companion",
          linuxGameLaunchMode: "manual",
          linuxGameCustomCommand: "",
          floatingUiEnabled: false,
          floatingUiAppearance: DEFAULT_FLOATING_UI_APPEARANCE,
          nameplateDistancePatch: {
            enabled: true,
            playerRange: FIXED_NAMEPLATE_PLAYER_RANGE,
            monsterRange: 1200,
          },
        },
        keyBindings: DEFAULT_KEY_BINDINGS,
      });
    }

    // Read and parse config
    const contents = await readTextFile("config.json", {
      baseDir: launcherConfigBaseDir(),
    });
    console.log("[Login] reading config", contents);
    const conf: Config = JSON.parse(contents);
    // The file as it was read, so the normalizing done below is all that the
    // first save writes back.
    savedConfigRef.current = { ...conf };
    const hadUnsetGamePath = isUnsetGamePath(conf.gamePath);
    if (hadUnsetGamePath) {
      conf.gamePath = "";
    }
    conf.keyBindings = normalizeKeyBindings(conf.keyBindings);
    conf.uiOptions = {
      ...conf.uiOptions,
      keepBtuiVisibleOnBlur: conf.uiOptions?.keepBtuiVisibleOnBlur ?? false,
      btuiWindowMode: conf.uiOptions?.btuiWindowMode ?? "companion",
      linuxGameLaunchMode: conf.uiOptions?.linuxGameLaunchMode ?? "manual",
      linuxGameCustomCommand: conf.uiOptions?.linuxGameCustomCommand ?? "",
      floatingUiEnabled: conf.uiOptions?.floatingUiEnabled ?? false,
      floatingUiAppearance: normalizeFloatingUiAppearanceMap(
        conf.uiOptions?.floatingUiAppearance,
      ),
      nameplateDistancePatch: {
        enabled: true,
        playerRange: FIXED_NAMEPLATE_PLAYER_RANGE,
        monsterRange: clampMonsterNameplateRange(
          conf.uiOptions?.nameplateDistancePatch?.monsterRange ?? 1200,
        ),
      },
    };
    const gamePath = conf.gamePath ? await path.join(conf.gamePath) : "";
    // Parallelize: check DLL, get client version, and get HWID in parallel
    const [dllGood, , hwid] = await Promise.all([
      getExeExists(gamePath),
      getClientVersion(conf.gamePath),
      invoke<string>("get_hwid", {
        key: "FJgulCunBZyIKCQ6IdzoZXH2yZjhcBMJ",
      }),
    ]);

    console.debug(`[Login] checked exe path and dllGood is ${dllGood}`);
    console.debug("[Login] HWID: ", hwid);

    if (!conf.devOptions) {
      conf.devOptions = { logLevel: LogFilter.Info, localServer: false };
      conf.loginOptions = { autoLogin: false };
      conf.keyBindings = normalizeKeyBindings(conf.keyBindings);
      conf.uiOptions = {
        keepBtuiVisibleOnBlur: false,
        btuiWindowMode: "companion",
        linuxGameLaunchMode: "manual",
        linuxGameCustomCommand: "",
        floatingUiEnabled: false,
        floatingUiAppearance: DEFAULT_FLOATING_UI_APPEARANCE,
        nameplateDistancePatch: {
          enabled: true,
          playerRange: FIXED_NAMEPLATE_PLAYER_RANGE,
          monsterRange: 1200,
        },
      };
      await saveConfig(conf);
    }

    if (hadUnsetGamePath && conf.gamePath === "") {
      await saveConfig(conf);
    }

    setConfig(conf);
    setKeyBindings(normalizeKeyBindings(conf.keyBindings));
    writeFloatingUiAppearanceSettings(conf.uiOptions.floatingUiAppearance);
    writeFloatingUiEnabled(conf.uiOptions.floatingUiEnabled ?? false);
    await saveConfig(conf);

    return { dllGood, config: conf, hwid, lastUsername };
  };

  // Window resize on mount — disabled: window size is controlled by tauri.conf.json
  // useEffect(() => { ... }, []);

  // Window resize listener + shortcut registration
  useEffect(() => {
    const registerf = async () => {
      console.log("Registering shortcuts");
    };
    registerf();

    const requiredAr = 600 / 800;
    try {
      const unlisten = getCurrentWindow().onResized(
        async ({ payload: size }) => {
          console.log("Window resized", size);
          const requiredHeight = size.width * requiredAr;
          const currentSize = await getCurrentWindow().outerSize();
          console.log("currentSize", currentSize);
          if (currentSize.height !== requiredHeight) {
            // getCurrentWindow().setSize(new LogicalSize(size.width, requiredHeight));
          }
        },
      );
      return () => {
        unlisten.then((a: () => void) => {
          a();
        });
      };
    } catch (err) {}
  }, []);

  return {
    config,
    setConfig,
    keyBindings,
    setKeyBindings,
    version,
    versionRef,
    cVersion,
    executablePath,
    executableDirectory,
    pathError,
    setPathError,
    saveConfig,
    openSetGamePath,
    initialize,
    getExeExists,
  };
}
