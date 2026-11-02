import { useEffect, useRef, useState } from "react";
import * as Sentry from "@sentry/react";
import { useLocation } from "react-router-dom";
import "./Login.css";

import { getCurrentWindow, invoke } from "./runtime";
import { isBTUIRuntime, isTauri } from "./http/http";
import { CONFIG } from "./config";
import { useListen } from "./hooks/useListen";

import { useLoginConfig } from "./login/useLoginConfig";
import {
  useLoginActions,
  LoginState,
  readPrivilegeInfo,
} from "./login/useLoginActions";
import { useCheckForUpdates } from "./login/useCheckForUpdates";
import { signalRService } from "./services/signalRService";
import { websocketService } from "./services/websocketService";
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
import { open } from "./runtime/dialog";
import { useServerStatus } from "./hooks/useServerStatus";
import { errorReportingService } from "./services/errorReportingService";
import { AutumnLeaves } from "./components/login/AutumnLeaves";
import { useLoginAmbientMotion } from "./hooks/useLoginAmbientMotion";
import { usePlayerInfo } from "./btui/components/PlayerInfoProvider";

const isdev = true;

const BG_IMAGES = [
  "/test/newbackground/cotswoldvillage.webp",
  "/test/newbackground/alb_prydwen.webp",
  "/test/newbackground/mularn.webp",
  "/test/newbackground/mid_galplen.webp",
  "/test/newbackground/magmell.webp",
  "/test/newbackground/keep.webp",
  "/test/newbackground/jord_entrance.webp",
  "/test/newbackground/sheero.webp",
];
const BG_HOLD_MS = 6000;
// Bump when the anti-scripting notice changes so every player accepts the
// new wording before their next login.
const SCRIPTING_POLICY_VERSION = 1;
const BG_FADE_MS = 1200;

async function withEnterRealmStage<T>(
  stage: string,
  operation: () => Promise<T>,
): Promise<T> {
  try {
    return await operation();
  } catch (error) {
    const detail = error instanceof Error ? error.message : String(error);
    throw new Error(`Enter the Realm failed while ${stage}: ${detail}`);
  }
}

