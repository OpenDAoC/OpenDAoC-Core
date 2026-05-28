import { useState, useCallback, useRef } from "react";
import { useListen } from "../hooks/useListen";
import { invoke } from "@tauri-apps/api/core";
import { getVersion } from "@tauri-apps/api/app";
import { useNavigate } from "react-router-dom";
import { Config } from "../models/config";
import { CONFIG } from "../config";
import { isTauri, httpGet, httpPost } from "../http/http";
import { setAuthToken } from "../util";
import { useClientStore } from "../store/clientStore";
import { usePlayerInfo } from "../btui/components/PlayerInfoProvider";
import { signalRService } from "../services/signalRService";
import { websocketService } from "../services/websocketService";
import * as path from "@tauri-apps/api/path";
import { isLinuxLauncher } from "../platform";
import { getBTToken } from "../auth/token";

export type LoginState =
  | ""
  | "missing game"
  | "logged in"
  | "ready to login"
  | "patching"
  | "settings"
  | "game settings"
  | "patchingold"
  | "keybindings";

export interface LauncherFriendSummary {
  friendId?: string;
  accountName: string;
  displayName: string;
  isFavorite: boolean;
  isOnline: boolean;
  privacyMode: boolean;
  characterName: string;
  zoneName: string;
  className: string;
  classId: number;
  level: number;
  cardSubtitle: string;
  status: LauncherFriendStatus;
}

export interface LauncherFriendStatus {
  text: string;
  updatedAt: string;
}

export interface LauncherFriendRequest {
  requestId?: string;
  requesterAccountName: string;
  requesterDisplayName: string;
  requesterCharacterName: string;
  createdAt: string;
}

export interface LauncherFriendActivity {
  friendAccountName: string;
  friendDisplayName: string;
  eventType: string;
  message: string;
  privacyMode: boolean;
  characterName: string;
  zoneName: string;
  className: string;
  createdAt: string;
}

export interface LauncherAccountHome {
  accountName: string;
  displayName: string;
  requiresDisplayName: boolean;
  requiresEmailVerification: boolean;
  maskedEmail?: string;
  privacyMode: boolean;
  status: LauncherFriendStatus;
  friends: LauncherFriendSummary[];
  recommendedFriends: LauncherFriendSummary[];
  pendingFriendRequests: LauncherFriendRequest[];
  activityFeed: LauncherFriendActivity[];
  characterPage?: number;
}

const shellQuote = (value: string) => `'${value.replace(/'/g, "'\\''")}'`;

const buildManualLinuxCommand = (args: string[]) =>
  ["<umu-run-or-wine>", ...args.map(shellQuote)].join(" ");

export interface RecoveryActionResponse {
  success: boolean;
  error?: string;
  cooldownSeconds?: number;
  maskedEmail?: string;
}

interface UseLoginActionsParams {
  version: string;
  versionRef: React.MutableRefObject<string>;
  config: Config;
  saveConfig: (conf: Config) => void;
  setConfig: (conf: Config) => void;
  setState: (state: LoginState) => void;
}

