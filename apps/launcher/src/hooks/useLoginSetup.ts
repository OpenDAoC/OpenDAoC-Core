import { useEffect, useRef, useState } from "react";
import { getCurrentWindow } from "../runtime";
import { LogicalSize } from "../runtime/geometry";
import { getVersion, invoke } from "../runtime";
import { readTextFile, exists, writeTextFile } from "../runtime/fs";
import { open } from "../runtime/dialog";
import * as path from "../runtime/path";
import { isTauri } from "../http/http";
import {
  Config,
  FIXED_NAMEPLATE_PLAYER_RANGE,
  LogFilter,
} from "../models/config";
import {
  DEFAULT_FLOATING_UI_APPEARANCE,
  DEFAULT_FLOATING_UI_MULTI_LANE,
  DEFAULT_FLOATING_UI_RANDOM_OFFSET,
  DEFAULT_FLOATING_UI_STAGGER_MS,
  normalizeFloatingUiAppearanceMap,
  writeFloatingUiAppearanceSettings,
  writeFloatingUiEnabled,
  writeFloatingUiMultiLane,
  writeFloatingUiRandomOffset,
  writeFloatingUiPosition,
  writeFloatingUiStaggerMs,
} from "../btui/floating-ui/settings";
import { useListen } from "./useListen";
import { useUpdater } from "./useUpdater";
import { LoginState } from "../types/login";
import { launcherConfigBaseDir } from "../storage";

interface UseLoginSetupParams {
  setState: React.Dispatch<React.SetStateAction<LoginState>>;
  setDetails: React.Dispatch<
    React.SetStateAction<{ username: string; password: string }>
  >;
}

