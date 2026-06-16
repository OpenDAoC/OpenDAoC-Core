import { useEffect, useRef, useState } from "react";
import { useLocation } from "react-router-dom";
import "./Login.css";

import { getCurrentWindow } from "@tauri-apps/api/window";
import { invoke } from "@tauri-apps/api/core";
import { isTauri, httpGet } from "./http/http";
import { CONFIG, getApiUrl } from "./config";
import { useListen } from "./hooks/useListen";

import { useLoginConfig } from "./login/useLoginConfig";
import { useLoginActions, LoginState } from "./login/useLoginActions";
import { useCheckForUpdates } from "./login/useCheckForUpdates";
import { signalRService } from "./services/signalRService";
import { websocketService } from "./services/websocketService";
import KeyBindingsPanel from "./login/KeyBindingsPanel";
import { useLauncherHotkeys } from "./hotkeys/useLauncherHotkeys";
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
import { PatchData } from "./types/login";
import { renderWebShellPage } from "./login/webShellPages";
import { clearExplorationPolygonsCache } from "./btui/map/exploration";
import {
  useCheckForClientUpdates,
  ClientUpdateState,
} from "./login/useCheckForClientUpdates";
import { isLinuxLauncher } from "./platform";
import { clearBrowserBTToken } from "./auth/browserToken";

const isdev = true;

const BG_IMAGES = [
  "/test/newbackground/cotswoldvillage.webp",
  "/test/newbackground/alb_prydwen.webp",
  "/test/newbackground/mularn.webp",
  "/test/newbackground/mid_galplen.webp",
  "/test/newbackground/magmell.webp",
  "/test/newbackground/keep_hib.webp",
  "/test/newbackground/raid_event.webp",
];
const BG_HOLD_MS = 6000;
const BG_FADE_MS = 1200;
const CAMELOT_PROCESS_POLL_MS = 1000;
const CAMELOT_PROCESS_GRACE_POLLS = 20;

