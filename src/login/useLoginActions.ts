import { useState, useCallback, useRef } from "react";
import { useListen } from "../hooks/useListen";
import { invoke } from "@tauri-apps/api/core";
import { getVersion } from "@tauri-apps/api/app";
import {
  error as tauriLogError,
  info as tauriLogInfo,
  warn as tauriLogWarn,
} from "@tauri-apps/plugin-log";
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
import {
  stripLauncherDevSuffix,
  validateLauncherUsername,
} from "./usernameValidation";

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

const safeLogValue = (value: unknown) => {
  try {
    return JSON.stringify(value);
  } catch {
    return String(value);
  }
};

const linuxLogInfo = (message: string, details?: Record<string, unknown>) => {
  if (!isTauri || !isLinuxLauncher()) return;
  const line = details
    ? `[Login] ${message} ${safeLogValue(details)}`
    : `[Login] ${message}`;
  console.info(line);
  void tauriLogInfo(line).catch(() => undefined);
};

const linuxLogWarn = (message: string, details?: Record<string, unknown>) => {
  if (!isTauri || !isLinuxLauncher()) return;
  const line = details
    ? `[Login] ${message} ${safeLogValue(details)}`
    : `[Login] ${message}`;
  console.warn(line);
  void tauriLogWarn(line).catch(() => undefined);
};

