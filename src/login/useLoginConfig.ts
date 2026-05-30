import { useEffect, useRef, useState } from "react";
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
import { getCurrentWindow } from "@tauri-apps/api/window";
import { LogicalSize } from "@tauri-apps/api/window";
import { Config, KeyBindings, LogFilter } from "../models/config";
import { isTauri } from "../http/http";
import { getApiUrl } from "../config";
import * as path from "@tauri-apps/api/path";
import {
  DEFAULT_KEY_BINDINGS,
  normalizeKeyBindings,
} from "../hotkeys/hotkeyActions";
import { launcherConfigBaseDir, launcherDataBaseDir } from "../storage";

const DEFAULT_CONFIG: Config = {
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
  keyBindings: DEFAULT_KEY_BINDINGS,
};

export interface InitResult {
  dllGood: boolean;
  config: Config;
  hwid: string;
  lastUsername: string;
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
  const saveConfigQueueRef = useRef<Promise<void>>(Promise.resolve());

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
    console.debug(`[Login] checking "${selectedPath}" for game1127.dll`);
    let gameDllExists = false;
    if (selectedPath) {
      const gamePath = await path.join(selectedPath, "game1127.dll");
      console.debug("[Login] selected game path ", gamePath);
      gameDllExists = await exists(gamePath.toString());
      console.debug(`[Login] gamedll exists ${gameDllExists}`);
    }
    return gameDllExists;
  };

  const getClientVersion = async (selectedPath: string) => {
    console.debug(`[Login] Getting client version at "${selectedPath}"`);
    setCVersion("0");
    if (selectedPath) {
      const clientVersion: number = await invoke("get_client_version", {
        gamePath: await path.join(selectedPath),
      });
      console.log("clientVersion", clientVersion);

      const response = await fetch(getApiUrl("minimum-client-version"), {
        method: "GET",
      });
      const data = await response.json();
      console.debug("[Login] data json", JSON.stringify(data));
      const minVersion = data.version;
      setCVersion(clientVersion.toString());
      if (clientVersion < minVersion) {
        console.log(
          "[Login] clientVersion < minVersion",
          clientVersion,
          minVersion,
        );
        setPathError(
          "Please update your client to the latest version, download it on the Blackthorn DAoC website. If may have selected an invalid Blackthorn Client Directory",
        );
        return false;
      }
      return true;
    } else {
      setCVersion("0");
      return false;
    }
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

    if (selectedPath) {
      // Run both checks in parallel
      const [exeExists, versionValid] = await Promise.all([
        getExeExists(selectedPath),
        getClientVersion(selectedPath),
      ]);

      if (!exeExists) {
        setPathError("Please select a valid Blackthorn directory");
        return;
      }

      if (!versionValid) {
        setPathError(
          "Please select a valid Blackthorn directory with the latest client version",
        );
        return;
      }

      const conf = {
        ...config,
        gamePath: await path.join(selectedPath),
      };
      setConfig(conf);
      await saveConfig(conf);
      console.log("Done", selectedPath?.toString());
      setPathError("");
    }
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
        keyBindings: DEFAULT_KEY_BINDINGS,
      });
    }

    // Read and parse config
    const contents = await readTextFile("config.json", {
      baseDir: launcherConfigBaseDir(),
    });
    console.log("[Login] reading config", contents);
    const conf: Config = JSON.parse(contents);
    conf.keyBindings = normalizeKeyBindings(conf.keyBindings);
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
    const gamePath = await path.join(conf.gamePath);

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
    setKeyBindings(normalizeKeyBindings(conf.keyBindings));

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