function Login() {
  const { playerInfo } = usePlayerInfo();
  const location = useLocation();
  const [state, setState] = useState<LoginState>("ready to login");
  const [cefRuntimeProgress, setCefRuntimeProgress] = useState<{
    phase: "checking" | "downloading" | "extracting" | "ready";
    percent: number;
  } | null>(null);
  const [isGameRunning, setIsGameRunning] = useState(false);
  const ambientMotion = useLoginAmbientMotion(isGameRunning);
  const [showWinePrefixPrompt, setShowWinePrefixPrompt] = useState(false);
  const [winePrefixDraft, setWinePrefixDraft] = useState("");
  // null until the launcher config has loaded; login stays blocked until true.
  const [scriptingPolicyAccepted, setScriptingPolicyAccepted] = useState<
    boolean | null
  >(isTauri ? null : true);
  const [scriptingPolicyChecked, setScriptingPolicyChecked] = useState(false);
  const [linuxLaunchFailure, setLinuxLaunchFailure] = useState<{
    message: string;
    logPath?: string;
  } | null>(null);
  const [scale] = useState<number>(1);
  const [currentFile] = useState<string>("");
  const [isPlayerInGame, setIsPlayerInGame] = useState(false);
  const [patchData, setPatchData] = useState<PatchData>({
    currentFile: "",
    total: 0,
    current: 0,
  });

  // Background crossfade — only 2 images in DOM at once to minimise GPU layers
  const [bgCurrent, setBgCurrent] = useState(0);
  const [bgNext, setBgNext] = useState(1);
  const [bgFading, setBgFading] = useState(false);
  const [backgroundsReady, setBackgroundsReady] = useState(false);
  const lastReportedLauncherError = useRef<string | null>(null);

  useEffect(() => {
    let cancelled = false;
    void Promise.all(
      // Decode only the two images used immediately. Later backgrounds are
      // loaded lazily as the slideshow advances, keeping startup lighter on
      // machines with limited memory and GPU capacity.
      BG_IMAGES.slice(0, 2).map(async (src) => {
        const image = new Image();
        image.src = src;
        try {
          await image.decode();
        } catch {
          // A failed image remains covered by the solid background layer.
        }
      }),
    ).then(() => {
      if (!cancelled) setBackgroundsReady(true);
    });
    return () => {
      cancelled = true;
    };
  }, []);

  useEffect(() => {
    if (!backgroundsReady || !ambientMotion) {
      setBgFading(false);
      return;
    }
    let fade: ReturnType<typeof setTimeout> | undefined;
    const hold = setTimeout(() => {
      setBgFading(true);
      fade = setTimeout(() => {
        setBgCurrent(bgNext);
        setBgNext((bgNext + 1) % BG_IMAGES.length);
        setBgFading(false);
      }, BG_FADE_MS);
    }, BG_HOLD_MS);
    return () => {
      clearTimeout(hold);
      if (fade) clearTimeout(fade);
    };
  }, [backgroundsReady, bgCurrent, bgNext, ambientMotion]);

  // --- Config hook ---
  const {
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
  } = useLoginConfig();

  // --- Actions hook ---
  const {
    details,
    setDetails,
    error,
    setError,
    autoLoginStatus,
    loginProgress,
    setAutoLoginStatus,
    setLaunchCharacter,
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
    accountPrivilege,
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
  const { checkForUpdates, updateProgress, skipUpdater } = useCheckForUpdates({
    executableDirectory,
  });

  const {
    clientUpdateState,
    checkForClientUpdates,
    checkLiveClient,
    liveClientPreflight,
  } = useCheckForClientUpdates();
  const verifyAndPlayInFlight = useRef(false);

  // Close the splashscreen and show the launcher window once React has mounted
  useEffect(() => {
    if (isTauri) {
      invoke("close_splashscreen").catch(() => {});
    }
  }, []);

  const returnToLogin = () => {
    void leaveQueue();
    signalRService.disconnect().catch((error) => {
      console.warn("Failed to disconnect SignalR:", error);
    });
    clearExplorationPolygonsCache();
    setState("ready to login");
  };

  const logoutToLogin = () => {
    Sentry.setUser(null);
    Sentry.setTag("account_name", "");
    clearBrowserBTToken();
    returnToLogin();
  };

  useListen("cef-runtime-install-progress", (event: any) => {
    setCefRuntimeProgress(event.payload);
  });

  useListen("game-activity", (event: { payload?: string }) => {
    setIsGameRunning(event.payload === "running");
  });

  useListen(
    "companion-game-session-ended",
    (event: { payload?: { labels?: unknown } }) => {
      const labels = event.payload?.labels;
      if (!Array.isArray(labels)) return;
      void signalRService
        .handleCompanionGameSessionEnded(
          labels.filter((label): label is string => typeof label === "string"),
        )
        .catch((error) =>
          console.warn(
            "[Login] failed to reset the companion game session",
            error,
          ),
        );
    },
  );

  useEffect(() => {
    if (!isTauri) return;
    let cancelled = false;
    const refreshGameActivity = () => {
      void invoke<boolean>("is_daoc_active")
        .then((active) => {
          if (!cancelled) setIsGameRunning(active);
        })
        .catch(() => undefined);
    };

    // The launch event can happen before React subscribes. Reconcile with the
    // real process as well so Playing... is correct after launch and after the
    // game closes.
    refreshGameActivity();
    return () => {
      cancelled = true;
    };
  }, []);

  useListen(
    "game-launch-failed",
    (event: { payload?: { message?: string; logPath?: string } }) => {
      const message =
        event.payload?.message ||
        "DAoC did not start successfully. Check your Wine setup and launcher log.";
      setLinuxLaunchFailure({ message, logPath: event.payload?.logPath });
      setError(message);
    },
  );

  useListen("clientstateupdate", (wspayload: any) => {
    console.log("Client state update:", wspayload);
    const clientState = Number(wspayload.payload?.payload ?? wspayload.payload);
    setIsPlayerInGame(clientState === 4);
    // Client state 5/6 means that the game left the world or closed. It does
    // not mean that the launcher account logged out. Keep the launcher
    // session and realtime connection alive so the player can start the game
    // again without signing in a second time. Explicit launcher logout still
    // goes through logoutToLogin above and clears the saved token.
  });

  // --- Server stats ---
  const { serverStats } = useServerStatus(isPlayerInGame || isGameRunning);
  // Normal players use privLevel 1. Staff and other elevated accounts have a
  // higher privilege level; isGm is kept as an explicit bypass as well.
  const playerPrivilege = readPrivilegeInfo(playerInfo);
  const statusPrivilege = readPrivilegeInfo(serverStats);
  const canBypassStaffOnly =
    accountPrivilege?.bypassStaffLogin === true ||
    Boolean(
      playerPrivilege?.isGm || statusPrivilege?.isGm || accountPrivilege?.isGm,
    ) ||
    Math.max(
      Number(playerPrivilege?.privLevel ?? 0),
      Number(statusPrivilege?.privLevel ?? 0),
      Number(accountPrivilege?.privLevel ?? 0),
    ) > 1;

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
    if (state !== "logged in" && scriptingPolicyAccepted === true) {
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
    // HWID is required before login. Keep update checks and cleanup parallel,
    // but do not let auto-login race ahead of hardware identity initialization.
    const initializeLauncher = initialize().then((result) => {
      setDetails({ username: result.lastUsername, password: "" });
      const policyAccepted =
        !isTauri ||
        (result.config.uiOptions?.scriptingPolicyAcceptedVersion ?? 0) >=
          SCRIPTING_POLICY_VERSION;
      setScriptingPolicyAccepted(policyAccepted);
      setHWID(result.hwid);
      if (isTauri && result.config.gamePath) {
        void checkLiveClient().catch((error) => {
          console.warn("[ClientUpdate] live client preflight failed:", error);
        });
      }
      if (
        isLinuxLauncher() &&
        !result.config.uiOptions?.linuxWinePrefixPrompted &&
        !result.config.uiOptions?.linuxWinePrefix?.trim()
      ) {
        setShowWinePrefixPrompt(true);
      }
      setState((current) =>
        current === "logged in" ? current : "ready to login",
      );
      return result;
    });

    Promise.all([
      // Auto-login waits for the anti-scripting notice; accepting it resumes
      // auto-login from acceptScriptingPolicy.
      initializeLauncher.then((result) =>
        !isTauri ||
        (result.config.uiOptions?.scriptingPolicyAcceptedVersion ?? 0) >=
          SCRIPTING_POLICY_VERSION
          ? tryAutoLogin()
          : setAutoLoginStatus("failed"),
      ),
      checkForUpdates(),
      isTauri && !isLinuxLauncher()
        ? invoke("delete_delve_file").catch((error) => {
            console.warn("Failed to delete delve.txt:", error);
          })
        : Promise.resolve(),
    ]).catch((error) => {
      console.error("Initialization error:", error);
      setAutoLoginStatus("failed");
      setError(
        error instanceof Error
          ? `Hardware identity initialization failed: ${error.message}`
          : "Hardware identity initialization failed. Check PowerShell/WMI access and retry the launcher.",
      );
      setState("ready to login");
    });
  }, []);

  useEffect(() => {
    console.log("Switched to", state);
    if (state === "patching") {
      console.log("Trypatch");
    }
  }, [state]);

  useEffect(() => {
    Sentry.setContext("launcher", {
      environment: CONFIG.ENVIRONMENT,
      launcherVersion: version || "unknown",
      clientVersion: cVersion || "unknown",
      platform: isLinuxLauncher() ? "linux" : isTauri ? "windows" : "web",
      isBTUIRuntime,
      isGameRunning,
      isPlayerInGame,
      loginState: state,
    });

    if (state !== "logged in") {
      Sentry.setUser(null);
      Sentry.setTag("account_name", "");
      return;
    }

    const accountName =
      accountHome?.accountName || details.username.replace(/_dev$/, "");
    if (!accountName) return;

    Sentry.setUser({
      id: accountName,
      username: accountName,
      ...(accountHome?.displayName ? { name: accountHome.displayName } : {}),
    });
    Sentry.setTag("account_name", accountName);
  }, [
    accountHome?.accountName,
    accountHome?.displayName,
    cVersion,
    details.username,
    isGameRunning,
    isPlayerInGame,
    state,
    version,
  ]);

  useEffect(() => {
    const message = error.trim();
    if (!message) {
      lastReportedLauncherError.current = null;
      return;
    }
    if (lastReportedLauncherError.current === message) return;

    lastReportedLauncherError.current = message;
    Sentry.withScope((scope) => {
      scope.setTag("error_surface", "launcher");
      scope.setTag(
        "error_phase",
        state === "logged in" ? "enter-realm" : "launcher",
      );
      scope.setContext("displayed_error", {
        message,
        loginState: state,
        gameRunning: isGameRunning,
        playerInGame: isPlayerInGame,
      });
      Sentry.captureException(new Error(message));
    });
  }, [error, isGameRunning, isPlayerInGame, state]);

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
  const webShellContent = !isTauri
    ? renderWebShellPage(location.pathname)
    : null;

  const handleOpenSetGamePath = async () => {
    const selectedPath = await openSetGamePath();
    if (!selectedPath) {
      return;
    }

    void checkLiveClient().catch((error) => {
      console.warn("[ClientUpdate] live client preflight failed:", error);
    });
  };

  const retryClientVerification = () => {
    setError("");
    // A failed Enter the Realm CEF preparation must not leave its old
    // progress event blocking the normal recovery button.
    setCefRuntimeProgress(null);
    void checkLiveClient().catch((error) => {
      console.warn("[ClientUpdate] live client preflight failed:", error);
    });
  };

  const browseWinePrefix = async () => {
    const selectedPath = await open({
      directory: true,
      multiple: false,
      ...(winePrefixDraft.trim()
        ? { defaultPath: winePrefixDraft.trim() }
        : {}),
    });
    if (selectedPath) setWinePrefixDraft(selectedPath);
  };

  const completeWinePrefixPrompt = async (prefix: string) => {
    const nextConfig = {
      ...config,
      uiOptions: {
        ...config.uiOptions,
        linuxWinePrefix: prefix.trim(),
        linuxWinePrefixPrompted: true,
      },
    };
    setConfig(nextConfig);
    await saveConfig(nextConfig);
    setShowWinePrefixPrompt(false);
  };

  const acceptScriptingPolicy = async () => {
    const nextConfig = {
      ...config,
      uiOptions: {
        ...config.uiOptions,
        scriptingPolicyAcceptedVersion: SCRIPTING_POLICY_VERSION,
      },
    };
    setConfig(nextConfig);
    try {
      await saveConfig(nextConfig);
    } catch (error) {
      // The player still accepted for this session; they will be asked again
      // next launch if the config could not be written.
      console.warn("[Login] failed to save scripting policy acceptance", error);
    }
    setScriptingPolicyAccepted(true);
    void tryAutoLogin();
  };

  // Every login entry point goes through these so a player can never sign in
  // before accepting the anti-scripting notice.
  const guardedLogin: typeof login = async (...args) => {
    if (scriptingPolicyAccepted !== true) {
      setScriptingPolicyAccepted(false);
      return false;
    }
    return login(...args);
  };

  const guardedHandleKeyDown = (e: React.KeyboardEvent) => {
    if (scriptingPolicyAccepted !== true) return;
    handleKeyDown(e);
  };

  const verifyAndPlay = async () => {
    if (serverStats.accessState === "staff_only" && !canBypassStaffOnly) {
      setError("The realm is currently restricted to staff.");
      return;
    }

    // A click and a toast command can arrive in the same render frame. Do not
    // start a second authoritative verification while the first one is still
    // running.
    if (verifyAndPlayInFlight.current) return;
    if (
      queueState.flowState === "queued" ||
      queueState.flowState === "requesting_queue" ||
      queueState.flowState === "launching"
    )
      return;
    verifyAndPlayInFlight.current = true;
    setError("");
    // Start every Enter the Realm attempt from a clean runtime-progress state.
    // The native installer only emits a terminal `ready` event on success; on
    // failure, retaining `checking` would make the UI look permanently busy.
    if (isTauri) setCefRuntimeProgress(null);
    try {
      // Enter the Realm normally performs the authoritative live + Blackthorn
      // update. After a successful live-only repair, the backend reuses that
      // completed live plan and only performs any pending Blackthorn work.
      const verificationResults = await Promise.allSettled([
        CONFIG.SKIP_CLIENT_PATCHER
          ? Promise.resolve()
          : withEnterRealmStage("updating the game files", () =>
              checkForClientUpdates({ operation: "entering-realm" }),
            ),
        isTauri
          ? withEnterRealmStage("preparing the in-game UI", () =>
              invoke("prepare_cef_runtime"),
            )
          : Promise.resolve(),
      ]);
      const failedVerification = verificationResults.find(
        (result): result is PromiseRejectedResult =>
          result.status === "rejected",
      );
      if (failedVerification) throw failedVerification.reason;
    } catch (error) {
      if (isTauri) setCefRuntimeProgress(null);
      console.error(
        "[ClientPreflight] verification failed, aborting play:",
        error,
      );
      const errorMessage =
        error instanceof Error ? error.message : String(error);
      const errorStack =
        error instanceof Error
          ? error.stack || "No stack trace available"
          : "No stack trace available";
      void errorReportingService.reportError(
        `[ClientPreflight] ${errorMessage}`,
        errorStack,
      );
      setError(
        error instanceof Error
          ? error.message
          : typeof error === "string"
            ? error
            : "Client or in-game UI verification failed. Run Install Game or Patch Client and try again.",
      );
      verifyAndPlayInFlight.current = false;
      return;
    }
    try {
      await playNow();
    } finally {
      verifyAndPlayInFlight.current = false;
    }
  };

  // Automation (electron/automation.ts, used by kiki): once logged in, Enter
  // the Realm without a click, optionally straight into a named character.
  const autoplayStartedRef = useRef(false);
  useEffect(() => {
    if (!isTauri || state !== "logged in" || autoplayStartedRef.current) return;
    autoplayStartedRef.current = true;
    void invoke<{
      autoplay: { character: string | null; realm: number | null } | null;
    }>("get_launcher_automation")
      .then((automation) => {
        if (!automation?.autoplay) return;
        setLaunchCharacter(
          automation.autoplay.character,
          automation.autoplay.realm,
        );
        console.log("[Automation] entering the realm", automation.autoplay);
        return verifyAndPlay();
      })
      .catch((error) => console.warn("[Automation] autoplay failed", error));
  }, [state]);

  const onInstallGame = async () => {
    setError("");
    try {
      await checkForClientUpdates();
    } catch (error) {
      console.error("[InstallGame] install failed:", error);
      setError(
        error instanceof Error
          ? error.message
          : typeof error === "string"
            ? error
            : "Install Game failed. Check the game path and try again.",
      );
    }
  };

  const onPatchClient = async () => {
    setError("");
    try {
      await checkForClientUpdates({ operation: "repairing" });
    } catch (error) {
      console.error("[PatchClient] update failed:", error);
      setError(
        error instanceof Error
          ? error.message
          : typeof error === "string"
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

  // --- Render state dispatch --- test
  function RenderState(currentState: LoginState) {
    if (updateProgress.patching) {
      return (
        <UpdateProgressView
          updateProgress={updateProgress}
          onSkip={skipUpdater}
        />
      );
    }
    switch (currentState) {
      case "ready to login":
        return (
          <LoginForm
            details={details}
            autoLoginStatus={autoLoginStatus}
            loginProgress={loginProgress}
            onSetUsername={setUsername}
            onSetPassword={setPassword}
            onLogin={guardedLogin}
            onKeyDown={guardedHandleKeyDown}
            setAutoLoginStatus={setAutoLoginStatus}
            serverStats={serverStats}
            version={version}
            onMinimize={minimize}
            onClose={close}
            error={error}
            clientVerificationError={
              liveClientPreflight.status === "error"
                ? liveClientPreflight.error ||
                  "Could not verify the game files. Try again."
                : ""
            }
            onRetryClientVerification={retryClientVerification}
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
            clientUpdateState={clientUpdateState}
            configLoaded={configLoaded}
            gameRunning={isGameRunning}
            liveClientPreflight={liveClientPreflight}
            cefRuntimeProgress={cefRuntimeProgress}
            queueState={queueState}
            canEnterRealmDuringStaffOnly={canBypassStaffOnly}
            launcherError={error}
            onPlayNow={verifyAndPlay}
            onLeaveQueue={() => {
              void leaveQueue();
            }}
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
            onOpenSetGamePath={handleOpenSetGamePath}
            onRetryClientCheck={retryClientVerification}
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
              clientUpdateState={clientUpdateState}
              configLoaded={configLoaded}
              gameRunning={isGameRunning}
              liveClientPreflight={liveClientPreflight}
              cefRuntimeProgress={cefRuntimeProgress}
              queueState={queueState}
              canEnterRealmDuringStaffOnly={canBypassStaffOnly}
              launcherError={error}
              onPlayNow={verifyAndPlay}
              onLeaveQueue={() => {
                void leaveQueue();
              }}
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
              onOpenSetGamePath={handleOpenSetGamePath}
              onRetryClientCheck={retryClientVerification}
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
              onReloadConfig={reloadConfig}
              onOpenSetGamePath={handleOpenSetGamePath}
              onContinue={() => setState("logged in")}
              onConfigChange={setConfig}
              onSaveConfig={saveConfig}
              onUpdateDisplayName={updateDisplayName}
              onUpdatePrivacyMode={updatePrivacyMode}
              onSetCharacterPage={setCharacterPage}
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
              clientUpdateState={clientUpdateState}
              configLoaded={configLoaded}
              gameRunning={isGameRunning}
              liveClientPreflight={liveClientPreflight}
              cefRuntimeProgress={cefRuntimeProgress}
              queueState={queueState}
              canEnterRealmDuringStaffOnly={canBypassStaffOnly}
              launcherError={error}
              onPlayNow={verifyAndPlay}
              onLeaveQueue={() => {
                void leaveQueue();
              }}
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
              onOpenSetGamePath={handleOpenSetGamePath}
              onRetryClientCheck={retryClientVerification}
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
              onReloadConfig={reloadConfig}
              onOpenSetGamePath={handleOpenSetGamePath}
              onContinue={() => setState("logged in")}
              onConfigChange={setConfig}
              onSaveConfig={saveConfig}
              onUpdateDisplayName={updateDisplayName}
              onUpdatePrivacyMode={updatePrivacyMode}
              onSetCharacterPage={setCharacterPage}
            />
          </>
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
        decoding="sync"
        loading="eager"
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
      {ambientMotion && <AutumnLeaves />}

      {RenderState(state)}
      {scriptingPolicyAccepted === false && (
        <div
          className="fixed inset-0 z-[1000] flex items-center justify-center bg-black/70 p-6 backdrop-blur-[3px]"
          role="presentation"
        >
          <section
            className="login-card w-[440px]! items-stretch! px-8! pt-7! pb-8!"
            role="alertdialog"
            aria-modal="true"
            aria-labelledby="scripting-policy-title"
            aria-describedby="scripting-policy-body"
          >
            <div className="login-card-line self-center mb-5!" />
            <div className="login-recovery-kicker mb-1.5">Fair Play</div>
            <h2 id="scripting-policy-title" className="login-recovery-title">
              Scripting is Prohibited
            </h2>
            <div
              id="scripting-policy-body"
              className="login-recovery-copy mb-5! border-b border-white/[0.08] pb-4"
            >
              <p className="mb-2.5">
                Only simple 1-to-1 key remapping is permitted. Any more advanced
                automation, including macros, bots, or scripts (e.g.,
                AutoHotkey), is{" "}
                <strong className="font-semibold text-[rgba(255,120,120,0.9)]">
                  strictly prohibited
                </strong>
                .
              </p>
              <p>
                Accounts found violating this rule may be suspended or
                permanently banned without warning.
              </p>
            </div>
            <label className="login-recovery-copy m-0! flex cursor-pointer items-start gap-2.5">
              <input
                type="checkbox"
                className="mt-0.5 size-4 flex-none cursor-pointer accent-[rgb(195,157,72)]"
                checked={scriptingPolicyChecked}
                onChange={(event) =>
                  setScriptingPolicyChecked(event.target.checked)
                }
                autoFocus
              />
              <span>
                I understand that scripting, including AutoHotkey, is prohibited
                on Blackthorn.
              </span>
            </label>
            <div className="mt-5 grid grid-cols-[1fr_2fr] gap-2.5">
              <button type="button" className="login-btn" onClick={close}>
                Exit
              </button>
              <button
                type="button"
                className="login-btn"
                disabled={!scriptingPolicyChecked}
                onClick={() => void acceptScriptingPolicy()}
              >
                Accept and Continue
              </button>
            </div>
          </section>
        </div>
      )}
      {showWinePrefixPrompt && isLinuxLauncher() && (
        <div className="wine-prefix-prompt-backdrop" role="presentation">
          <section
            className="wine-prefix-prompt"
            role="dialog"
            aria-modal="true"
            aria-labelledby="wine-prefix-prompt-title"
          >
            <h2 id="wine-prefix-prompt-title">Choose a Wine prefix</h2>
            <p>
              If you use a dedicated Wine prefix for Dark Age of Camelot, enter
              its path here. This is optional: leaving it blank uses Wine&apos;s
              default prefix, whose location you can look up online for your
              Wine installation.
            </p>
            <label htmlFor="wine-prefix-prompt-input">Wine prefix path</label>
            <div className="wine-prefix-prompt-input-row">
              <input
                id="wine-prefix-prompt-input"
                value={winePrefixDraft}
                onChange={(event) => setWinePrefixDraft(event.target.value)}
                placeholder="/home/you/.wine"
                spellCheck={false}
                autoFocus
              />
              <button type="button" onClick={() => void browseWinePrefix()}>
                Browse
              </button>
            </div>
            <div className="wine-prefix-prompt-actions">
              <button
                type="button"
                className="wine-prefix-prompt-secondary"
                onClick={() => void completeWinePrefixPrompt("")}
              >
                Use Wine Default
              </button>
              <button
                type="button"
                className="wine-prefix-prompt-primary"
                disabled={!winePrefixDraft.trim()}
                onClick={() => void completeWinePrefixPrompt(winePrefixDraft)}
              >
                Save Prefix
              </button>
            </div>
          </section>
        </div>
      )}
      {linuxLaunchFailure && isLinuxLauncher() && (
        <div className="wine-prefix-prompt-backdrop" role="presentation">
          <section
            className="wine-prefix-prompt linux-launch-failure-prompt"
            role="alertdialog"
            aria-modal="true"
            aria-labelledby="linux-launch-failure-title"
          >
            <h2 id="linux-launch-failure-title">DAoC failed to start</h2>
            <p>{linuxLaunchFailure.message}</p>
            {linuxLaunchFailure.logPath && (
              <div className="linux-launch-failure-log-path">
                Launcher log: {linuxLaunchFailure.logPath}
              </div>
            )}
            <div className="wine-prefix-prompt-actions linux-launch-failure-actions">
              <button
                type="button"
                className="wine-prefix-prompt-secondary"
                onClick={() => setLinuxLaunchFailure(null)}
              >
                Dismiss
              </button>
              <button
                type="button"
                onClick={() => void invoke("open_launcher_log")}
              >
                Open Launcher Log
              </button>
              <button
                type="button"
                className="wine-prefix-prompt-primary"
                onClick={() => {
                  setLinuxLaunchFailure(null);
                  setState("settings");
                }}
              >
                Open Linux Settings
              </button>
            </div>
          </section>
        </div>
      )}
    </div>
  );
}

export default Login;