export function useLoginSetup({ setState, setDetails }: UseLoginSetupParams) {
  const [config, setConfig] = useState<Config>({
    gamePath: "",
    devOptions: { logLevel: LogFilter.Info, localServer: false },
    loginOptions: { autoLogin: false },
    uiOptions: {
      disableMapPatching: false,
      btuiDisplayMode: { mode: "inGame" },
      linuxGameCustomCommand: "",
      floatingUiAppearance: DEFAULT_FLOATING_UI_APPEARANCE,
      nameplateDistancePatch: {
        enabled: true,
        playerRange: FIXED_NAMEPLATE_PLAYER_RANGE,
        monsterRange: 1200,
      },
      clipboardPasteEnabled: true,
      statsPanelScaleEnabled: true,
    },
    keyBindings: {},
  });
  const [version, setVersion] = useState<string>(
    isTauri ? "Error getting launcher version" : "0.9.2",
  );
  const [cVersion, setCVersion] = useState<string>(
    isTauri ? "Error getting client version" : "0.9.2",
  );
  const [executablePath, setExecutablePath] = useState<string>("notfound");
  const executableDirectory = useRef<string>("");
  const [pathError, setPathError] = useState<string>("");
  const [configLoaded, setConfigLoaded] = useState(false);
  const [patchData] = useState<{
    currentFile: string;
    total: number;
    current: number;
  }>({
    currentFile: "",
    total: 0,
    current: 0,
  });
  const [currentFile] = useState<string>("");
  const saveConfigQueueRef = useRef<Promise<void>>(Promise.resolve());

  const updater = useUpdater({ executableDirectory });

  useEffect(() => {
    console.debug("Updated State", JSON.stringify(config));
  }, [config]);

  const saveConfig = async (conf: Config) => {
    if (!isTauri) return;
    saveConfigQueueRef.current = saveConfigQueueRef.current
      .catch(() => {})
      .then(async () => {
        const txt = JSON.stringify(conf);
        console.log("Config saved", conf);
        await writeTextFile("config.json", txt, {
          baseDir: launcherConfigBaseDir(),
        });
        await invoke("set_config", { val: conf }).catch((error) => {
          console.warn("Failed to update runtime config", error);
        });
      });
    await saveConfigQueueRef.current;
  };

  const getExeExists = async (selectedPath: string) => {
    console.debug('[Login] checking "' + selectedPath + '" for camelot.exe');
    if (!selectedPath) return false;
    const gamePath = await path.join(selectedPath, "camelot.exe");
    console.debug("[Login] selected game path ", gamePath);
    const gameDllExists = await exists(gamePath.toString());
    console.debug("[Login] gamedll exists " + gameDllExists);
    return gameDllExists;
  };

  const getClientVersion = async (selectedPath: string) => {
    console.debug('[Login] Getting client version at "' + selectedPath + '"');
    setCVersion("0");
    if (!selectedPath) {
      setCVersion("0");
      return;
    }
    const clientVersion: string = await invoke("get_client_version", {
      gamePath: await path.join(selectedPath),
    });
    console.log("clientVersion", clientVersion);
    setCVersion(clientVersion.toString());
  };

  const openSetGamePath = async () => {
    if (!isTauri) {
      console.log("openSetGamePath called from browser");
      return;
    }
    console.debug("[Login] open set game path");
    const selectedPath = await open({
      directory: true,
      multiple: false,
      defaultPath: config.gamePath || (await path.join(".")),
    });
    if (!selectedPath) {
      return;
    }
    const normalizedPath = await path.join(selectedPath);
    const conf = {
      ...config,
      gamePath: normalizedPath,
    };
    setConfig(conf);
    await saveConfig(conf);
    await getClientVersion(normalizedPath);
    console.log("Done", selectedPath?.toString());
    setPathError("");
  };

  const resizeWindow = async () => {
    try {
      const container = document.getElementById("mainBTUI");
      if (!container) {
        console.error("autosize: Container not loaded yet?");
        return;
      }
      let textScale = window.devicePixelRatio;
      const scaleFactor = await (await getCurrentWindow()).scaleFactor();
      textScale = textScale / scaleFactor;
      const width = 800;
      const offsetWidth = width * textScale;
      const offsetHeight = container.clientHeight * textScale;
      console.log("rect", { offsetWidth, offsetHeight });
      getCurrentWindow().setSize(new LogicalSize(offsetWidth, offsetHeight));
    } catch (err) {}
  };

  const doStuff = async () => {
    if (!isTauri) return;
    const last_username = localStorage.getItem("last_username") || "";
    setDetails({ username: last_username, password: "" });
    const appVersion = await getVersion();
    setVersion(appVersion);
    const executableDirPath: string = await invoke("get_exe_path");
    console.debug("executable", executableDirPath);
    executableDirectory.current = executableDirPath.replace(
      "BlackthornLauncher.exe",
      "",
    );
    const doesExist = await exists("config.json", {
      baseDir: launcherConfigBaseDir(),
    });
    if (!doesExist) {
      console.info("No config file creating default");
      await saveConfig({
        gamePath: await path.normalize("."),
        devOptions: { logLevel: LogFilter.Info, localServer: false },
        loginOptions: { autoLogin: false },
        uiOptions: {
          disableMapPatching: false,
          btuiDisplayMode: { mode: "inGame" },
          linuxGameCustomCommand: "",
          floatingUiAppearance: DEFAULT_FLOATING_UI_APPEARANCE,
          nameplateDistancePatch: {
            enabled: true,
            playerRange: FIXED_NAMEPLATE_PLAYER_RANGE,
            monsterRange: 1200,
          },
          clipboardPasteEnabled: true,
          statsPanelScaleEnabled: true,
        },
        keyBindings: {},
      });
    }
    setExecutablePath(executableDirPath);
    const contents = await readTextFile("config.json", {
      baseDir: launcherConfigBaseDir(),
    });
    console.log("[Login] reading config", contents);
    const conf: Config = JSON.parse(contents);
    conf.uiOptions = {
      ...conf.uiOptions,
      disableMapPatching: conf.uiOptions?.disableMapPatching ?? false,
      btuiDisplayMode: conf.uiOptions?.btuiDisplayMode ?? { mode: "inGame" },
      linuxGameCustomCommand: conf.uiOptions?.linuxGameCustomCommand ?? "",
      floatingUiAppearance: normalizeFloatingUiAppearanceMap(
        conf.uiOptions?.floatingUiAppearance,
      ),
      clipboardPasteEnabled: conf.uiOptions?.clipboardPasteEnabled ?? true,
      statsPanelScaleEnabled: conf.uiOptions?.statsPanelScaleEnabled ?? true,
      nameplateDistancePatch: {
        enabled: true,
        playerRange: FIXED_NAMEPLATE_PLAYER_RANGE,
        monsterRange: Math.min(
          4000,
          Math.max(
            1200,
            conf.uiOptions?.nameplateDistancePatch?.monsterRange ?? 1200,
          ),
        ),
      },
    };
    const dllGood = await getExeExists(await path.join(conf.gamePath));
    await getClientVersion(conf.gamePath);
    console.debug("[Login] checked exe path and dllGood is " + dllGood);
    const hwinfo: string = await invoke("get_hwid", {
      key: "FJgulCunBZyIKCQ6IdzoZXH2yZjhcBMJ",
    });
    console.debug("[Login] HWID: ", hwinfo);
    if (!conf.devOptions) {
      conf.devOptions = { logLevel: LogFilter.Info, localServer: false };
      conf.loginOptions = { autoLogin: false };
      conf.keyBindings = {};
      conf.uiOptions = {
        btuiDisplayMode: { mode: "inGame" },
        linuxGameCustomCommand: "",
        floatingUiAppearance: DEFAULT_FLOATING_UI_APPEARANCE,
        nameplateDistancePatch: {
          enabled: true,
          playerRange: FIXED_NAMEPLATE_PLAYER_RANGE,
          monsterRange: 1200,
        },
        clipboardPasteEnabled: true,
        statsPanelScaleEnabled: true,
      };
      await saveConfig(conf);
    }
    setConfig(conf);
    writeFloatingUiAppearanceSettings(conf.uiOptions.floatingUiAppearance);
    writeFloatingUiEnabled(conf.uiOptions.floatingUiEnabled ?? false);
    writeFloatingUiStaggerMs(
      conf.uiOptions.floatingUiStaggerMs ?? DEFAULT_FLOATING_UI_STAGGER_MS,
    );
    writeFloatingUiMultiLane(
      conf.uiOptions.floatingUiMultiLane ?? DEFAULT_FLOATING_UI_MULTI_LANE,
    );
    writeFloatingUiRandomOffset(
      conf.uiOptions.floatingUiRandomOffset ??
        DEFAULT_FLOATING_UI_RANDOM_OFFSET,
    );
    writeFloatingUiPosition(conf.uiOptions.floatingUiPosition);
    setConfigLoaded(true);
    if (
      false &&
      (!conf.lastPatchVersion || conf.lastPatchVersion !== appVersion)
    ) {
      setState("patching");
    } else {
      setState("ready to login");
    }
  };

  useListen("clientstateupdate", (wspayload: any) => {
    console.log("Client state update:", wspayload);
    if (wspayload.payload === 5 || wspayload.payload === 6) {
      setState("ready to login");
    }
  });

  useEffect(() => {
    doStuff();
    updater.checkForUpdates();
  }, []);

  useEffect(() => {
    const timer = setTimeout(() => resizeWindow(), 1);
    return () => clearTimeout(timer);
  }, []);

  useEffect(() => {
    const requiredAr = 600 / 800;
    try {
      const unlisten = getCurrentWindow().onResized(
        async ({ payload: size }) => {
          console.log("Window resized", size);
          const requiredHeight = size.width * requiredAr;
          const currentSize = await getCurrentWindow().outerSize();
          console.log("currentSize", currentSize);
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
    cVersion,
    executablePath,
    pathError,
    configLoaded,
    checkForLauncherUpdatesMessage: updater.checkForLauncherUpdatesMessage,
    checkForUpdates: updater.checkForUpdates,
    updateProgress: updater.updateProgress,
    patchData,
    currentFile,
    openSetGamePath,
    saveConfig,
  };
}
