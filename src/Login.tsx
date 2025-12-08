import { useEffect, useRef, useState } from "react";
import "./Login.css";
import { LogicalSize } from "@tauri-apps/api/window";

import DAoCButton from "./btui/components/DAoCButton";
import { useClientStore } from "./store/clientStore";
import { CONFIG } from "./config";
import { getVersion } from "@tauri-apps/api/app";
import { readTextFile, exists, mkdir, BaseDirectory, writeTextFile } from "@tauri-apps/plugin-fs";
import { download } from "@tauri-apps/plugin-upload";

import { message, open } from "@tauri-apps/plugin-dialog";
import { open as openShell } from "@tauri-apps/plugin-shell";
import { fetch } from "@tauri-apps/plugin-http";
import { invoke } from "@tauri-apps/api/core";
import { useListen } from "./hooks/useListen";
import { getCurrentWindow } from "@tauri-apps/api/window";
import { ask } from "@tauri-apps/plugin-dialog";
import { websocketService } from "./services/websocketService";
import { Config, KeyBindings, LogFilter } from "./models/config";
import { platform } from "@tauri-apps/plugin-os";

import * as path from "@tauri-apps/api/path";
import { httpGet, httpPost, isInExecutable, isTauri } from "./http/http";
import { trace, debug, info, warn } from "@tauri-apps/plugin-log";
import { error as err } from "@tauri-apps/plugin-log";

import { getDevMode, setAuthToken } from "./util";
import WebHamburgerMenuOptions from "./btui/components/WebHamburgerMenuOptions";
import { useNavigate } from "react-router-dom";
import { usePlayerInfo } from "./btui/components/PlayerInfoProvider";

const isdev = true;

async function forwardConsole(
    fnName: "log" | "debug" | "info" | "warn" | "error",
    logger: (message: string, ...args: any) => Promise<void>,
) {
    const original = console[fnName];
    console[fnName] = (message, ...args) => {
        if (message) {
            original(message, ...args);
        } else {
            original(...args);
        }
        if (isInExecutable()) {
            logger(`${message} ${args.join("\n")}`);
        }
    };
}

type LoginState =
    | ""
    | "missing game"
    | "logged in"
    | "ready to login"
    | "patching"
    | "settings"
    | "patchingold"
    | "keybindings";