const linuxLogError = (message: string, details?: Record<string, unknown>) => {
  if (!isTauri || !isLinuxLauncher()) return;
  const line = details
    ? `[Login] ${message} ${safeLogValue(details)}`
    : `[Login] ${message}`;
  console.error(line);
  void tauriLogError(line).catch(() => undefined);
};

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
    config.devOptions.localServer = username.endsWith("_dev");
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
    linuxLogInfo("login requested", {
      mode: accessTokenParam ? "accessToken" : "credentials",
      username: accessTokenParam
        ? "<access-token-login>"
        : stripLauncherDevSuffix(details.username),
      launcherVersion: versionRef.current || version || "<pending>",
      hwidSet: Boolean(hwid),
      signalProvided: Boolean(signal),
    });

    // If the user is manually logging in with credentials, cancel any
    // in-flight tryAutoLogin immediately — it may hold a stale accessToken
    // that would race with this request and corrupt BTCache.
    if (!accessTokenParam && autoLoginAbortRef.current) {
      autoLoginAbortRef.current.abort();
      autoLoginAbortRef.current = null;
    }

    if (!accessTokenParam) {
      const usernameError = validateLauncherUsername(details.username);
      if (usernameError) {
        linuxLogWarn("login blocked by username validation", {
          username: details.username,
          error: usernameError,
        });
        setError(usernameError);
        return false;
      }
      if (!details.password) {
        linuxLogWarn("login blocked because password is empty", {
          username: details.username,
        });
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
        requestBody.username = stripLauncherDevSuffix(details.username);
        requestBody.password = details.password;
      }

      linuxLogInfo("posting login request", {
        endpoint: "login",
        mode: accessTokenParam ? "accessToken" : "credentials",
        version: ver,
        username: accessTokenParam
          ? "<access-token-login>"
          : stripLauncherDevSuffix(details.username),
        passwordLength: accessTokenParam ? 0 : details.password.length,
        accessTokenLength: accessTokenParam?.length ?? 0,
        hwidSet: Boolean(hwid),
      });
      const response = await httpPost(`login`, requestBody, { signal });
      console.log("response", response);
      let data = response;
      console.log("data", data);

      if (data.error) {
        const errMsg =
          typeof data.error === "string" ? data.error : String(data.error);
        linuxLogWarn("login response contained error", {
          mode: accessTokenParam ? "accessToken" : "credentials",
          error: errMsg,
          suppressed: shouldSuppressErrorMessage(errMsg),
        });
        if (!shouldSuppressErrorMessage(errMsg)) {
          setError(errMsg);
        }
        return false;
      } else {
        const token = data.token;
        applyAccountHome(data);
        setToken(token);
        console.debug(`got token ${token}`);
        linuxLogInfo("login succeeded", {
          mode: accessTokenParam ? "accessToken" : "credentials",
          tokenLength: typeof token === "string" ? token.length : 0,
          accessTokenReturned: Boolean(data.accessToken),
          otpReturned: Boolean(data.otp),
          serverIpReturned: Boolean(data.ip),
          createdCharacter: data.createdCharacter || "",
          createdCharacterRealm: data.createdCharacterRealm ?? null,
          requiresDisplayName: Boolean(data.accountHome?.requiresDisplayName),
          requiresEmailVerification: Boolean(
            data.accountHome?.requiresEmailVerification,
          ),
        });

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
          linuxLogInfo("connecting websocket", {
            tokenLength: typeof token === "string" ? token.length : 0,
          });
          await websocketService.connect(token);
          lastMsg = "connected to websocket";
          linuxLogInfo("websocket connected");
        } catch (error) {
          console.error("Failed to connect to websocket:", error);
          linuxLogError("websocket connection failed", {
            error: error instanceof Error ? error.message : String(error),
          });
          setError(
            "Failed to connect to game server. Run the launcher as administrator.",
          );
          return false;
        }

        try {
          linuxLogInfo("connecting SignalR");
          await signalRService.connect(token);
          linuxLogInfo("SignalR connected");
        } catch (error) {
          console.warn("Failed to connect to SignalR:", error);
          linuxLogWarn("SignalR connection failed", {
            error: error instanceof Error ? error.message : String(error),
          });
        }

        setState("logged in");

        if (redirectUrl) {
          navigate(redirectUrl);
        }

        setPendingLaunch({
          username:
            (accessTokenParam ? data.username : undefined) ||
            stripLauncherDevSuffix(details.username),
          otpOrPassword: data.otp ? data.otp.toString() : details.password,
          serverAddress: data.ip || CONFIG.SERVER_GAME_IP,
          createdCharacter: data.createdCharacter,
          createdCharacterRealm: data.createdCharacterRealm,
          loginTime: Date.now(),
        });
        linuxLogInfo("pending launch details prepared", {
          username:
            (accessTokenParam ? data.username : undefined) ||
            stripLauncherDevSuffix(details.username),
          otpOrPasswordLength: data.otp
            ? data.otp.toString().length
            : details.password.length,
          serverAddress: data.ip || CONFIG.SERVER_GAME_IP,
          createdCharacter: data.createdCharacter || "",
          createdCharacterRealm: data.createdCharacterRealm ?? null,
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
      linuxLogError("login request failed", {
        mode: accessTokenParam ? "accessToken" : "credentials",
        lastStep: lastMsg,
        error: e instanceof Error ? e.message : String(e),
        name: e?.name,
      });
      return "network_error";
    }
    return "network_error";
  };

  const tryAutoLogin = async () => {
    const storedAccessToken =
      localStorage.getItem("accessToken") ||
      (!isTauri ? await getBTToken() : undefined);
    if (!storedAccessToken) {
      linuxLogInfo("auto-login skipped; no stored access token");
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
    linuxLogInfo("auto-login starting", {
      storedAccessTokenLength: storedAccessToken.length,
    });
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
        linuxLogInfo("auto-login succeeded");
        setAutoLoginStatus("succeeded");
      } else {
        if (result === false) {
          // Server explicitly rejected the token (expired / invalid) — discard it.
          localStorage.removeItem("accessToken");
        }
        // "network_error": server is offline — keep the token so we can
        // auto-retry transparently when the server comes back online.
        console.log("Auto-login failed, result:", result);
        linuxLogWarn("auto-login failed", { result });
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
    linuxLogInfo("playNow requested", {
      launchMode: config.uiOptions?.linuxGameLaunchMode ?? "manual",
      customCommandSet: Boolean(
        config.uiOptions?.linuxGameCustomCommand?.trim(),
      ),
      gamePath: config.gamePath,
      pendingLaunchSet: Boolean(pendingLaunch),
    });
    try {
      if (accountHome?.requiresDisplayName) {
        linuxLogWarn("playNow blocked; display name required");
        setError("Set your display name before launching the game.");
        return;
      }

      if (accountHome?.requiresEmailVerification) {
        linuxLogWarn("playNow blocked; email verification required");
        setError("Verify your recovery email before entering the realm.");
        return;
      }

      if (isTauri) {
        if (!pendingLaunch) {
          linuxLogError("playNow blocked; pending launch info missing");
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
            linuxLogInfo("pending launch OTP is stale; refreshing login", {
              ageMs: Date.now() - pendingLaunch.loginTime,
            });
            const storedAccessToken =
              localStorage.getItem("accessToken") ||
              (!isTauri ? await getBTToken() : undefined);
            if (!storedAccessToken) {
              linuxLogWarn("OTP refresh failed; no stored access token");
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
                linuxLogWarn("OTP refresh response contained error", {
                  error:
                    typeof refreshed.error === "string"
                      ? refreshed.error
                      : String(refreshed.error),
                });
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
                linuxLogInfo("OTP refresh succeeded", {
                  otpLength: refreshed.otp.toString().length,
                  serverAddress: refreshed.ip || pendingLaunch.serverAddress,
                  tokenReturned: Boolean(refreshed.token),
                  accessTokenReturned: Boolean(refreshed.accessToken),
                });
              }
            } catch (error) {
              linuxLogError("OTP refresh failed", {
                error: error instanceof Error ? error.message : String(error),
              });
              setError("Could not reach the server. Please try again.");
              return;
            }
          }

          linuxLogInfo("fetching memory patch offsets");
          const memEdits = await getMemEdits();
          const gamePath = await path.join(config.gamePath, "game1127.dll");
          const serverHostOrIp =
            launchInfo.serverAddress || CONFIG.SERVER_GAME_IP;
          linuxLogInfo("resolving game server host", { serverHostOrIp });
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
          linuxLogInfo("launch args prepared", {
            gamePath,
            serverHostOrIp,
            serverIp,
            username: launchInfo.username,
            secretLength: launchInfo.otpOrPassword.length,
            argCount: args.length,
            charSelectPatchCount: memEdits.charSelectCombos?.length ?? 0,
            classButtonPatchCount: memEdits.classButtons?.length ?? 0,
            createdCharacter: launchInfo.createdCharacter || "",
            createdCharacterRealm: launchInfo.createdCharacterRealm ?? null,
          });
          if (
            isLinuxLauncher() &&
            (config.uiOptions?.linuxGameLaunchMode ?? "manual") === "manual"
          ) {
            linuxLogInfo("manual Linux launch mode waiting for external game", {
              commandPreview: buildManualLinuxCommand([
                gamePath,
                serverIp,
                launchInfo.username,
                "<password-or-otp-redacted>",
                ...(launchInfo.createdCharacter
                  ? [
                      launchInfo.createdCharacter,
                      (launchInfo.createdCharacterRealm ?? 0).toString(),
                    ]
                  : []),
              ]),
            });
            setError(
              `Linux manual launch mode is waiting for DAoC. Start it with: ${buildManualLinuxCommand(args)}`,
            );
          }
          linuxLogInfo("invoking native run_command", {
            command: "connect.exe",
            launchMode: config.uiOptions?.linuxGameLaunchMode ?? "manual",
            customCommandSet: Boolean(
              config.uiOptions?.linuxGameCustomCommand?.trim(),
            ),
          });
          await invoke("run_command", {
            command: `connect.exe`,
            args,
            charSelectCombos: memEdits.charSelectCombos,
            classButtons: memEdits.classButtons,
          });
          linuxLogInfo("native run_command completed");
          setError("");
          // Keep the user logged in after the game closes.
          // run_command blocks until the game process exits, so we land here
          // when the user has quit the game — not when they first launched it.
          setState("logged in");
        } catch (e: any) {
          console.error("Can't run command", e);
          linuxLogError("playNow launch failed", {
            error: e instanceof Error ? e.message : String(e),
          });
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