export function useLoginActions({
  version,
  versionRef,
  config,
  saveConfig,
  setConfig,
  setState,
}: UseLoginActionsParams) {
  const [details, setDetails] = useState<{
    username: string;
    password: string;
  }>({
    username: "",
    password: "",
  });

  const [error, setError] = useState<string>("");
  const isLaunchingRef = useRef(false);
  // Tracks any in-flight tryAutoLogin so we can cancel it if a second call
  // arrives or the user starts a manual credential login.
  const autoLoginAbortRef = useRef<AbortController | null>(null);

  const [autoLoginStatus, setAutoLoginStatus] = useState<
    "checking" | "failed" | "succeeded"
  >("checking");

  const [pendingLaunch, setPendingLaunch] = useState<null | {
    username: string;
    otpOrPassword: string;
    serverAddress?: string;
    createdCharacter?: string;
    createdCharacterRealm?: number;
    /** Timestamp (ms) when this login was completed, used to detect stale OTPs. */
    loginTime: number;
  }>(null);

  const [hwid, setHWID] = useState<string>("");
  const [accountHome, setAccountHome] = useState<LauncherAccountHome | null>(
    null,
  );

  const { setToken } = useClientStore();
  const { refetch } = usePlayerInfo();
  const navigate = useNavigate();
  const redirectUrl = new URLSearchParams(window.location.search).get(
    "redirect",
  );

  const shouldSuppressErrorMessage = (message: string) =>
    message.trim().toLowerCase() === "invalid access token";

  const applyAccountHome = (payload: any) => {
    if (payload?.accountHome) {
      setAccountHome(payload.accountHome as LauncherAccountHome);
    }
  };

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

  const getMemEdits = async () => {
    const response = await httpGet(`char-select-mempatches`);
    console.log("getMemEdits", response);
    return {
      charSelectCombos: response.charSelectCombos,
      classButtons: response.classButtons,
    };
  };

  const login = async (opts?: {
    accessToken?: string;
    signal?: AbortSignal;
  }): Promise<true | false | "network_error"> => {
    const accessTokenParam = opts?.accessToken;
    const signal = opts?.signal;
    setError("");

    // If the user is manually logging in with credentials, cancel any
    // in-flight tryAutoLogin immediately — it may hold a stale accessToken
    // that would race with this request and corrupt BTCache.
    if (!accessTokenParam && autoLoginAbortRef.current) {
      autoLoginAbortRef.current.abort();
      autoLoginAbortRef.current = null;
    }

    if (!accessTokenParam) {
      if (details.username?.includes("@")) {
        setError("Enter username and password. No @ symbols allowed.");
        return false;
      }
      if (details.username?.includes(" ")) {
        setError("Enter username and password. No spaces allowed");
        return false;
      }
      if (!details.username || !details.password) {
        setError("Enter username and password");
        return false;
      }
      localStorage.setItem("last_username", details.username);
    }

    console.log("login 2");
    let lastMsg = "";
    try {
      lastMsg = "Logging into server";

      // versionRef is set by initialize(), which may not have completed yet
      // when tryAutoLogin fires at startup. Resolve it lazily if still empty.
      let ver = versionRef.current || version;
      if (!ver && isTauri) {
        ver = await getVersion();
        versionRef.current = ver;
      }

      const requestBody: any = { version: ver, hwid };

      if (accessTokenParam) {
        requestBody.accessToken = accessTokenParam;
      } else {
        requestBody.username = details.username.replace("_dev", "");
        requestBody.password = details.password;
      }

      const response = await httpPost(`login`, requestBody, { signal });
      console.log("response", response);
      let data = response;
      console.log("data", data);

      if (data.error) {
        const errMsg =
          typeof data.error === "string" ? data.error : String(data.error);
        if (!shouldSuppressErrorMessage(errMsg)) {
          setError(errMsg);
        }
        return false;
      } else {
        const token = data.token;
        applyAccountHome(data);
        setToken(token);
        console.debug(`got token ${token}`);

        if (data.accessToken && isTauri) {
          localStorage.setItem("accessToken", data.accessToken);
          console.log("Stored access token for auto-login");
        }

        lastMsg = "Setting token";
        await setAuthToken(token);
        await refetch();
        lastMsg = "Got token";

        lastMsg = "Connecting to websocket";
        try {
          await websocketService.connect(token);
          lastMsg = "connected to websocket";
        } catch (error) {
          console.error("Failed to connect to websocket:", error);
          setError(
            "Failed to connect to game server. Run the launcher as administrator.",
          );
          return false;
        }

        try {
          await signalRService.connect(token);
        } catch (error) {
          console.warn("Failed to connect to SignalR:", error);
        }

        setState("logged in");

        if (redirectUrl) {
          navigate(redirectUrl);
        }

        setPendingLaunch({
          username:
            (accessTokenParam ? data.username : undefined) ||
            details.username.replace("_dev", ""),
          otpOrPassword: data.otp ? data.otp.toString() : details.password,
          serverAddress: data.ip || CONFIG.SERVER_GAME_IP,
          createdCharacter: data.createdCharacter,
          createdCharacterRealm: data.createdCharacterRealm,
          loginTime: Date.now(),
        });
        return true;
      }
    } catch (e: any) {
      // Only surface the error for interactive (credential) logins — auto-login
      // failures are silent so the form doesn't show a confusing message.
      if (!accessTokenParam) {
        setError("The gameserver is currently closed for connections ");
      }
      console.error("login network error at: " + lastMsg, e);
      return "network_error";
    }
    return "network_error";
  };

  const tryAutoLogin = async () => {
    const storedAccessToken =
      localStorage.getItem("accessToken") ||
      (!isTauri ? await getBTToken() : undefined);
    if (!storedAccessToken) {
      setAutoLoginStatus("failed");
      return;
    }

    // If a tryAutoLogin is already in flight, abort it before starting a new
    // one. This prevents two concurrent /login requests racing to write
    // different OTPs into BTCache (and into pendingLaunch).
    if (autoLoginAbortRef.current) {
      autoLoginAbortRef.current.abort();
    }

    console.log("Found stored access token, attempting auto-login...");
    setAutoLoginStatus("checking");

    // Abort after 15 s so the spinner never gets stuck when the server is
    // unreachable and Tauri's HTTP client has no built-in connect timeout.
    const controller = new AbortController();
    autoLoginAbortRef.current = controller;
    const timeoutId = setTimeout(() => controller.abort(), 15_000);
    try {
      const result = await login({
        accessToken: storedAccessToken,
        signal: controller.signal,
      });
      if (result === true) {
        setAutoLoginStatus("succeeded");
      } else {
        if (result === false) {
          // Server explicitly rejected the token (expired / invalid) — discard it.
          localStorage.removeItem("accessToken");
        }
        // "network_error": server is offline — keep the token so we can
        // auto-retry transparently when the server comes back online.
        console.log("Auto-login failed, result:", result);
        setAutoLoginStatus("failed");
      }
    } finally {
      clearTimeout(timeoutId);
      // Only clear the ref if this is still the active controller (a newer
      // call may have already replaced it).
      if (autoLoginAbortRef.current === controller) {
        autoLoginAbortRef.current = null;
      }
    }
  };

  const playNow = async () => {
    if (isLaunchingRef.current) return;
    isLaunchingRef.current = true;
    setError("");
    try {
      if (accountHome?.requiresDisplayName) {
        setError("Set your display name before launching the game.");
        return;
      }

      if (accountHome?.requiresEmailVerification) {
        setError("Verify your recovery email before entering the realm.");
        return;
      }

      if (isTauri) {
        if (!pendingLaunch) {
          setError("Logged in, but missing launch info. Please log in again.");
          return;
        }
        try {
          // The server stores the OTP in an in-memory cache with a 180 s TTL.
          // If the user sits on the main screen for longer than that without
          // launching, the OTP will have expired and the game will reject the
          // login.  Re-authenticate with the saved accessToken to get a fresh
          // OTP.  This is safe to do here because tryAutoLogin always finishes
          // within 15 s and there is never a concurrent /login request at the
          // point the user can interact with "Enter the Realm".
          //
          // 150 s threshold gives a 30 s buffer before the 180 s server TTL.
          const OTP_TTL_MS = 150_000;
          let launchInfo = pendingLaunch;
          if (Date.now() - pendingLaunch.loginTime > OTP_TTL_MS) {
            const storedAccessToken =
              localStorage.getItem("accessToken") ||
              (!isTauri ? await getBTToken() : undefined);
            if (!storedAccessToken) {
              setError("Session expired. Please log in again.");
              setState("ready to login");
              return;
            }
            try {
              const refreshed = await httpPost("login", {
                accessToken: storedAccessToken,
                version: versionRef.current || version,
                hwid,
              });
              if (refreshed.error) {
                localStorage.removeItem("accessToken");
                setError("Session expired. Please log in again.");
                setState("ready to login");
                return;
              }
              if (refreshed.otp) {
                launchInfo = {
                  ...pendingLaunch,
                  otpOrPassword: refreshed.otp.toString(),
                  serverAddress: refreshed.ip || pendingLaunch.serverAddress,
                  loginTime: Date.now(),
                };
                if (refreshed.accessToken && isTauri)
                  localStorage.setItem("accessToken", refreshed.accessToken);
                if (refreshed.token) {
                  setToken(refreshed.token);
                  await setAuthToken(refreshed.token);
                }
              }
            } catch {
              setError("Could not reach the server. Please try again.");
              return;
            }
          }

          const memEdits = await getMemEdits();
          const gamePath = await path.join(config.gamePath, "game1127.dll");
          const serverHostOrIp =
            launchInfo.serverAddress || CONFIG.SERVER_GAME_IP;
          const serverIp = await invoke<string>("resolve_hostname_to_ipv4", {
            host: serverHostOrIp,
          });
          const args: string[] = [
            gamePath,
            serverIp,
            launchInfo.username,
            launchInfo.otpOrPassword,
          ];
          if (launchInfo.createdCharacter) {
            args.push(launchInfo.createdCharacter);
            args.push((launchInfo.createdCharacterRealm ?? 0).toString());
          }
          if (
            isLinuxLauncher() &&
            (config.uiOptions?.linuxGameLaunchMode ?? "manual") === "manual"
          ) {
            setError(
              `Linux manual launch mode is waiting for DAoC. Start it with: ${buildManualLinuxCommand(args)}`,
            );
          }
          await invoke("run_command", {
            command: `connect.exe`,
            args,
            charSelectCombos: memEdits.charSelectCombos,
            classButtons: memEdits.classButtons,
          });
          setError("");
          // Keep the user logged in after the game closes.
          // run_command blocks until the game process exits, so we land here
          // when the user has quit the game — not when they first launched it.
          setState("logged in");
        } catch (e: any) {
          console.error("Can't run command", e);
          const message =
            typeof e === "string"
              ? e
              : e?.message || "Failed to start the game.";
          setError(
            message.includes("No Linux game runner found")
              ? "No Linux game runner found. Install umu-run or wine, or set BT_LAUNCHER_GAME_RUNNER."
              : message,
          );
        }
      } else {
        if (redirectUrl) {
          navigate(redirectUrl);
        }
      }
    } finally {
      isLaunchingRef.current = false;
    }
  };

  const handleKeyDown = (e: React.KeyboardEvent) => {
    if (e.key === "Enter") {
      if (autoLoginStatus !== "checking") {
        login().then((ok) => {
          if (ok === true) setAutoLoginStatus("succeeded");
        });
      }
    }
  };

  const refreshAccountHome = useCallback(async () => {
    try {
      const response = await httpGet(`account/home`);
      if (response?.success && response.accountHome) {
        setAccountHome(response.accountHome as LauncherAccountHome);
        return { success: true, accountHome: response.accountHome };
      }

      return {
        success: false,
        error: response?.error || "Failed to refresh account data.",
      };
    } catch (e) {
      console.error("Failed to refresh account home", e);
      return { success: false, error: "Failed to refresh account data." };
    }
  }, []);

  // Refresh account home whenever the server pushes an AccountHomeUpdate (Type 18).
  useListen("accounthomeupdate", refreshAccountHome);

  const updateDisplayName = async (displayName: string) => {
    try {
      const response = await httpPost(`account/display-name`, { displayName });
      if (response?.success) {
        applyAccountHome(response);
        return { success: true };
      }

      return {
        success: false,
        error: response?.error || "Failed to update display name.",
      };
    } catch (e) {
      console.error("Failed to update display name", e);
      return { success: false, error: "Failed to update display name." };
    }
  };

  const startEmailVerification = async (
    email: string,
  ): Promise<RecoveryActionResponse> => {
    try {
      const response = await httpPost(`account/email/start-verification`, {
        email,
      });
      if (response?.success) {
        applyAccountHome(response);
        return {
          success: true,
          cooldownSeconds: response?.cooldownSeconds as number | undefined,
          maskedEmail: response?.maskedEmail as string | undefined,
        };
      }

      return {
        success: false,
        error: response?.error || "Failed to send verification email.",
        cooldownSeconds: response?.cooldownSeconds as number | undefined,
        maskedEmail: response?.maskedEmail as string | undefined,
      };
    } catch (e) {
      console.error("Failed to start email verification", e);
      return { success: false, error: "Failed to send verification email." };
    }
  };

  const confirmEmailVerification = async (code: string) => {
    try {
      const response = await httpPost(`account/email/confirm-verification`, {
        code,
      });
      if (response?.success) {
        applyAccountHome(response);
        return { success: true };
      }

      return {
        success: false,
        error: response?.error || "Failed to verify email.",
      };
    } catch (e) {
      console.error("Failed to confirm email verification", e);
      return { success: false, error: "Failed to verify email." };
    }
  };

  const requestPasswordReset = async (
    identifier: string,
  ): Promise<RecoveryActionResponse> => {
    try {
      const response = await httpPost(`forgot-password/request`, {
        identifier,
      });
      return {
        success: !!response?.success,
        error: response?.error || "",
        cooldownSeconds: response?.cooldownSeconds as number | undefined,
      };
    } catch (e) {
      console.error("Failed to request password reset", e);
      return { success: false, error: "Failed to request password reset." };
    }
  };

  const confirmPasswordReset = async (
    identifier: string,
    code: string,
    newPassword: string,
  ) => {
    try {
      const response = await httpPost(`forgot-password/confirm`, {
        identifier,
        code,
        newPassword,
      });
      return {
        success: !!response?.success,
        error: response?.error || "",
      };
    } catch (e) {
      console.error("Failed to confirm password reset", e);
      return { success: false, error: "Failed to reset password." };
    }
  };

  const respondToFriendRequest = async (
    requestId: string,
    action: "accept" | "decline",
  ) => {
    try {
      const response = await httpPost(`account/friends/respond`, {
        requestId,
        action,
      });

      if (response?.success) {
        applyAccountHome(response);
        return {
          success: true,
          message: response?.message as string | undefined,
        };
      }

      return {
        success: false,
        error: response?.error || "Failed to update friend request.",
      };
    } catch (e) {
      console.error("Failed to respond to friend request", e);
      return {
        success: false,
        error: "Failed to update friend request.",
      };
    }
  };

  const sendFriendRequest = async (targetIdentifier: string) => {
    try {
      const response = await httpPost(`account/friends/request`, {
        targetIdentifier,
      });

      if (response?.success) {
        applyAccountHome(response);
        return {
          success: true,
          message: response?.message as string | undefined,
        };
      }

      return {
        success: false,
        error: response?.error || "Failed to send friend request.",
      };
    } catch (e) {
      console.error("Failed to send friend request", e);
      return {
        success: false,
        error: "Failed to send friend request.",
      };
    }
  };

  const updateStatus = async (statusText: string) => {
    try {
      const response = await httpPost(`account/status`, {
        statusText,
      });

      if (response?.success) {
        applyAccountHome(response);
        return { success: true };
      }

      return {
        success: false,
        error: response?.error || "Failed to update status.",
      };
    } catch (e) {
      console.error("Failed to update status", e);
      return { success: false, error: "Failed to update status." };
    }
  };

  const updatePrivacyMode = async (privacyMode: boolean) => {
    try {
      const response = await httpPost(`account/privacy`, {
        privacyMode,
      });

      if (response?.success) {
        applyAccountHome(response);
        return { success: true };
      }

      return {
        success: false,
        error: response?.error || "Failed to update privacy mode.",
      };
    } catch (e) {
      console.error("Failed to update privacy mode", e);
      return { success: false, error: "Failed to update privacy mode." };
    }
  };

  const setFriendFavorite = async (friendId: string, isFavorite: boolean) => {
    try {
      const response = await httpPost(`account/friends/favourite`, {
        friendId,
        isFavorite,
      });

      if (response?.success) {
        applyAccountHome(response);
        return { success: true };
      }

      return {
        success: false,
        error: response?.error || "Failed to update favorite state.",
      };
    } catch (e) {
      console.error("Failed to update favorite state", e);
      return { success: false, error: "Failed to update favorite state." };
    }
  };

  const removeFriend = async (accountName: string) => {
    try {
      const response = await httpPost(`account/friends/remove`, {
        targetIdentifier: accountName,
      });

      if (response?.success) {
        applyAccountHome(response);
        return { success: true };
      }

      return {
        success: false,
        error: response?.error || "Failed to remove friend.",
      };
    } catch (e) {
      console.error("Failed to remove friend", e);
      return { success: false, error: "Failed to remove friend." };
    }
  };

  const setCharacterPage = async (page: 1 | 2) => {
    try {
      const response = await httpPost(`account/character-page`, { page });

      if (response?.success) {
        const updatedPage: 1 | 2 = (response.characterPage as 1 | 2) ?? page;
        setAccountHome((prev) =>
          prev ? { ...prev, characterPage: updatedPage } : prev,
        );
        return { success: true };
      }

      return {
        success: false,
        error: response?.error || "Failed to set character page.",
      };
    } catch (e) {
      console.error("Failed to set character page", e);
      return { success: false, error: "Failed to set character page." };
    }
  };

  return {
    details,
    setDetails,
    error,
    setError,
    autoLoginStatus,
    setAutoLoginStatus,
    pendingLaunch,
    hwid,
    accountHome,
    setHWID,
    setUsername,
    setPassword,
    login,
    tryAutoLogin,
    playNow,
    refreshAccountHome,
    updateDisplayName,
    startEmailVerification,
    confirmEmailVerification,
    requestPasswordReset,
    confirmPasswordReset,
    updateStatus,
    updatePrivacyMode,
    setFriendFavorite,
    sendFriendRequest,
    respondToFriendRequest,
    removeFriend,
    setCharacterPage,
    handleKeyDown,
    shouldSuppressErrorMessage,
  };
}
