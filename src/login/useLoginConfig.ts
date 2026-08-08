import { useEffect, useRef, useState } from "react";
import { getVersion, invoke } from "../runtime";
import { readTextFile, exists, mkdir } from "../runtime/fs";
import { open } from "../runtime/dialog";
import { getCurrentWindow } from "../runtime";
import {
  Config,
  FIXED_NAMEPLATE_PLAYER_RANGE,
  KeyBindings,
  LogFilter,
} from "../models/config";
import { isTauri } from "../http/http";
import * as path from "../runtime/path";
import {
  DEFAULT_FLOATING_UI_APPEARANCE,
  DEFAULT_FLOATING_UI_STAGGER_MS,
  normalizeFloatingUiAppearanceMap,
  writeFloatingUiEnabled,
  writeFloatingUiAppearanceSettings,
  writeFloatingUiStaggerMs,
} from "../btui/floating-ui/settings";
import {
  DEFAULT_KEY_BINDINGS,
  normalizeKeyBindings,
} from "../hotkeys/hotkeyActions";
import { launcherConfigBaseDir, launcherDataBaseDir } from "../storage";
import { commitConfigChange } from "../launcherConfig";
import { useListen } from "../hooks/useListen";
import { isLinuxLauncher } from "../platform";

const WINDOWS_DEFAULT_GAME_PATH = "C:\\Blackthorn";

function defaultGamePath(): string {
  return isLinuxLauncher() ? "" : WINDOWS_DEFAULT_GAME_PATH;
}

const DEFAULT_CONFIG: Config = {
  gamePath: defaultGamePath(),
  devOptions: { logLevel: LogFilter.Info, localServer: false },
  loginOptions: { autoLogin: false },
  uiOptions: {
    keepBtuiVisibleOnBlur: false,
    btuiWindowMode: "companion",
    linuxGameLaunchMode: "auto",
    linuxGameLaunchModeConfigured: true,
    linuxGameCustomCommand: "",
    linuxWineExecutable: "",
    linuxWinePrefix: "",
    linuxWinePrefixPrompted: false,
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

function shouldUseDefaultGamePath(value: string | null | undefined): boolean {
  return isUnsetGamePath(value);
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
        linuxGameLaunchMode: config.uiOptions?.linuxGameLaunchMode ?? "auto",
        linuxGameCustomCommand: config.uiOptions?.linuxGameCustomCommand ?? "",
        linuxWineExecutable: config.uiOptions?.linuxWineExecutable ?? "",
        linuxWinePrefix: config.uiOptions?.linuxWinePrefix ?? "",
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
    console.debug(`[Login] checking "${selectedPath}" for camelot.exe`);
    let gameDllExists = false;
    if (selectedPath) {
      const gamePath = await path.join(selectedPath, "camelot.exe");
      console.debug("[Login] selected game path ", gamePath);
      gameDllExists = await exists(gamePath.toString());
      console.debug(`[Login] camelot.exe exists ${gameDllExists}`);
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
        gamePath: defaultGamePath(),
        devOptions: { logLevel: LogFilter.Info, localServer: false },
        loginOptions: { autoLogin: false },
        uiOptions: {
          keepBtuiVisibleOnBlur: false,
          btuiWindowMode: "companion",
          linuxGameLaunchMode: "auto",
          linuxGameLaunchModeConfigured: true,
          linuxGameCustomCommand: "",
          linuxWineExecutable: "",
          linuxWinePrefix: "",
          linuxWinePrefixPrompted: false,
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
    // Keep the raw file snapshot so later saves only apply this window's
    // changes over settings written by other launcher windows.
    savedConfigRef.current = { ...conf };
    const migrateLinuxLaunchMode =
      isLinuxLauncher() &&
      conf.uiOptions?.linuxGameLaunchModeConfigured !== true;
    const migratedGamePath = shouldUseDefaultGamePath(conf.gamePath);
    if (migratedGamePath) {
      conf.gamePath = defaultGamePath();
    }
    conf.keyBindings = normalizeKeyBindings(conf.keyBindings);
    conf.uiOptions = {
      ...conf.uiOptions,
      keepBtuiVisibleOnBlur: conf.uiOptions?.keepBtuiVisibleOnBlur ?? false,
      btuiWindowMode: conf.uiOptions?.btuiWindowMode ?? "companion",
      linuxGameLaunchMode: migrateLinuxLaunchMode
        ? "auto"
        : (conf.uiOptions?.linuxGameLaunchMode ?? "auto"),
      linuxGameLaunchModeConfigured: true,
      linuxGameCustomCommand: conf.uiOptions?.linuxGameCustomCommand ?? "",
      linuxWineExecutable: conf.uiOptions?.linuxWineExecutable ?? "",
      linuxWinePrefix: conf.uiOptions?.linuxWinePrefix ?? "",
      linuxWinePrefixPrompted:
        conf.uiOptions?.linuxWinePrefixPrompted ??
        Boolean(conf.uiOptions?.linuxWinePrefix?.trim()),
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
        linuxGameLaunchMode: "auto",
        linuxGameLaunchModeConfigured: true,
        linuxGameCustomCommand: "",
        linuxWineExecutable: "",
        linuxWinePrefix: "",
        linuxWinePrefixPrompted: false,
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

    if (migratedGamePath || migrateLinuxLaunchMode) {
      await saveConfig(conf);
    }

    setConfig(conf);
    setKeyBindings(normalizeKeyBindings(conf.keyBindings));
    writeFloatingUiAppearanceSettings(conf.uiOptions.floatingUiAppearance);
    writeFloatingUiEnabled(conf.uiOptions.floatingUiEnabled ?? false);
    writeFloatingUiStaggerMs(
      conf.uiOptions.floatingUiStaggerMs ?? DEFAULT_FLOATING_UI_STAGGER_MS,
    );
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
