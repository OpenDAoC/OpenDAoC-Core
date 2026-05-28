import { useEffect, useRef, useState } from "react";
import { LogicalSize, getCurrentWindow } from "@tauri-apps/api/window";
import { getVersion } from "@tauri-apps/api/app";
import {
  readTextFile,
  exists,
  mkdir,
  writeTextFile,
} from "@tauri-apps/plugin-fs";
import { open } from "@tauri-apps/plugin-dialog";
import { fetch } from "@tauri-apps/plugin-http";
import { invoke } from "@tauri-apps/api/core";
import * as path from "@tauri-apps/api/path";
import { isTauri } from "../http/http";
import { Config, LogFilter } from "../models/config";
import { getApiUrl } from "../config";
import { useListen } from "./useListen";
import { useUpdater } from "./useUpdater";
import { LoginState } from "../types/login";
import { launcherConfigBaseDir, launcherDataBaseDir } from "../storage";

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
      keepBtuiVisibleOnBlur: false,
      btuiWindowMode: "companion",
      linuxGameLaunchMode: "manual",
      linuxGameCustomCommand: "",
      houseModelMode: "new",
      nameplateDistancePatch: {
        enabled: true,
        playerRange: 1800,
        monsterRange: 1200,
      },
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
    console.debug('[Login] checking "' + selectedPath + '" for game1127.dll');
    if (!selectedPath) return false;
    const gamePath = await path.join(selectedPath, "game1127.dll");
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
      return false;
    }
    const clientVersion: number = await invoke("get_client_version", {
      gamePath: await path.join(selectedPath),
    });
    console.log("clientVersion", clientVersion);
    const response = await fetch(getApiUrl("minimum-client-version"), {
      method: "GET",
    });
    const data = await response.json();
    console.debug("[Login] data json", JSON.stringify(data));
    setCVersion(clientVersion.toString());
    if (clientVersion < data.version) {
      console.log(
        "[Login] clientVersion < minVersion",
        clientVersion,
        data.version,
      );
      setPathError(
        "Please update your client to the latest version, download it on the Blackthorn DAoC website. If may have selected an invalid Blackthorn Client Directory",
      );
      return false;
    }
    return true;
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
    if (selectedPath && (await !getExeExists(selectedPath))) {
      setPathError("Please select a valid Blackthorn directory");
      return;
    }
    if (selectedPath && (await !getClientVersion(selectedPath))) {
      setPathError(
        "Please select a valid Blackthorn directory with the latest client version",
      );
      return;
    }
    const conf = {
      ...config,
      gamePath: selectedPath ? await path.join(selectedPath) : "",
    };
    setConfig(conf);
    await saveConfig(conf);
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
    if (!(await exists("data", { baseDir: launcherDataBaseDir() }))) {
      await mkdir("data", { baseDir: launcherDataBaseDir() });
    }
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
          keepBtuiVisibleOnBlur: false,
          btuiWindowMode: "companion",
          linuxGameLaunchMode: "manual",
          linuxGameCustomCommand: "",
          houseModelMode: "new",
          nameplateDistancePatch: {
            enabled: true,
            playerRange: 1800,
            monsterRange: 1200,
          },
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
      keepBtuiVisibleOnBlur: conf.uiOptions?.keepBtuiVisibleOnBlur ?? false,
      btuiWindowMode: conf.uiOptions?.btuiWindowMode ?? "companion",
      linuxGameLaunchMode: conf.uiOptions?.linuxGameLaunchMode ?? "manual",
      linuxGameCustomCommand: conf.uiOptions?.linuxGameCustomCommand ?? "",
      houseModelMode: conf.uiOptions?.houseModelMode ?? "new",
      nameplateDistancePatch: {
        enabled: true,
        playerRange: 1800,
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
        keepBtuiVisibleOnBlur: false,
        btuiWindowMode: "companion",
        linuxGameLaunchMode: "manual",
        linuxGameCustomCommand: "",
        houseModelMode: "new",
        nameplateDistancePatch: {
          enabled: true,
          playerRange: 1800,
          monsterRange: 1200,
        },
      };
      await saveConfig(conf);
    }
    setConfig(conf);
    setConfigLoaded(true);
    if (
      false &&
      (!conf.lastPatchVersion || conf.lastPatchVersion !== appVersion)
    ) {
      setState("patching");
    } else if (dllGood) {
      setState("ready to login");
    } else {
      setPathError("Please select a valid Blackthorn directory");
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
