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
  ServerStatusBadge,
  UpdateProgressView,
  LauncherWelcomeLayout,
  LoginForm,
  LoggedInView,
  PlayNowBar,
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
    setHWID,
    setUsername,
    setPassword,
    login,
    tryAutoLogin,
    playNow,
    accountHome,
    updateDisplayName,
    respondToFriendRequest,
    updateStatus,
    setFriendFavorite,
    sendFriendRequest,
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
  const isWelcomeState = state === "ready to login" || state === "settings";

  // --- Render state dispatch ---
  function RenderState(currentState: LoginState) {
    if (updateProgress.patching) {
      return <UpdateProgressView updateProgress={updateProgress} />;
    }
    switch (currentState) {
      case "ready to login":
        return (
          <LauncherWelcomeLayout
            serverStats={serverStats}
            version={version}
            onOpenSettings={() => setState("settings")}
          >
            <LoginForm
              details={details}
              autoLoginStatus={autoLoginStatus}
              onSetUsername={setUsername}
              onSetPassword={setPassword}
              onLogin={login}
              onKeyDown={handleKeyDown}
              setAutoLoginStatus={setAutoLoginStatus}
            />
          </LauncherWelcomeLayout>
        );
      case "logged in":
        return (
          <LoggedInView
            accountHome={accountHome}
            version={version}
            onPlayNow={playNow}
            onGoToKeybindings={() => setState("keybindings")}
            onUpdateDisplayName={updateDisplayName}
            onRespondToFriendRequest={respondToFriendRequest}
            onUpdateStatus={updateStatus}
            onSetFriendFavorite={setFriendFavorite}
            onSendFriendRequest={sendFriendRequest}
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
          <LauncherWelcomeLayout
            serverStats={serverStats}
            version={version}
            onOpenSettings={() => setState("settings")}
          >
            <SettingsPanel
              config={config}
              pathError={pathError}
              accountHome={accountHome}
              onOpenSetGamePath={openSetGamePath}
              onContinue={() => setState("ready to login")}
              onUpdateDisplayName={updateDisplayName}
            />
          </LauncherWelcomeLayout>
        );
    }
  }

  return (
    <div
      id="mainBTUI"
      style={{ transform: `scale(${scale})`, translate: `0% -0%` }}
      className="select-none relative flex h-screen w-screen flex-col overflow-hidden text-black"
      onContextMenu={(e: any) => onContextMenu(e)}
    >
      {(executablePath.includes("Program Files") ||
        config?.gamePath?.includes("Program Files")) && (
        <div className="fixed left-0 top-0 bg-red-500 text-white w-full text-center py-2">
          If you are having any issues, please move the launcher & game
          directory outside of Program Files.
        </div>
      )}
      {!isWelcomeState && (
        <>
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
        </>
      )}
      <div data-tauri-drag-region className="titlebar">
        <div
          onClick={minimize}
          className="titlebar-button"
          id="titlebar-minimize"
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

      {!isWelcomeState && state !== "keybindings" && state !== "logged in" && (
        <img src="/blackthorn_banner_final.webp" className="w-[500px] mb-12" />
      )}
      {!isWelcomeState && (
        <div>
          <ServerStatusBadge serverStats={serverStats} />
        </div>
      )}
      {RenderState(state)}

      {error && !shouldSuppressErrorMessage(error) ? (
        <div className="h-8 text-red-500 bg-neutral-800 px-2 py-1 rounded-md">
          <div>{error}</div>
        </div>
      ) : (
        ""
      )}

      {state === "logged in" && (
        <PlayNowBar
          version={version}
          onPlayNow={playNow}
          onBackToLogin={() => setState("ready to login")}
        />
      )}
    </div>
  );
}

export default Login;