function Login() {
    if (isInExecutable()) {
        forwardConsole("log", trace);
        forwardConsole("debug", debug);
        forwardConsole("info", info);
        forwardConsole("warn", warn);
        forwardConsole("error", err);
    }

    const [details, setDetails] = useState<{
        username: string;
        password: string;
    }>({
        username: "",
        password: "",
    });

    const [config, setConfig] = useState<Config>({
        gamePath: "",
        devOptions: {
            logLevel: LogFilter.Info,
            localServer: false,
        },
        loginOptions: {
            autoLogin: false,
        },
        keyBindings: {
            craft: "C",
            map: "M",
            journal: "J",
        },
    });

    const [keyBindings, setKeyBindings] = useState<KeyBindings>({
        craft: "C",
        map: "M",
        journal: "J",
    });

    useEffect(() => {
        // this hook will get called every time myArr has changed
        // perform some action every time myArr is updated
        console.debug("Updated State", JSON.stringify(config));
    }, [config]);

    const [captureKeyFor, setCaptureKeyFor] = useState<string | null>(null);

    const [version, setVersion] = useState<string>("Error getting launcher version");
    const [cVersion, setCVersion] = useState<string>("Error getting client version");
    const [executablePath, setExecutablePath] = useState<string>("notfound");
    const executableDirectory = useRef<string>("");
    const [, setDebug] = useState<string>("Nothing");
    const [checkForLauncherUpdatesMessage, setCheckForLauncherUpdatesMessage] = useState<string>(
        "Check for launcher updates",
    );

    const navigate = useNavigate();
    async function doStuff() {
        if (!isTauri) return;
        const last_username = localStorage.getItem("last_username") || "";
        const dets = {
            username: last_username,
            password: "",
        };
        setDetails((d) => {
            d = dets;
            return d;
        });
        const appVersion = await getVersion();

        setVersion((ver) => {
            ver = appVersion;
            return ver;
        });
        if (!(await exists(`data`, { baseDir: BaseDirectory.Resource }))) {
            await mkdir(`data`, { baseDir: BaseDirectory.Resource });
        }

        const executableDirPath: string = await invoke("get_exe_path");
        console.debug("executable", executableDirPath);
        executableDirectory.current = executableDirPath.replace("BlackthornLauncher.exe", "");

        /*
            await invoke('dotnet_request', {
              request: JSON.stringify({ controller: 'home', action: 'updateExePath', data: executableDirPath.replace("\BlackthornLauncher.exe", "") })
            })
            await invoke('dotnet_request', {
              request: JSON.stringify({ controller: 'home', action: 'startPatcher', data: appVersion })
            })*/

        const doesExist = await exists("config.json", {
            baseDir: BaseDirectory.Resource,
        });
        if (!doesExist) {
            console.info("No config file creating default");
            await saveConfig({
                gamePath: await path.normalize("."),
                devOptions: {
                    logLevel: LogFilter.Info,
                    localServer: false,
                },
                loginOptions: {
                    autoLogin: false,
                },
                keyBindings: {
                    craft: "C",
                    map: "M",
                    journal: "J",
                },
            });
        }

        setExecutablePath((exePathNew) => {
            exePathNew = executableDirPath;
            return exePathNew;
        });
        const contents = await readTextFile("config.json", {
            baseDir: BaseDirectory.Resource,
        });
        console.log("[Login] reading config", contents);
        const conf: Config = JSON.parse(contents);
        const dllGood = await getExeExists(await path.join(conf.gamePath));
        await getClientVersion(conf.gamePath);
        console.debug(`[Login] checked exe path and dllGood is ${dllGood}`);
        const hwinfo: string = await invoke("get_hwid", {
            key: "FJgulCunBZyIKCQ6IdzoZXH2yZjhcBMJ",
        });

        console.debug("[Login] HWID: ", hwinfo);
        setHWID((hwid_new) => {
            hwid_new = hwinfo;
            return hwid_new;
        });
        if (!conf.devOptions) {
            conf.devOptions = {
                logLevel: LogFilter.Info,
                localServer: false,
            };
            conf.loginOptions = {
                autoLogin: false,
            };
            conf.keyBindings = {
                craft: "C",
                map: "M",
                journal: "J",
            };
            await saveConfig(conf);
        }

        setConfig((cnf) => {
            cnf = conf;
            return cnf;
        });
        // Load key bindings from config or use defaults
        if (conf.keyBindings) {
            setKeyBindings((k) => {
                k = conf.keyBindings;
                return k;
            });
        }

        if (false && (!conf.lastPatchVersion || conf.lastPatchVersion !== appVersion)) {
            //alert(`${conf.lastPatchVersion} !== ${appVersion}`);
            setState((state) => {
                state = "patching";
                return state;
            });
        } else if (dllGood) {
            setState((state) => {
                state = "ready to login";
                return state;
            });
            //setState("patching")
        } else {
            setPathError((pathErr) => {
                pathErr = "Please select a valid Blackthorn directory";
                return pathErr;
            });
        }
    }

    useEffect(() => {
        doStuff();
        checkForUpdates();
    }, []);

    const [state, setState] = useState<LoginState>("settings");

    const [hwid, setHWID] = useState<string>("");

    const [error, setError] = useState<string>("");
    const setUsername = (username: string) => {
        setDetails({
            ...details,
            username,
        });
        config.devOptions.localServer = username.includes("_dev");
        saveConfig(config);
        setConfig(config);
    };

    const setPassword = (password: string) => {
        setDetails({
            ...details,
            password,
        });
    };

    const checkForUpdates = async () => {
        if (!isTauri) return;
        try {
            const response = await fetch("https://blackthorn-daoc.com/api/patcher");
            const data = await response.json();
            console.debug(`[Updater] got data: ${JSON.stringify(data)}`);
            const appVersion = await getVersion();
            const currentVersions = appVersion.split(".");
            console.debug(`Current Version: ${currentVersions.join(".")}`);
            if (currentVersions[2].includes("-")) {
                console.debug("[Updater] got debug build");
                currentVersions[2] = currentVersions[2].split("-")[0];
            }
            const newVersions = data.newVersion.split(".");
            const currentPlatform = platform();
            console.debug(
                `[Updater] Current platform detected: ${currentPlatform} new version is ${data.newVersion}`,
            );
            let onUserClick = true;
            const majorCurr = parseInt(currentVersions[1]);
            const minorCurr = parseInt(currentVersions[2]);
            const majorNew = parseInt(newVersions[1]);
            const minorNew = parseInt(newVersions[2]);
            if (majorCurr >= majorNew && minorCurr >= minorNew) {
                console.log("No update available");
                setCheckForLauncherUpdatesMessage((m) => {
                    m = "Your launcher is up to date";
                    return m;
                });
                return;
            } else if (majorCurr < majorNew || minorCurr < minorNew) {
                const yes = await ask(
                    `Update to ${data.version} is available!\n\nRelease notes: ${data.patchNotes}`,
                    {
                        title: "Update Available",
                        kind: "info",
                        okLabel: "Update",
                        cancelLabel: "Cancel",
                    },
                );
                if (yes) {
                    //await fetch(data.platforms[`${currentPlatform}-x86_64`].url);
                    await download(
                        data.platforms[`${currentPlatform}`].url,
                        currentPlatform === "windows"
                            ? ".\\BlackthornLauncherNew.exe"
                            : "./BlackthornLauncherNew",
                        ({ progress, total }) =>
                            console.debug(`Downloaded ${progress} of ${total} bytes`), // a callback that will be called with the download progress
                    );
                    // Restart the app after the update is installed by calling the Tauri command that handles restart for your app
                    // It is good practice to shut down any background processes gracefully before restarting
                    // As an alternative, you could ask the user to restart the app manually
                    await invoke("run_updater");
                }
            } else if (onUserClick) {
                await message("You are on the latest version. Stay awesome!", {
                    title: "No Update Available",
                    kind: "info",
                    okLabel: "OK",
                });
            }
        } catch (ex) {
            console.error(ex);
        }
    };

    const resizeWindow = async () => {
        try {
            const container = document.getElementById("mainBTUI");
            if (!container) {
                console.error(`autosize: Container not loaded yet?`);
                return;
            }
            let textScale = window.devicePixelRatio;
            const scaleFactor = await (await getCurrentWindow()).scaleFactor();
            textScale = textScale / scaleFactor;
            const width = 800;

            var offsetWidth = 0 + width * textScale;
            var offsetHeight = 0 + container.clientHeight * textScale;
            console.log("rect", {
                offsetWidth,
                offsetHeight,
            });
            /*console.log("autosize: eChanging window size to " + offsetWidth + " (" + width + ")", {
        clientWidth: container.clientWidth,
        realOffsetWidth: container.offsetWidth,
        offsetWidth,
        offsetHeight, 
        textScale,
        screen: window.screen,
        scaleFactor: await (await getCurrentWindow()).scaleFactor()
      });*/
            getCurrentWindow().setSize(new LogicalSize(offsetWidth, offsetHeight));
            //  getCurrentWindow().setSize(new LogicalSize(offsetWidth, offsetHeight));
        } catch (err) {}
    };

    function delay(ms: number) {
        return new Promise((resolve) => setTimeout(resolve, ms));
    }

    useEffect(() => {
        async function dstuff() {
            await delay(1);
            resizeWindow();
        }
        dstuff();
    }, []);

    const [currentFile] = useState<string>("");
    const [updateProgress, setUpdateProgress] = useState<{
        patching: boolean;
        percent: number;
    }>({
        patching: false,
        percent: 0,
    });

    const calledUpdater = useRef<boolean>(false);
    const handleDownloadProgressUpdate = async (wspayload: any) => {
        console.log("Download progress", wspayload);
        const percent = Number(wspayload.payload);
        setUpdateProgress({
            patching: true,
            percent: percent,
        });
        if (percent >= 1000) {
            console.log(
                "Running patcher",
                `${executableDirectory.current}\BlackthornLauncherUpdater.exe`,
            );
            if (calledUpdater.current) return;
            calledUpdater.current = true;
            await invoke("run_command_async", {
                command: `BlackthornLauncherUpdater.exe`,
                args: [],
            });
            console.log("ran updater"); // D:\Projects\tauri\bt-launcher\src-tauri\target\debug\BlackthornLauncherUpdater.exe

            getCurrentWindow().close();
        }
    };
    useListen("update-progress", handleDownloadProgressUpdate);
    // useListen("keyboardinput", (wspayload: any) => {
    //     console.log("keyboardinput", wspayload);
    // });

    useListen("tauri://update-status", (wspayload: any) => {
        console.log("update-status", wspayload);
        console.log(" ");
        console.log(" ");
        console.log(" ");
        console.log(" ");
    });

    // Listen for client state updates from websocket
    useListen("clientstateupdate", (wspayload: any) => {
        console.log("Client state update:", wspayload);
        if (wspayload.payload === 5 || wspayload.payload === 6) {
            setState("ready to login");
        }
    });

    // Key capture functionality
    useEffect(() => {
        const handleKeyDown = (e: KeyboardEvent) => {
            if (captureKeyFor) {
                e.preventDefault();

                // Allow escape to cancel capture
                if (e.key === "Escape") {
                    setCaptureKeyFor(null);
                    return;
                }

                // Filter out invalid keys
                const invalidKeys = [
                    "Shift",
                    "Control",
                    "Alt",
                    "Meta",
                    "Tab",
                    "Enter",
                    "Backspace",
                    "Delete",
                ];
                if (invalidKeys.includes(e.key)) {
                    return;
                }

                const key = e.key.toUpperCase();

                // Check for conflicts
                const existingBinding = Object.entries(keyBindings).find(
                    ([bindingKey, bindingValue]) =>
                        bindingKey !== captureKeyFor && bindingValue === key,
                );

                if (existingBinding) {
                    // Show conflict warning but allow override
                    setError(
                        `Key '${key}' is already bound to ${existingBinding[0]}. Press again to override.`,
                    );
                    setTimeout(() => setError(""), 3000);
                    return;
                }

                const newBindings = {
                    ...keyBindings,
                    [captureKeyFor]: key,
                };

                setKeyBindings(newBindings);
                setCaptureKeyFor(null);
                setError(""); // Clear any previous errors

                // Save to config
                const newConfig = {
                    ...config,
                    keyBindings: newBindings,
                };
                setConfig(newConfig);
                saveConfig(newConfig);
            }
        };

        if (captureKeyFor) {
            window.addEventListener("keydown", handleKeyDown);
            return () => window.removeEventListener("keydown", handleKeyDown);
        }
    }, [captureKeyFor, keyBindings, config]);

    const startKeyCapture = (bindingName: string) => {
        setCaptureKeyFor(bindingName);
        setError(""); // Clear any previous errors
    };

    const resetKeyBindings = () => {
        const defaultBindings = {
            craft: "C",
            map: "M",
            journal: "J",
        };
        setKeyBindings(defaultBindings);
        const newConfig = {
            ...config,
            keyBindings: defaultBindings,
        };
        setConfig(newConfig);
        saveConfig(newConfig);
    };

    const handleKeyDown = (e: React.KeyboardEvent) => {
        if (e.key === "Enter") {
            login();
        }
    };
    /*
  const getKeyBindingIcon = (bindingName: string) => {
    const icons = {
      craft: "🔨",
      map: "🗺️",
      journal: "📖"
    };
    return icons[bindingName as keyof typeof icons] || "⚙️";
  };*/

    const getKeyBindingDescription = (bindingName: string) => {
        const descriptions = {
            craft: "Open crafting interface",
            map: "Toggle map view",
            journal: "Open quest journal",
        };
        return descriptions[bindingName as keyof typeof descriptions] || "";
    };

    const getMemEdits = async () => {
        const response = await httpGet(`char-select-mempatches`);

        console.log("getMemEdits", response);
        let data = response;
        return {
            //problem is one of ,"0x1B3102","0x1B30CD"
            charSelectCombos: data.charSelectCombos,
            classButtons: data.classButtons,
        };
    };
    const { setToken } = useClientStore();

    const { refetch } = usePlayerInfo();
    const login = async (skipOpenGame: boolean = false) => {
        setError("");

        if (details.username?.includes("@")) {
            setError("Enter username and password. No @ symbols allowed.");
            return;
        }
        if (details.username?.includes(" ")) {
            setError("Enter username and password. No spaces allowed");
            return;
        }
        // Only allow a-z, 0-9, !, and ? in username and password
        /*
        const allowedPattern = /^[a-z0-9!?]+$/i;
        if (!allowedPattern.test(details.username) || !allowedPattern.test(details.password)) {
            setError(
                "Only letters (a-z), numbers (0-9), ! and ? are allowed in username and password.",
            );
            return;
        }*/

        if (!details.username || !details.password) {
            setError("Enter username and password");
            return;
        }
        localStorage.setItem("last_username", details.username);

        let lastMsg = "";
        try {
            lastMsg = "Logging into server";
            const response = await fetch(
                `http://${getDevMode() ? CONFIG.DEV_SERVER_API_URL : CONFIG.SERVER_API_URL}:5000/login`,
                {
                    method: "POST",
                    body: JSON.stringify({
                        username: details.username.replace("_dev", ""),
                        password: details.password,
                        version,

                        //   creatingCharacter: true
                    }),
                },
            );

            console.log("response", response);
            let data = await response.json();
            /*
            let response = await fetch(`http://${config?.devMode ? CONFIG.DEV_SERVER_IP : CONFIG.SERVER_IP}:5000/login`, {
              method: "POST",
              body: JSON.stringify(details),
              headers: { "Content-type": "application/json; charset=UTF-8" },
            });*/
            // const data = await response.json();
            console.log("data", data);
            if (data.error) {
                setError(data.error);
            } else {
                const token = data.token;
                setToken(token);
                console.debug(`got token ${token}`);
                lastMsg = "Setting token";
                // await invoke("set_token", { val: token });
                await setAuthToken(token);
                await refetch();
                lastMsg = "Got token";
                if (true) {
                    lastMsg = "Connecting to websocket";
                    try {
                        await websocketService.connect(token);
                        lastMsg = "connected to websocket";
                    } catch (error) {
                        console.error("Failed to connect to websocket:", error);
                        setError(
                            "Failed to connect to game server. Run the launcher as administrator.",
                        );
                        return;
                    }

                    //  var command = "connect.exe " + Constants.GameDLL + " " + Settings.Default.serverIP + " " + Settings.Default.internUser + " " + Settings.Default.internPass;

                    setState("logged in");
                    if (isTauri) {
                        lastMsg = "opening daoc";
                        let gamePath = await path.join(config.gamePath, "game1127.dll");
                        let serverIp = CONFIG.SERVER_GAME_IP;
                        try {
                            if (!skipOpenGame) {
                                const memEdits = await getMemEdits();
                                console.debug("memEdits", memEdits);
                                let args = [
                                    gamePath,
                                    serverIp,
                                    details.username.replace("_dev", ""),
                                    data.otp ? data.otp.toString() : details.password,
                                ];
                                if (data.createdCharacter) {
                                    //args.push("Bab");
                                    args.push(data.createdCharacter);
                                    args.push(data.createdCharacterRealm.toString());
                                }
                                //console.debug("args", args);
                                const ddd = await invoke("run_command", {
                                    command: `connect.exe`,
                                    args,
                                    charSelectCombos: memEdits.charSelectCombos,
                                    classButtons: memEdits.classButtons,
                                });
                                console.log("ddd", ddd);
                                setState("ready to login");
                            }
                        } catch (e) {
                            setDebug(`Can't run command ${e}`);

                            console.error("Can't run command", e);
                        }
                    } else {
                        const params = new URLSearchParams(window.location.search);
                        const redirectUrl = params.get("redirect");
                        if (redirectUrl) {
                            navigate(redirectUrl);
                        }
                    }
                    /*
          setTimeout(() => {
            setDebug(`Ready to login`);
            setState("ready to login");
          }, 10000);*/
                }
            }
        } catch (e: any) {
            setError("The gameserver is currently closed for connections ");
            console.error("ghmm login issue" + lastMsg, e);
        }
    };
    const minimize = () => {
        getCurrentWindow().minimize();
    };
    const close = () => {
        getCurrentWindow().close();
    };
    const onContextMenu = async (e: any) => {
        if (isdev) return;
        e.preventDefault();
    };

    const [patchData] = useState<{
        currentFile: string;
        total: number;
        current: number;
    }>({
        currentFile: "",
        total: 0,
        current: 0,
    });

    useEffect(() => {
        console.log("Switched to", state);
        switch (state) {
            case "patching":
                console.log("Trypatch");
                //tryPatch();
                break;
        }
    }, [state]);

    /*
  const tryPatch = async () => {
    if (!config.gamePath) {
      console.log("No path change to settings");
      setState("settings");
      return;
    }

    await invoke("write_text_file", { gamePath: config.gamePath, filePath: "D:\\games\\test.txt", content: "test" });
    const conf = {
      ...config,
      lastPatchVersion: version
    };
    setConfig(conf);
    saveConfig(conf);

    setTimeout(() => {
      setState("ready to login");
    }, 1000);
  };*/

    const getExeExists = async (selectedPath: string) => {
        console.debug(`[Login] checking "${selectedPath}" for game1127.dll`);
        let gameDllExists = false;
        let gamePath = "";
        if (selectedPath) {
            gamePath = await path.join(selectedPath, "game1127.dll");
            console.debug("[Login] selected game path ", gamePath);
            gameDllExists = await exists(gamePath.toString());
            console.debug(`[Login] gamedll exists ${gameDllExists}`);
        }
        return gameDllExists;
    };

    const getClientVersion = async (selectedPath: string) => {
        console.debug(`[Login] Getting client version at "${selectedPath}"`);
        setCVersion((c) => {
            c = "0";
            return c;
        });
        if (selectedPath) {
            const clientVersion: number = await invoke("get_client_version", {
                gamePath: await path.join(selectedPath),
            });
            console.log("clientVersion", clientVersion);

            const response = await fetch(
                `http://${
                    getDevMode() ? CONFIG.DEV_SERVER_API_URL : CONFIG.SERVER_API_URL
                }:5000/minimum-client-version`,
                {
                    method: "GET",
                },
            );
            let data = await response.json();
            console.debug("[Login] data json", JSON.stringify(data));
            const minVersion = data.version;
            setCVersion((c) => {
                c = clientVersion.toString();
                return c;
            });
            if (clientVersion < minVersion) {
                console.log("[Login] clientVersion < minVersion", clientVersion, minVersion);
                //await message(`Please update your client to the latest version, download it on the main Blackthorn DAoC website`, "Blackthorn");
                setPathError((p) => {
                    p =
                        "Please update your client to the latest version, download it on the Blackthorn DAoC website. If may have selected an invalid Blackthorn Client Directory";
                    return p;
                });
                return false;
            }
            return true;
        } else {
            setCVersion((c) => {
                c = "0";
                return c;
            });
            return false;
        }
    };

    const [pathError, setPathError] = useState<string>("");

    const openSetGamePath = async () => {
        console.debug("[Login] open set game path");
        const selectedPath = await open({
            directory: true,
            multiple: false,
            defaultPath: config.gamePath || (await path.join(".")),
        });

        if (selectedPath && (await !getExeExists(selectedPath))) {
            // await message(`Please select a valid Blackthorn directory`, "Blackthorn");
            setPathError((p) => {
                p = "Please select a valid Blackthorn directory";
                return p;
            });
            return;
        }

        if (selectedPath && (await !getClientVersion(selectedPath))) {
            setPathError((p) => {
                p = "Please select a valid Blackthorn directory with the latest client version";
                return p;
            });
            return;
        }

        const conf = {
            ...config,
            gamePath: selectedPath ? await path.join(selectedPath) : "",
        };
        const oldPath = conf.gamePath;
        setConfig((c) => {
            c = conf;
            return c;
        });
        saveConfig(conf);
        console.log("Done", selectedPath?.toString());
        setPathError((c) => {
            c = "";
            return c;
        });
        if (oldPath !== conf.gamePath) {
            //setState("patching")
        }
    };

    const saveConfig = (conf: Config) => {
        let txt = JSON.stringify(conf);
        console.log("Config saved", conf);
        writeTextFile("config.json", txt, {
            baseDir: BaseDirectory.Resource,
        });
    };
    const [scale] = useState<number>(1);
    useEffect(() => {
        const registerf = async () => {
            console.log("Registering shortcuts");
            /*
      await register('CommandOrControl+Shift+C', () => {
        console.log('Shortcut triggered');
      });*/
        };
        registerf();

        const requiredAr = 600 / 800;

        try {
            const unlisten = getCurrentWindow().onResized(async ({ payload: size }) => {
                console.log("Window resized", size);
                // getCurrentWindow().setSize(new LogicalSize(size.width, size.height)

                const requiredHeight = size.width * requiredAr;
                const currentSize = await getCurrentWindow().outerSize();
                console.log("currentSize", currentSize);
                if (currentSize.height !== requiredHeight) {
                    //getCurrentWindow().setSize(new LogicalSize(size.width, requiredHeight));
                }
                //setScale(size.width / 800);
            });
            return () => {
                unlisten.then((a: () => void) => {
                    a();
                });
            };
        } catch (err) {}
    }, []);

<<<<<<< HEAD
    // const currentZoom = useRef<number>(1);
    /*
=======
  const [serverStats, setServerStats] = useState<{
    Albion?: number;
    Midgard?: number;
    Hibernia?: number;
    Total?: number;
    Timestamp?: string;
    status?: string;
  }>({});

  useEffect(() => {
    let isMounted = true;
    const checkStatus = async () => {
      try {
        const response = await fetch(
          `http://${
            getDevMode() ? CONFIG.DEV_SERVER_API_URL : CONFIG.SERVER_API_URL
          }:5000/stats`,
          { method: "GET" },
        );
        const data = await response.json();
        if (isMounted) setServerStats(data);
      } catch {
        if (isMounted) setServerStats({ status: "Offline" });
      }
    };
    checkStatus();
    const interval = setInterval(checkStatus, 5000);
    return () => {
      isMounted = false;
      clearInterval(interval);
    };
  }, []);

  const checkServerStatus = () => (
    <>
      {/* Centered Server Status message near the banner, with tooltip */}
      <div
        style={{
          position: "absolute",
          top: "70px",
          left: "50%",
          transform: "translateX(-50%)",
          zIndex: 20,
          fontWeight: "bold",
          fontSize: "1.05em",
        }}
      >
        <span
          className={
            serverStats.status === "Offline" ? "text-red-500" : "text-green-500"
          }
        >
          Server Status: {serverStats.status || "Online"}
        </span>
        {/*</Tooltip>*/}
      </div>
    </>
  );

  // const currentZoom = useRef<number>(1);
  /*
>>>>>>> origin/main
  const setZoom = async (zoom: number) => {
    const oldSize = await getCurrentWindow().outerSize();
    await getCurrentWebview().setZoom(zoom);

    await getCurrentWindow().setSize(new LogicalSize(oldSize.width * (zoom / currentZoom.current), oldSize.height * (zoom / currentZoom.current)));

    currentZoom.current = zoom;
    
      currentZoom: 1
      oldWidth: 100
      newZoom: 1.5
      newWidth = (oldWidth * (newZoom / currentZoom))


      currentZoom: 1.25
      oldWidth: 125
      newZoom: 1.5
      newWidth = (oldWidth * (newZoom / currentZoom))
    

  }*/
    return (
        <div
            id="mainBTUI"
            style={{ transform: `scale(${scale})`, translate: `0% -0%` }}
            className="select-none relative rounded-lg dlauncherBg flex flex-col justify-center items-center w-[800px] h-[600px] text-black"
            onContextMenu={(e: any) => onContextMenu(e)}
        >
            {(executablePath.includes("Program Files") ||
                config?.gamePath?.includes("Program Files")) && (
                <div className="fixed left-0 top-0 bg-red-500 text-white w-full text-center py-2">
                    If you are having any issues, please move the launcher & game directory outside
                    of Program Files.
                </div>
            )}
            <button
                className="text-sm top-[10px] left-[10px] absolute text-white hover:text-yellow-500 cursor-pointer z-10"
                onClick={() => setState("settings")}
            >
                Settings
            </button>

            <div className="text-sm bottom-[22px] right-[10px] absolute text-white">
                BT Launcher v{version}
            </div>
            <div className="text-sm bottom-[10px] right-[10px] absolute text-white">
                BT Client v{cVersion}
            </div>
            <button
                onClick={checkForUpdates}
                className="text-white bottom-[10px] left-[10px] absolute rounded-lg mt-2 hover:text-yellow-500 text-sm"
            >
                {checkForLauncherUpdatesMessage}
            </button>
            <div data-tauri-drag-region className="titlebar">
                <div onClick={minimize} className="titlebar-button" id="titlebar-minimize">
                    <svg
                        xmlns="http://www.w3.org/2000/svg"
                        fill="none"
                        viewBox="0 0 24 24"
                        strokeWidth={1.5}
                        stroke="currentColor"
                        className="w-6 h-6"
                    >
                        <path strokeLinecap="round" strokeLinejoin="round" d="M5 12h14" />
                    </svg>
                </div>
                <button onClick={close} className="titlebar-button" id="titlebar-close">
                    <svg
                        xmlns="http://www.w3.org/2000/svg"
                        fill="none"
                        viewBox="0 0 24 24"
                        strokeWidth={1.5}
                        stroke="currentColor"
                        className="w-6 h-6"
                    >
                        <path
                            strokeLinecap="round"
                            strokeLinejoin="round"
                            d="M6 18 18 6M6 6l12 12"
                        />
                    </svg>
                </button>
            </div>
            <div className="launcherBg z-[-2] rounded-lg absolute inset-0 w-full h-full"></div>
            {/*
      <div className="animLauncherBg z-[-1] absolute inset-0 w-full h-full"></div>
  */}
            <img
                id="f1"
                src={"/test/DarkMid.jpg"}
                className="fadein z-[-1] absolute inset-0 w-full h-full"
            />
            <img
                id="f2"
                src={"/test/Jord3.jpg"}
                className="fadein z-[-1] absolute inset-0 w-full h-full"
            />
            <img
                id="f3"
                src={"/test/Camelot.jpg"}
                className="fadein z-[-1] absolute inset-0 w-full h-full"
            />

            <img
                id="f4"
                src={"/test/hib0.jpg"}
                className="fadein z-[-1] absolute inset-0 w-full h-full"
            />
            <img
                id="f5"
                src={"/test/Mid1.jpg"}
                className="fadein z-[-1] absolute inset-0 w-full h-full"
            />
            <img
                id="f6"
                src={"/test/Alb0.jpg"}
                className="fadein z-[-1] absolute inset-0 w-full h-full"
            />

<<<<<<< HEAD
            {state !== "keybindings" && (
                <img src="/blackthorn_banner_final.png" className="w-[500px] mb-12" />
            )}
            {RenderState(state)}
            <div className="h-8 text-red-500 bg-neutral-800 px-2 py-1 rounded-md">
                <div>{error}</div>
            </div>
            {/*<div className="text-white">
=======
      {state !== "keybindings" && (
        <img src="/blackthorn_banner_final.png" className="w-[500px] mb-12" />
      )}
      <div>{checkServerStatus()}</div>
      {RenderState(state)}
      <div className="h-8 text-red-500 bg-neutral-800 px-2 py-1 rounded-md">
        <div>{error}</div>
      </div>
      {/*<div className="text-white">
>>>>>>> origin/main
        <div>Debug: {debug}</div>
      </div>*/}
        </div>
    );

    function RenderState(state: LoginState) {
        if (updateProgress.patching) {
            return (
                <div className="text-white">
                    <div className="mb-4">Patching</div>
                    <div className="ml-2 bg-neutral-900 relative w-[200px] h-6 rounded-md overflow-hidden">
                        <div className="absolute inset-0 text-2xl text-white z-50">
                            {updateProgress.percent === 1000
                                ? "Complete"
                                : updateProgress.percent + "%"}
                        </div>
                        <div
                            className="absolute inset-0 bg-yellow-500 h-6"
                            style={{ width: (updateProgress.percent / 100) * 100 + "%" }}
                        ></div>
                    </div>
                </div>
            );
        }
        switch (state) {
            case "ready to login":
                return (
                    <>
                        <input
                            value={details.username}
                            onChange={(e) => setUsername(e.target.value)}
                            onKeyDown={handleKeyDown}
                            className="border border-black rounded-sm px-2 py-2 mb-2 bg-neutral-900 text-white w-96"
                            placeholder="Account Name"
                        />
                        <input
                            type="password"
                            value={details.password}
                            onChange={(e) => setPassword(e.target.value)}
                            onKeyDown={handleKeyDown}
                            className="border border-black rounded-sm px-2 py-2 bg-neutral-900 text-white w-96"
                            placeholder="Account Password"
                        />
                        <div className=" my-8 flex flex-col justify-center items-center">
                            <DAoCButton onClick={login} className="w-64 py-2 text-xl">
                                Login
                            </DAoCButton>
                            {/*<DAoCButton onClick={() => setState("patching")} className="w-32 py-2 text-xl mt-4">Patch</DAoCButton>*/}
                        </div>
                    </>
                );
            case "logged in":
                return (
                    <div className="text-white flex flex-col items-center">
                        <div className="text-lg mb-4" onClick={() => setState("ready to login")}>
                            Logged in
                        </div>
                        {false && (
                            <DAoCButton
                                onClick={() => setState("keybindings")}
                                className="w-64 py-2 text-xl"
                            >
                                BTUI Key Bindings
                            </DAoCButton>
                        )}
                    </div>
                );
            case "keybindings":
                return (
                    <div className="text-white flex flex-col items-center">
                        <div className="bg-neutral-800 border border-neutral-600 rounded-lg p-6 w-[550px] shadow-lg">
                            <div className="space-y-2 text-xs">
                                {/* Craft Key Binding */}
                                <div className="flex items-center justify-between p-2 bg-neutral-700 rounded-lg border border-neutral-600">
                                    <div className="flex items-center space-x-4">
                                        <div className="text-left">
                                            <div className="text-white text-base font-semibold">
                                                Craft
                                            </div>
                                            <div className="text-neutral-300 text-xs">
                                                {getKeyBindingDescription("craft")}
                                            </div>
                                        </div>
                                    </div>
                                    <button
                                        onClick={() => startKeyCapture("craft")}
                                        className={`px-6 py-3 rounded-md text-white min-w-[100px] font-semibold transition-all duration-200 ${
                                            captureKeyFor === "craft"
                                                ? "bg-yellow-600 animate-pulse shadow-lg scale-105"
                                                : "bg-neutral-600 hover:bg-neutral-500 shadow-md hover:shadow-lg"
                                        }`}
                                    >
                                        {captureKeyFor === "craft"
                                            ? "Press key..."
                                            : keyBindings.craft}
                                    </button>
                                </div>

                                {/* Map Key Binding */}
                                <div className="flex items-center justify-between p-2 bg-neutral-700 rounded-lg border border-neutral-600">
                                    <div className="flex items-center space-x-4">
                                        <div className="text-left">
                                            <div className="text-white text-base font-semibold">
                                                Map
                                            </div>
                                            <div className="text-neutral-300 text-xs">
                                                {getKeyBindingDescription("map")}
                                            </div>
                                        </div>
                                    </div>
                                    <button
                                        onClick={() => startKeyCapture("map")}
                                        className={`px-6 py-3 rounded-md text-white min-w-[100px] font-semibold transition-all duration-200 ${
                                            captureKeyFor === "map"
                                                ? "bg-yellow-600 animate-pulse shadow-lg scale-105"
                                                : "bg-neutral-600 hover:bg-neutral-500 shadow-md hover:shadow-lg"
                                        }`}
                                    >
                                        {captureKeyFor === "map" ? "Press key..." : keyBindings.map}
                                    </button>
                                </div>

                                {/* Journal Key Binding */}
                                <div className="flex items-center justify-between p-2 bg-neutral-700 rounded-lg border border-neutral-600">
                                    <div className="flex items-center space-x-4">
                                        <div className="text-left">
                                            <div className="text-white text-base font-semibold">
                                                Journal
                                            </div>
                                            <div className="text-neutral-300 text-xs">
                                                {getKeyBindingDescription("journal")}
                                            </div>
                                        </div>
                                    </div>
                                    <button
                                        onClick={() => startKeyCapture("journal")}
                                        className={`px-6 py-3 rounded-md text-white min-w-[100px] font-semibold transition-all duration-200 ${
                                            captureKeyFor === "journal"
                                                ? "bg-yellow-600 animate-pulse shadow-lg scale-105"
                                                : "bg-neutral-600 hover:bg-neutral-500 shadow-md hover:shadow-lg"
                                        }`}
                                    >
                                        {captureKeyFor === "journal"
                                            ? "Press key..."
                                            : keyBindings.journal}
                                    </button>
                                </div>
                            </div>

                            {/* Help text */}
                            <div className="mt-6 p-4 bg-neutral-900 rounded-lg border border-neutral-500">
                                <div className="text-neutral-300 text-sm">
                                    <div className="font-semibold text-yellow-400 mb-2">
                                        💡 Tips:
                                    </div>
                                    <ul className="space-y-1 text-xs">
                                        <li>
                                            • Press{" "}
                                            <span className="bg-neutral-700 px-1 rounded">ESC</span>{" "}
                                            to cancel key capture
                                        </li>
                                        <li>• Most letters and numbers work as hotkeys</li>
                                        <li>
                                            • Modifier keys (Shift, Ctrl, Alt) are not supported
                                        </li>
                                        <li>
                                            • Keys will warn if already in use by another binding
                                        </li>
                                    </ul>
                                </div>
                            </div>
                        </div>

                        <div className="mt-6 flex space-x-4">
                            <DAoCButton onClick={() => setState("logged in")} className="w-32 py-2">
                                Back
                            </DAoCButton>
                            <button
                                onClick={resetKeyBindings}
                                className="px-4 py-2 bg-red-600 hover:bg-red-700 text-white rounded-md transition-colors duration-200"
                            >
                                Reset to Defaults
                            </button>
                        </div>
                    </div>
                );
            case "patching":
                const percentage = Math.floor((patchData.current / patchData.total) * 300);
                return (
                    <>
                        <div className="text-lg text-white leading-none">
                            Downloading game files
                        </div>
                        <div className="text-sm text-neutral-300">This may take a few minutes</div>
                        <div className="bg-black relative rounded-md w-[300px] h-8 mt-4">
                            <div
                                className={`h-8 absolute top-0 left-0 w-[${percentage}px] bg-white rounded-md z-10`}
                                style={{ width: `${percentage}px` }}
                            ></div>
                            <div
                                className={`h-8 absolute top-0 left-0 w-full text-center rounded-md z-20 text-white mt-2 text-xs`}
                            >
                                {currentFile}
                            </div>
                        </div>
                        <button
                            className="mt-4 text-gray-200 text-xs"
                            onClick={() => setState("ready to login")}
                        >
                            Skip Patching
                        </button>
                    </>
                );
            case "patchingold":
                return (
                    <>
                        <div className="text-lg text-white leading-none">
                            Downloading game files
                        </div>
                        <div className="text-sm text-neutral-300">This may take a few minutes</div>
                        <div className="bg-black relative rounded-md w-[300px] h-8 mt-4">
                            <div
                                className={`h-8 absolute top-0 left-0 w-full text-center rounded-md z-20 text-blue-500 mt-2 text-xs`}
                            >
                                {currentFile}
                            </div>
                        </div>
                        <button
                            className="mt-4 text-gray-200 text-xs"
                            onClick={() => setState("ready to login")}
                        >
                            Skip Patching
                        </button>
                    </>
                );
            case "settings":
                return (
                    <div className="text-white flex flex-col items-center">
                        <div className="text-lg text-white leading-none mb-4">Settings</div>
                        <div
                            className="w-[400px] text-right text-xs"
                            onClick={() => openShell("https://blackthorn-daoc.com//")}
                        >
                            Download Blackthorn
                        </div>
                        <div
                            className="text-left bg-neutral-800 border border-neutral-600 p-2 rounded-md w-[400px] cursor-pointer"
                            onClick={openSetGamePath}
                        >
                            <div className="flex justify-between items-center">
                                <div>
                                    <div className="text-neutral-200 text-xs">Game Path</div>
                                    <div>
                                        {config.gamePath ? config.gamePath : "Select a Game Path"}
                                    </div>
                                </div>
                                <div>
                                    <button className="bg-neutral-700 px-4 py-2 rounded-md">
                                        Edit
                                    </button>
                                </div>
                            </div>
                        </div>
                        {pathError && (
                            <div className="h-8 text-red-500 bg-neutral-800 px-2 py-1 rounded-md">
                                <div>{pathError}</div>
                            </div>
                        )}
                        <DAoCButton
                            className="py-2 my-8 w-64 text-xl"
                            onClick={() => setState("ready to login")}
                            disabled={config.gamePath === undefined}
                        >
                            Continue
                        </DAoCButton>
                    </div>
                );
        }
    }
}

export default Login;
