import { useEffect, useState } from "react";
import "./Login.css";

import { getCurrentWindow } from "@tauri-apps/api/window";
import { invoke } from "@tauri-apps/api/core";
import { isTauri, httpGet } from "./http/http";
import { useListen } from "./hooks/useListen";

import { useLoginConfig } from "./login/useLoginConfig";
import { useLoginActions, LoginState } from "./login/useLoginActions";
import { useCheckForUpdates } from "./login/useCheckForUpdates";
import KeyBindingsPanel from "./login/KeyBindingsPanel";
import {
  LauncherTopBar,
  ServerStatusBadge,
  UpdateProgressView,
  LoginForm,
  LoggedInView,
  PatchingView,
  PatchingOldView,
  SettingsPanel,
} from "./login/LoginViews";

const isdev = true;

function Login() {
  const [state, setState] = useState<LoginState>(
    isTauri ? "settings" : "ready to login",
  );
  const [scale] = useState<number>(1);
  const [currentFile] = useState<string>("");
  const [patchData] = useState<{
    currentFile: string;
    total: number;
    current: number;
  }>({
    currentFile: "",
    total: 0,
    current: 0,
  });

  // --- Config hook ---
  const {
    config,
    setConfig,
    keyBindings,
    version,
    cVersion,
    executablePath,
    executableDirectory,
    pathError,
    setPathError,
    saveConfig,
    openSetGamePath,
    initialize,
  } = useLoginConfig();

  // --- Actions hook ---
  const {
    details,
    setDetails,
    error,
    setError,
    autoLoginStatus,
    setAutoLoginStatus,
    accountHome,
    setHWID,
    setUsername,
    setPassword,
    login,
    tryAutoLogin,
    playNow,
    refreshAccountHome,
    updateDisplayName,
    updateStatus,
    setFriendFavorite,
    sendFriendRequest,
    respondToFriendRequest,
    handleKeyDown,
    shouldSuppressErrorMessage,
  } = useLoginActions({
    version,
    config,
    saveConfig,
    setConfig,
    setState,
  });

  // --- Updates hook ---
  const { checkForUpdates, checkForLauncherUpdatesMessage, updateProgress } =
    useCheckForUpdates({ executableDirectory });

  // Listen for client state updates from websocket
  useListen("clientstateupdate", (wspayload: any) => {
    console.log("Client state update:", wspayload);
    if (wspayload.payload === 5 || wspayload.payload === 6) {
      setState("ready to login");
    }
  });

  // --- Server stats ---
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
        const response = await httpGet(`stats`);
        if (isMounted) setServerStats(response);
      } catch (E) {
        console.log("error server status", E);
        if (isMounted) setServerStats({ status: "Offline" } as any);
      }
    };
    checkStatus();
    const interval = setInterval(checkStatus, 5000);
    return () => {
      isMounted = false;
      clearInterval(interval);
    };
  }, []);

  // --- Initialization ---
  useEffect(() => {
    // Run initialization, update check, auto-login, and delve file deletion in parallel
    Promise.all([
      initialize().then((result) => {
        setDetails({ username: result.lastUsername, password: "" });
        setHWID(result.hwid);
        if (result.dllGood) {
          setState("ready to login");
        } else {
          setPathError("Please select a valid Blackthorn directory");
        }
      }),
      checkForUpdates(),
      tryAutoLogin(),
      isTauri
        ? invoke("delete_delve_file").catch((error) => {
            console.warn("Failed to delete delve.txt:", error);
          })
        : Promise.resolve(),
    ]).catch((error) => {
      console.error("Initialization error:", error);
    });
  }, []);

  useEffect(() => {
    console.log("Switched to", state);
    if (state === "patching") {
      console.log("Trypatch");
    }
  }, [state]);

  useEffect(() => {
    if (state === "logged in" && !accountHome) {
      refreshAccountHome();
    }
  }, [accountHome, refreshAccountHome, state]);

  useEffect(() => {
    if (state !== "logged in") {
      return;
    }

    const interval = setInterval(() => {
      refreshAccountHome();
    }, 30000);

    return () => clearInterval(interval);
  }, [refreshAccountHome, state]);

  // --- Handlers ---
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

  // --- Render state dispatch ---
  function RenderState(currentState: LoginState) {
    if (updateProgress.patching) {
      return <UpdateProgressView updateProgress={updateProgress} />;
    }
    switch (currentState) {
      case "ready to login":
        return (
          <LoginForm
            details={details}
            autoLoginStatus={autoLoginStatus}
            onSetUsername={setUsername}
            onSetPassword={setPassword}
            onLogin={login}
            onKeyDown={handleKeyDown}
            setAutoLoginStatus={setAutoLoginStatus}
          />
        );
      case "logged in":
        return (
          <LoggedInView
            accountHome={accountHome}
            version={version}
            onPlayNow={playNow}
            onGoToKeybindings={() => setState("keybindings")}
            onUpdateDisplayName={updateDisplayName}
            onUpdateStatus={updateStatus}
            onSetFriendFavorite={setFriendFavorite}
            onSendFriendRequest={sendFriendRequest}
            onRespondToFriendRequest={respondToFriendRequest}
          />
        );
      case "keybindings":
        return (
          <KeyBindingsPanel
            keyBindings={keyBindings}
            config={config}
            error={error}
            setError={setError}
            onConfigChange={setConfig}
            onSaveConfig={saveConfig}
            onBack={() => setState("logged in")}
          />
        );
      case "patching":
        return (
          <PatchingView
            patchData={patchData}
            currentFile={currentFile}
            onSkip={() => setState("ready to login")}
          />
        );
      case "patchingold":
        return (
          <PatchingOldView
            currentFile={currentFile}
            onSkip={() => setState("ready to login")}
          />
        );
      case "settings":
        return (
          <SettingsPanel
            config={config}
            pathError={pathError}
            accountHome={accountHome}
            onOpenSetGamePath={openSetGamePath}
            onContinue={() => setState("ready to login")}
            onUpdateDisplayName={updateDisplayName}
          />
        );
    }
  }

  return (
    <div
      id="mainBTUI"
      style={{ transform: `scale(${scale})`, translate: `0% -0%` }}
      className="launcher-shell select-none relative overflow-hidden rounded-2xl dlauncherBg flex flex-col items-center w-[1100px] h-[650px] text-black"
      onContextMenu={(e: any) => onContextMenu(e)}
    >
      {(executablePath.includes("Program Files") ||
        config?.gamePath?.includes("Program Files")) && (
        <div className="fixed left-0 top-0 bg-red-500 text-white w-full text-center py-2">
          If you are having any issues, please move the launcher & game
          directory outside of Program Files.
        </div>
      )}
      <button
        className="text-sm top-[12px] left-[14px] absolute text-white/90 hover:text-yellow-300 cursor-pointer z-20"
        onClick={() => setState("settings")}
        style={{ display: state === "logged in" ? "none" : undefined }}
      >
        Settings
      </button>

      <div className="text-sm bottom-[22px] right-[14px] absolute text-white/80 z-20">
        BT Launcher v{version}
      </div>
      <div className="text-sm bottom-[10px] right-[14px] absolute text-white/80 z-20">
        BT Client v{cVersion}
      </div>
      <button
        onClick={checkForUpdates}
        className="text-white/80 bottom-[10px] left-[14px] absolute rounded-lg mt-2 hover:text-yellow-300 text-sm z-20"
      >
        {checkForLauncherUpdatesMessage}
      </button>
      <div className="launcher-window-bar">
        <div data-tauri-drag-region className="launcher-window-drag-region" />
        <div className="launcher-window-controls">
          <button
            type="button"
            onClick={minimize}
            className="launcher-window-button"
            id="titlebar-minimize"
            aria-label="Minimize window"
          >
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
          </button>
          <button
            type="button"
            onClick={close}
            className="launcher-window-button launcher-window-button-close"
            id="titlebar-close"
            aria-label="Close window"
          >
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
      </div>
      <div className="launcherBg z-[-3] rounded-2xl absolute inset-0 w-full h-full"></div>
      <div className="launcher-overlay z-[-2] absolute inset-0 rounded-2xl" />
      <img
        id="f1"
        src={"/test/DarkMid.jpg"}
        className="fadein z-[-1] absolute inset-0 w-full h-full"
        decoding="async"
        fetchPriority="high"
        alt=""
      />
      <img
        id="f2"
        src={"/test/Jord3.webp"}
        className="fadein z-[-1] absolute inset-0 w-full h-full"
        loading="lazy"
        decoding="async"
        alt=""
      />
      <img
        id="f3"
        src={"/test/Camelot.webp"}
        className="fadein z-[-1] absolute inset-0 w-full h-full"
        loading="lazy"
        decoding="async"
        alt=""
      />
      <img
        id="f4"
        src={"/test/hib0.jpg"}
        className="fadein z-[-1] absolute inset-0 w-full h-full"
        loading="lazy"
        decoding="async"
        alt=""
      />
      <img
        id="f5"
        src={"/test/Mid1.jpg"}
        className="fadein z-[-1] absolute inset-0 w-full h-full"
        loading="lazy"
        decoding="async"
        alt=""
      />
      <img
        id="f6"
        src={"/test/Alb0.jpg"}
        className="fadein z-[-1] absolute inset-0 w-full h-full"
        loading="lazy"
        decoding="async"
        alt=""
      />

      <div className="absolute inset-x-0 top-0 z-10 h-16 bg-gradient-to-b from-black/35 to-transparent pointer-events-none" />

      <div className="relative z-10 flex h-full w-full flex-col px-5 pb-5 pt-10">
        {state === "logged in" && (
          <LauncherTopBar
            accountHome={accountHome}
            onOpenSettings={() => setState("settings")}
          />
        )}

        {state !== "keybindings" && state !== "logged in" && (
          <div className="mb-4 flex flex-col items-center gap-3">
            <img
              src="/blackthorn_banner_final.webp"
              className="w-[420px] max-w-full"
            />
            <ServerStatusBadge serverStats={serverStats} />
          </div>
        )}

        <div
          className={`launcher-content-scroll flex-1  ${
            state === "logged in"
              ? "overflow-hidden pb-0"
              : "overflow-y-auto pb-4"
          }`}
        >
          <div
            className={`mx-auto flex h-full w-full flex-col items-center gap-3 ${
              state === "logged in" ? "w-full" : "max-w-[700px]"
            }`}
          >
            {RenderState(state)}

            {error && !shouldSuppressErrorMessage(error) ? (
              <div className="glass-panel w-full rounded-2xl px-4 py-3 text-red-300">
                <div>{error}</div>
              </div>
            ) : (
              ""
            )}
          </div>
        </div>
      </div>
    </div>
  );
}

export default Login;
