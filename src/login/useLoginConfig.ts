import { useEffect, useRef, useState } from "react";
import { getVersion, invoke } from "../runtime";
import { readTextFile, exists } from "../runtime/fs";
import { open } from "../runtime/dialog";
import { getCurrentWindow } from "../runtime";
import {
  Config,
  FIXED_NAMEPLATE_PLAYER_RANGE,
  LogFilter,
} from "../models/config";
import { isTauri, setLauncherBtuiPresentation } from "../http/http";
import * as path from "../runtime/path";
import {
  DEFAULT_FLOATING_UI_APPEARANCE,
  DEFAULT_FLOATING_UI_STAGGER_MS,
  normalizeFloatingUiAppearanceMap,
  writeFloatingUiEnabled,
  writeFloatingUiAppearanceSettings,
  writeFloatingUiPosition,
  writeFloatingUiStaggerMs,
} from "../btui/floating-ui/settings";
import { launcherConfigBaseDir } from "../storage";
import { commitConfigChange, readLauncherConfigFile } from "../launcherConfig";
import { useListen } from "../hooks/useListen";
import { isLinuxLauncher } from "../platform";

function defaultGamePath(): string {
  return "";
}

const DEFAULT_CONFIG: Config = {
  gamePath: defaultGamePath(),
  devOptions: { logLevel: LogFilter.Info, localServer: false },
  loginOptions: { autoLogin: false },
  uiOptions: {
    disableMapPatching: false,
    keepBtuiVisibleOnBlur: false,
    btuiPresentation: { mode: "inGame" },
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
    clipboardPasteEnabled: true,
  },
  keyBindings: {},
};

function isUnsetGamePath(value: string | null | undefined): boolean {
  const normalized = (value ?? "").trim().replace(/\\/g, "/");
  return normalized === "" || normalized === "." || normalized === "./";
}

function shouldUseDefaultGamePath(value: string | null | undefined): boolean {
  return isUnsetGamePath(value);
}

export interface InitResult {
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
  const [configLoaded, setConfigLoaded] = useState(false);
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

  /**
   * Take config.json as it stands now.
   *
   * This window reads the file once, at startup, and lives for the whole
   * session. The in-game settings window writes the same file in the meantime,
   * so anything changed there is invisible here until it is read again — which
   * the settings window asks for when it opens. Keys the file does not carry
   * keep the defaults `initialize` filled in.
   */
  const reloadConfig = async () => {
    if (!isTauri) return;

    try {
      const latest = (await readLauncherConfigFile()) as Config;
      savedConfigRef.current = { ...latest };
      setLauncherBtuiPresentation(
        latest.uiOptions?.btuiPresentation?.mode ?? "inGame",
      );
      setConfig((current) => ({
        ...current,
        ...latest,
        uiOptions: { ...current.uiOptions, ...(latest.uiOptions ?? {}) },
      }));
    } catch (error) {
      console.warn("[Login] Failed to re-read config.json", error);
    }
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
    void saveConfig(nextConfig);
  });

  useListen("btui-presentation-active", (event) => {
    const mode = event.payload?.mode;
    if (mode === "inGame" || mode === "companion")
      setLauncherBtuiPresentation(mode);
  });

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
    setLauncherBtuiPresentation(
      conf.uiOptions.btuiPresentation?.mode ?? "inGame",
    );
    setConfig(conf);
    await saveConfig(conf);
    await getClientVersion(normalizedPath);
    console.log("Done", selectedPath.toString());
    setPathError("");
    return normalizedPath;
  };

  const initialize = async (): Promise<InitResult> => {
    if (!isTauri) {
      setConfigLoaded(true);
      return {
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
          disableMapPatching: false,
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
          clipboardPasteEnabled: true,
        },
        keyBindings: {},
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
    // Launcher-owned hotkeys were retired in favour of native /keyboard.
    conf.keyBindings = {};
    conf.uiOptions = {
      ...conf.uiOptions,
      disableMapPatching: conf.uiOptions?.disableMapPatching ?? false,
      keepBtuiVisibleOnBlur: conf.uiOptions?.keepBtuiVisibleOnBlur ?? false,
      btuiPresentation: conf.uiOptions?.btuiPresentation ?? { mode: "inGame" },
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
      clipboardPasteEnabled: conf.uiOptions?.clipboardPasteEnabled ?? true,
      nameplateDistancePatch: {
        enabled: true,
        playerRange: FIXED_NAMEPLATE_PLAYER_RANGE,
        monsterRange: clampMonsterNameplateRange(
          conf.uiOptions?.nameplateDistancePatch?.monsterRange ?? 1200,
        ),
      },
    };
    // Parallelize client version and HWID lookup. HWID is required for the
    // launcher session; if WMI/PowerShell cannot provide it, initialization
    // must fail visibly instead of allowing an unbound login.
    const [, hwid] = await Promise.all([
      getClientVersion(conf.gamePath),
      invoke<string>("get_hwid", {
        key: "FJgulCunBZyIKCQ6IdzoZXH2yZjhcBMJ",
      }),
    ]);

    console.debug("[Login] HWID: ", hwid);

    if (!conf.devOptions) {
      conf.devOptions = { logLevel: LogFilter.Info, localServer: false };
      conf.loginOptions = { autoLogin: false };
      conf.keyBindings = {};
      conf.uiOptions = {
        disableMapPatching: false,
        keepBtuiVisibleOnBlur: false,
        btuiPresentation: { mode: "inGame" },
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
        clipboardPasteEnabled: true,
      };
      await saveConfig(conf);
    }

    if (migratedGamePath || migrateLinuxLaunchMode) {
      await saveConfig(conf);
    }

    setLauncherBtuiPresentation(
      conf.uiOptions.btuiPresentation?.mode ?? "inGame",
    );
    setConfig(conf);
    writeFloatingUiAppearanceSettings(conf.uiOptions.floatingUiAppearance);
    writeFloatingUiEnabled(conf.uiOptions.floatingUiEnabled ?? false);
    writeFloatingUiStaggerMs(
      conf.uiOptions.floatingUiStaggerMs ?? DEFAULT_FLOATING_UI_STAGGER_MS,
    );
    writeFloatingUiPosition(conf.uiOptions.floatingUiPosition);
    await saveConfig(conf);
    setConfigLoaded(true);

    return { config: conf, hwid, lastUsername };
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
    version,
    versionRef,
    cVersion,
    executablePath,
    executableDirectory,
    pathError,
    setPathError,
    configLoaded,
    saveConfig,
    reloadConfig,
    openSetGamePath,
    initialize,
  };
}