function Login() {
  const location = useLocation();
  const [state, setState] = useState<LoginState>("ready to login");
  const [dllGood, setDllGood] = useState(false);
  const [installStatus, setInstallStatus] = useState<string | null>(null);
  const [scale] = useState<number>(1);
  const [currentFile] = useState<string>("");
  const [patchData, setPatchData] = useState<PatchData>({
    currentFile: "",
    total: 0,
    current: 0,
  });

  // Background crossfade — only 2 images in DOM at once to minimise GPU layers
  const [bgCurrent, setBgCurrent] = useState(0);
  const [bgNext, setBgNext] = useState(1);
  const [bgFading, setBgFading] = useState(false);
  const closingRef = useRef(false);

  useEffect(() => {
    const hold = setTimeout(() => {
      setBgFading(true);
      const fade = setTimeout(() => {
        setBgCurrent(bgNext);
        setBgNext((bgNext + 1) % BG_IMAGES.length);
        setBgFading(false);
      }, BG_FADE_MS);
      return () => clearTimeout(fade);
    }, BG_HOLD_MS);
    return () => clearTimeout(hold);
  }, [bgCurrent, bgNext]);

  // --- Config hook ---
  const {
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
  } = useLoginConfig();

  useLauncherHotkeys(keyBindings, state === "logged in");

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
    leaveQueue,
    accountHome,
    queueState,
    updateDisplayName,
    startEmailVerification,
    confirmEmailVerification,
    requestPasswordReset,
    confirmPasswordReset,
    updatePrivacyMode,
    respondToFriendRequest,
    updateStatus,
    setFriendFavorite,
    sendFriendRequest,
    removeFriend,
    setCharacterPage,
    handleKeyDown,
    shouldSuppressErrorMessage,
  } = useLoginActions({
    version,
    versionRef,
    config,
    saveConfig,
    setConfig,
    setState,
  });

  // --- Updates hook ---
  const { checkForUpdates, updateProgress } = useCheckForUpdates({
    executableDirectory,
  });

  const { clientUpdateState, checkForClientUpdates } =
    useCheckForClientUpdates();

  // Close the splashscreen and show the launcher window once React has mounted
  useEffect(() => {
    if (isTauri) {
      invoke("close_splashscreen").catch(() => {});
    }
  }, []);

  useEffect(() => {
    if (!isTauri) {
      return;
    }

    let disposed = false;
    let unlistenCloseRequested: (() => void) | null = null;

    const setup = async () => {
      try {
        const currentWindow = getCurrentWindow();
        const unlisten = await currentWindow.onCloseRequested(async (event) => {
          if (closingRef.current) {
            return;
          }

          event.preventDefault();
          await close();
        });

        if (disposed) {
          unlisten();
          return;
        }

        unlistenCloseRequested = unlisten;
      } catch (error) {
        console.error("[Login] failed to register close handler", error);
      }
    };

    void setup();

    return () => {
      disposed = true;
      unlistenCloseRequested?.();
    };
  }, [leaveQueue]);

  const returnToLogin = () => {
    void leaveQueue();
    signalRService.disconnect().catch((error) => {
      console.warn("Failed to disconnect SignalR:", error);
    });
    clearExplorationPolygonsCache();
    setState("ready to login");
  };

  const logoutToLogin = () => {
    clearBrowserBTToken();
    returnToLogin();
  };

  // Listen for client state updates from websocket
  useListen("install-game-status", (e: any) => {
    setInstallStatus(e.payload as string);
  });

  useListen("clientstateupdate", (wspayload: any) => {
    console.log("Client state update:", wspayload);
    if (wspayload.payload === 5 || wspayload.payload === 6) {
      returnToLogin();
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
    accessState?: "online" | "staff_only";
    loaded?: boolean;
  }>({ loaded: false });

  useEffect(() => {
    let isMounted = true;
    const checkStatus = async () => {
      const controller = new AbortController();
      const timeout = setTimeout(() => controller.abort(), 4000);
      try {
        const url = getApiUrl("stats");
        const response = await fetch(url, { signal: controller.signal });
        clearTimeout(timeout);
        const data = await response.json();
        if (isMounted) setServerStats({ ...data, loaded: true });
      } catch (E) {
        clearTimeout(timeout);
        console.log("error server status", E);
        if (isMounted)
          setServerStats({ status: "Offline", loaded: true } as any);
      }
    };
    checkStatus();
    const interval = setInterval(checkStatus, 5000);
    return () => {
      isMounted = false;
      clearInterval(interval);
    };
  }, []);

  // Auto-retry auto-login when the server transitions from Offline → Online.
  // A user who opened the launcher while the server was down will be logged
  // in automatically the moment the server comes back — no restart needed.
  const wasServerOfflineRef = useRef(false);
  useEffect(() => {
    if (!serverStats.loaded) return;
    if (serverStats.status === "Offline") {
      wasServerOfflineRef.current = true;
      return;
    }
    if (!wasServerOfflineRef.current) return; // server was never offline this session
    wasServerOfflineRef.current = false; // reset for next outage cycle
    if (state !== "logged in") {
      tryAutoLogin();
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [serverStats.loaded, serverStats.status]);

  // If the server rejects our WS JWT (expired or invalidated by a login on
  // another device), drop the stale accessToken and kick the user back to
  // the login form so they can get a fresh JWT via username/password.
  useEffect(() => {
    websocketService.onReauthNeeded = () => {
      console.warn(
        "[Login] WS auth rejected — clearing token, returning to login",
      );
      signalRService.disconnect().catch((error) => {
        console.warn("Failed to disconnect SignalR:", error);
      });
      clearBrowserBTToken();
      clearExplorationPolygonsCache();
      setState("ready to login");
      setAutoLoginStatus("failed");
      setError("Your session expired. Please log in again.");
    };
    return () => {
      websocketService.onReauthNeeded = null;
    };
  }, []);

  // --- Initialization ---
  useEffect(() => {
    // Run initialization, update check, auto-login, and delve file deletion in parallel
    Promise.all([
      initialize().then((result) => {
        setDetails({ username: result.lastUsername, password: "" });
        setHWID(result.hwid);
        setDllGood(result.dllGood);
        setState((current) =>
          current === "logged in" ? current : "ready to login",
        );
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
  const close = async () => {
    if (!isTauri || closingRef.current) {
      return;
    }

    closingRef.current = true;
    try {
      await leaveQueue();
      await signalRService.disconnect().catch((error) => {
        console.warn("Failed to disconnect SignalR during close:", error);
      });
      await invoke("exit_launcher");
    } catch (error) {
      console.error("[Login] failed to close launcher cleanly", error);
      closingRef.current = false;
    }
  };
  const onContextMenu = async (e: any) => {
    if (isdev) return;
    e.preventDefault();
  };
  const isWelcomeState = state === "ready to login" || state === "settings";
  const webShellContent = !isTauri
    ? renderWebShellPage(location.pathname)
    : null;

  const handleOpenSetGamePath = async () => {
    const selectedPath = await openSetGamePath();
    if (!selectedPath) {
      return;
    }

    const valid = await getExeExists(selectedPath);
    setDllGood(valid);
  };

  // Play with pre-flight game path check — if camelot.exe is gone, flip dllGood so
  // the button switches back to "Install Game" reactively.
  const verifyAndPlay = async () => {
    if (isTauri) {
      const valid = await getExeExists(config.gamePath);
      if (!valid) {
        setDllGood(false);
        setError("Install Game first so camelot.exe is added to your client.");
        return;
      }
    }

    setError("");
    try {
      if (!CONFIG.SKIP_CLIENT_PATCHER) {
        await checkForClientUpdates();
      }
    } catch (error) {
      console.error("[ClientUpdate] patch check failed, aborting play:", error);
      setError(
        typeof error === "string"
          ? error
          : "Client patching failed. Run Install Game or Patch Client and try again.",
      );
      return;
    }
    playNow();
  };

  const onInstallGame = async () => {
    setInstallStatus("installing");
    setError("");
    try {
      await invoke("install_game");
      if (isTauri) {
        let sawCamelotProcess = false;
        for (
          let pollCount = 0;
          pollCount < CAMELOT_PROCESS_GRACE_POLLS;
          pollCount++
        ) {
          const running = await invoke<boolean>("is_camelot_exe_running");
          if (running) {
            sawCamelotProcess = true;
            break;
          }
          await new Promise((resolve) =>
            window.setTimeout(resolve, CAMELOT_PROCESS_POLL_MS),
          );
        }

        if (sawCamelotProcess) {
          while (await invoke<boolean>("is_camelot_exe_running")) {
            await new Promise((resolve) =>
              window.setTimeout(resolve, CAMELOT_PROCESS_POLL_MS),
            );
          }
        }

        const valid = await getExeExists(config.gamePath);
        setDllGood(valid);
      }
    } catch (error) {
      console.error("[InstallGame] install failed:", error);
      setError(
        typeof error === "string"
          ? error
          : "Install Game failed. Check the game path and try again.",
      );
    } finally {
      setInstallStatus(null);
    }
  };

  const onPatchClient = async () => {
    try {
      await invoke("patch_client");
    } catch (error) {
      console.error("[PatchClient] launch failed:", error);
      setError(
        typeof error === "string"
          ? error
          : "Patch Client failed. Check the game path and try again.",
      );
    }
  };

  useListen("toast-enter-realm", () => {
    if (state !== "logged in") {
      return;
    }

    void verifyAndPlay();
  });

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
            serverStats={serverStats}
            version={version}
            onMinimize={minimize}
            onClose={close}
            error={error}
            onClearError={() => setError("")}
            onRequestPasswordReset={requestPasswordReset}
            onConfirmPasswordReset={confirmPasswordReset}
          />
        );
      case "logged in":
        return (
          <LoggedInView
            accountHome={accountHome}
            version={version}
            webShellContent={webShellContent}
            showLinuxManualLaunchNotice={
              isLinuxLauncher() &&
              (config.uiOptions?.linuxGameLaunchMode ?? "manual") === "manual"
            }
            clientUpdateState={clientUpdateState}
            queueState={queueState}
            launcherError={error}
            onPlayNow={verifyAndPlay}
            onLeaveQueue={() => {
              void leaveQueue();
            }}
            onGoToKeybindings={() => setState("keybindings")}
            onUpdateDisplayName={updateDisplayName}
            onStartEmailVerification={startEmailVerification}
            onConfirmEmailVerification={confirmEmailVerification}
            onUpdatePrivacyMode={updatePrivacyMode}
            onRespondToFriendRequest={respondToFriendRequest}
            onUpdateStatus={updateStatus}
            onSetFriendFavorite={setFriendFavorite}
            onSendFriendRequest={sendFriendRequest}
            onRemoveFriend={removeFriend}
            serverStats={serverStats}
            gamePath={config.gamePath}
            dllGood={dllGood}
            installStatus={installStatus}
            onOpenSetGamePath={handleOpenSetGamePath}
            onInstallGame={onInstallGame}
            onPatchClient={onPatchClient}
            onOpenSettings={() => setState("settings")}
            onLogout={logoutToLogin}
            onMinimize={minimize}
            onClose={close}
          />
        );
      case "settings":
        return (
          <>
            <LoggedInView
              accountHome={accountHome}
              version={version}
              webShellContent={webShellContent}
              showLinuxManualLaunchNotice={
                isLinuxLauncher() &&
                (config.uiOptions?.linuxGameLaunchMode ?? "manual") === "manual"
              }
              clientUpdateState={clientUpdateState}
              queueState={queueState}
              launcherError={error}
              onPlayNow={verifyAndPlay}
              onLeaveQueue={() => {
                void leaveQueue();
              }}
              onGoToKeybindings={() => setState("keybindings")}
              onUpdateDisplayName={updateDisplayName}
              onStartEmailVerification={startEmailVerification}
              onConfirmEmailVerification={confirmEmailVerification}
              onUpdatePrivacyMode={updatePrivacyMode}
              onRespondToFriendRequest={respondToFriendRequest}
              onUpdateStatus={updateStatus}
              onSetFriendFavorite={setFriendFavorite}
              onSendFriendRequest={sendFriendRequest}
              onRemoveFriend={removeFriend}
              serverStats={serverStats}
              gamePath={config.gamePath}
              dllGood={dllGood}
              installStatus={installStatus}
              onOpenSetGamePath={handleOpenSetGamePath}
              onInstallGame={onInstallGame}
              onPatchClient={onPatchClient}
              onOpenSettings={() => setState("settings")}
              onLogout={logoutToLogin}
              onMinimize={minimize}
              onClose={close}
            />
            <SettingsPanel
              config={config}
              pathError={pathError}
              accountHome={accountHome}
              onSwitchMode={(mode) =>
                setState(mode === "game" ? "game settings" : "settings")
              }
              onOpenSetGamePath={handleOpenSetGamePath}
              onContinue={() => setState("logged in")}
              onConfigChange={setConfig}
              onSaveConfig={saveConfig}
              onUpdateDisplayName={updateDisplayName}
              onUpdatePrivacyMode={updatePrivacyMode}
              onSetCharacterPage={setCharacterPage}
              onOpenKeybindings={() => setState("keybindings")}
            />
          </>
        );
      case "game settings":
        return (
          <>
            <LoggedInView
              accountHome={accountHome}
              version={version}
              webShellContent={webShellContent}
              showLinuxManualLaunchNotice={
                isLinuxLauncher() &&
                (config.uiOptions?.linuxGameLaunchMode ?? "manual") === "manual"
              }
              clientUpdateState={clientUpdateState}
              queueState={queueState}
              launcherError={error}
              onPlayNow={verifyAndPlay}
              onLeaveQueue={() => {
                void leaveQueue();
              }}
              onGoToKeybindings={() => setState("keybindings")}
              onUpdateDisplayName={updateDisplayName}
              onStartEmailVerification={startEmailVerification}
              onConfirmEmailVerification={confirmEmailVerification}
              onUpdatePrivacyMode={updatePrivacyMode}
              onRespondToFriendRequest={respondToFriendRequest}
              onUpdateStatus={updateStatus}
              onSetFriendFavorite={setFriendFavorite}
              onSendFriendRequest={sendFriendRequest}
              onRemoveFriend={removeFriend}
              serverStats={serverStats}
              gamePath={config.gamePath}
              dllGood={dllGood}
              installStatus={installStatus}
              onOpenSetGamePath={handleOpenSetGamePath}
              onInstallGame={onInstallGame}
              onPatchClient={onPatchClient}
              onOpenSettings={() => setState("settings")}
              onLogout={logoutToLogin}
              onMinimize={minimize}
              onClose={close}
            />
            <SettingsPanel
              config={config}
              pathError={pathError}
              accountHome={accountHome}
              mode="game"
              onSwitchMode={(mode) =>
                setState(mode === "game" ? "game settings" : "settings")
              }
              onOpenSetGamePath={handleOpenSetGamePath}
              onContinue={() => setState("logged in")}
              onConfigChange={setConfig}
              onSaveConfig={saveConfig}
              onUpdateDisplayName={updateDisplayName}
              onUpdatePrivacyMode={updatePrivacyMode}
              onSetCharacterPage={setCharacterPage}
              onOpenKeybindings={() => setState("keybindings")}
            />
          </>
        );
      case "keybindings":
        return (
          <KeyBindingsPanel
            keyBindings={keyBindings}
            config={config}
            error={error}
            setError={setError}
            onConfigChange={setConfig}
            onKeyBindingsChange={setKeyBindings}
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
      {!isWelcomeState && state !== "logged in" && (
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
        </>
      )}
      {state !== "ready to login" && state !== "logged in" && (
        <>
          <div className="login-window-topline" />
          <div className="launcher-window-bar">
            <div
              data-tauri-drag-region
              className="launcher-window-drag-region"
            />
            <div className="launcher-window-controls">
              <button
                onClick={minimize}
                className="launcher-window-button"
                aria-label="Minimize"
              >
                <svg
                  xmlns="http://www.w3.org/2000/svg"
                  fill="none"
                  viewBox="0 0 24 24"
                  strokeWidth={1.5}
                  stroke="currentColor"
                  className="w-4 h-4"
                >
                  <path
                    strokeLinecap="round"
                    strokeLinejoin="round"
                    d="M5 12h14"
                  />
                </svg>
              </button>
              <button
                onClick={close}
                className="launcher-window-button launcher-window-button-close"
                aria-label="Close"
              >
                <svg
                  xmlns="http://www.w3.org/2000/svg"
                  fill="none"
                  viewBox="0 0 24 24"
                  strokeWidth={1.5}
                  stroke="currentColor"
                  className="w-4 h-4"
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
        </>
      )}
      {/* Solid base — prevents transparent window between fades */}
      <div className="login-bg-base" />
      {/* Next image sits below, preloaded and invisible until crossfade starts */}
      <img
        src={BG_IMAGES[bgNext]}
        className="login-bg-img"
        style={{
          opacity: bgFading ? 1 : 0,
          transition: bgFading ? `opacity ${BG_FADE_MS}ms ease` : "none",
        }}
        decoding="async"
        loading="lazy"
        alt=""
      />
      {/* Current image — always visible, fades out during transition */}
      <img
        src={BG_IMAGES[bgCurrent]}
        className="login-bg-img"
        style={{
          opacity: bgFading ? 0 : 1,
          transition: bgFading ? `opacity ${BG_FADE_MS}ms ease` : "none",
        }}
        decoding="async"
        fetchPriority="high"
        alt=""
      />
      <div className="login-bg-gradient" />

      {RenderState(state)}
    </div>
  );
}

export default Login;
