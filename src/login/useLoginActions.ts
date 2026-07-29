import { useState, useCallback, useEffect, useRef } from "react";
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
import { waitForBtuiMenuOnLoginEnabled } from "../services/btuiMenuOnLogin";
import { websocketService } from "../services/websocketService";
import { openWindow } from "../websockets/handlers/OpenWindowHandler";
import {
  hasEnabledFloatingUiAppearance,
  normalizeFloatingUiAppearanceMap,
  readFloatingUiEnabled,
} from "../btui/floating-ui/settings";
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

export interface LauncherQueueSnapshot {
  queueEnabled: boolean;
  inQueue: boolean;
  readyToEnter: boolean;
  position: number;
  waitingCount: number;
  activeLoginAdmissions: number;
  loginAdmissionCapacity: number;
  activeClients: number;
  capacity: number;
  grantExpiresAtUtc: string | null;
}

export type LauncherQueueFlowState =
  | "idle"
  | "requesting_queue"
  | "queued"
  | "ready_to_enter"
  | "launching"
  | "game_started";

export interface LauncherQueueState {
  flowState: LauncherQueueFlowState;
  snapshot: LauncherQueueSnapshot | null;
  error: string;
  wasQueued: boolean;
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

const QUEUE_SIGNALR_FALLBACK_DELAY_MS = 20_000;
const QUEUE_DISCONNECTED_POLL_INTERVAL_MS = 15_000;
const QUEUE_REFRESH_AFTER_FAILURE_MS = 1_500;
const QUEUE_GRANT_EXPIRY_GRACE_MS = 50;
const GAME_START_CONFIRMATION_TIMEOUT_MS = 30_000;

type QueueSnapshotSource =
  | "login_response"
  | "enter_response"
  | "signalr"
  | "poll";

type QueueSnapshotApplyOptions = {
  signalRGeneration?: number;
  requestId?: number;
};

const readQueueField = (payload: any, camelName: string, pascalName: string) =>
  payload?.[camelName] ?? payload?.[pascalName];

function normalizeQueueSnapshot(payload: any): LauncherQueueSnapshot | null {
  if (!payload || typeof payload !== "object") {
    return null;
  }

  const queueEnabled = readQueueField(payload, "queueEnabled", "QueueEnabled");
  const inQueue = readQueueField(payload, "inQueue", "InQueue");
  const readyToEnter = readQueueField(payload, "readyToEnter", "ReadyToEnter");
  const position = readQueueField(payload, "position", "Position");

  if (
    typeof queueEnabled !== "boolean" ||
    typeof inQueue !== "boolean" ||
    typeof readyToEnter !== "boolean" ||
    typeof position !== "number" ||
    !Number.isFinite(position)
  ) {
    return null;
  }

  const numberField = (camelName: string, pascalName: string) => {
    const value = Number(readQueueField(payload, camelName, pascalName) ?? 0);
    return Number.isFinite(value) ? value : 0;
  };

  const expiry = readQueueField(
    payload,
    "grantExpiresAtUtc",
    "GrantExpiresAtUtc",
  );

  return {
    queueEnabled,
    inQueue,
    readyToEnter,
    position,
    waitingCount: numberField("waitingCount", "WaitingCount"),
    activeLoginAdmissions: numberField(
      "activeLoginAdmissions",
      "ActiveLoginAdmissions",
    ),
    loginAdmissionCapacity: numberField(
      "loginAdmissionCapacity",
      "LoginAdmissionCapacity",
    ),
    activeClients: numberField("activeClients", "ActiveClients"),
    capacity: numberField("capacity", "Capacity"),
    grantExpiresAtUtc:
      typeof expiry === "string" && expiry.trim().length > 0 ? expiry : null,
  };
}

function extractQueueSnapshot(payload: any): LauncherQueueSnapshot | null {
  return (
    normalizeQueueSnapshot(
      payload?.queue ??
        payload?.Queue ??
        payload?.queueSnapshot ??
        payload?.QueueSnapshot ??
        payload?.queueState ??
        payload?.QueueState,
    ) ?? normalizeQueueSnapshot(payload)
  );
}

function queueGrantIsExpired(
  snapshot: LauncherQueueSnapshot,
  now = Date.now(),
): boolean {
  if (!snapshot.readyToEnter || !snapshot.grantExpiresAtUtc) {
    return false;
  }

  const expiresAt = Date.parse(snapshot.grantExpiresAtUtc);
  return !Number.isFinite(expiresAt) || expiresAt <= now;
}

function queueSnapshotAllowsGameLogin(
  snapshot: LauncherQueueSnapshot | null,
): boolean {
  return Boolean(
    snapshot &&
      !snapshot.inQueue &&
      snapshot.position === 0 &&
      snapshot.readyToEnter &&
      !queueGrantIsExpired(snapshot),
  );
}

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
  const [queueState, setQueueState] = useState<LauncherQueueState>({
    flowState: "idle",
    snapshot: null,
    error: "",
    wasQueued: false,
  });
  const isLaunchingRef = useRef(false);
  const autoLoginAbortRef = useRef<AbortController | null>(null);
  const queueStateRef = useRef(queueState);
  const queueAttemptRef = useRef(0);
  const queueAttemptActiveRef = useRef(false);
  const queueEnterInFlightRef = useRef(false);
  const queueLeaveInFlightRef = useRef(false);
  const queueReadyNotificationSentRef = useRef(false);
  const queueMountedRef = useRef(true);
  const queuePollTimerRef = useRef<ReturnType<typeof setTimeout> | null>(null);
  const queueRecoveryTimerRef = useRef<ReturnType<typeof setTimeout> | null>(
    null,
  );
  const launchUiTimersRef = useRef<Set<ReturnType<typeof setTimeout>>>(
    new Set(),
  );
  const queueGrantExpiryTimerRef = useRef<ReturnType<typeof setTimeout> | null>(
    null,
  );
  const queueEnterAbortRef = useRef<AbortController | null>(null);
  const queuePollAbortRef = useRef<AbortController | null>(null);
  const queueEnterPromiseRef = useRef<Promise<void> | null>(null);
  const queuePollRequestRef = useRef(0);
  const queueSignalRGenerationRef = useRef(0);
  const queueLastSignalRUpdateAtRef = useRef(0);
  const queueRefreshRef = useRef<((reason: string) => void) | null>(null);
  const launchSequenceRef = useRef(0);
  const gameStartedRef = useRef(false);
  const gameStartedWaitersRef = useRef<Set<(started: boolean) => void>>(
    new Set(),
  );

  const [autoLoginStatus, setAutoLoginStatus] = useState<
    "checking" | "failed" | "succeeded"
  >("checking");

  const [pendingLaunch, setPendingLaunch] = useState<null | {
    username: string;
    otpOrPassword: string;
    serverAddress?: string;
    createdCharacter?: string;
    createdCharacterRealm?: number;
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

  useEffect(() => {
    queueStateRef.current = queueState;
  }, [queueState]);

  const shouldSuppressErrorMessage = (message: string) =>
    message.trim().toLowerCase() === "invalid access token";

  const setQueueStateSafe = useCallback(
    (
      next:
        | LauncherQueueState
        | ((current: LauncherQueueState) => LauncherQueueState),
    ) => {
      if (!queueMountedRef.current) {
        return;
      }
      const resolved =
        typeof next === "function" ? next(queueStateRef.current) : next;
      queueStateRef.current = resolved;
      setQueueState(resolved);
    },
    [],
  );

  const logQueueEvent = useCallback(
    (message: string, details?: Record<string, unknown>) => {
      console.info("[Queue]", message, details ?? {});
      linuxLogInfo(`queue ${message}`, details);
    },
    [],
  );

  const focusLauncherForQueueReady = useCallback(async () => {
    if (!isTauri) {
      return;
    }

    try {
      await invoke("focus_launcher_window");
      linuxLogInfo("queue ready launcher focus requested");
    } catch (error) {
      console.warn("[Queue] launcher focus failed", error);
    }
  }, []);

  const notifyQueueReady = useCallback(async () => {
    if (!isTauri) {
      return;
    }

    try {
      await invoke("show_queue_ready_notification");
      linuxLogInfo("queue ready notification requested");
    } catch (error) {
      console.warn("[Queue] queue ready notification failed", error);
      linuxLogWarn("queue ready notification failed", {
        error: error instanceof Error ? error.message : String(error),
      });
    }
  }, []);

  const clearQueueTimersAndRequests = useCallback(() => {
    if (queuePollTimerRef.current) {
      clearTimeout(queuePollTimerRef.current);
      queuePollTimerRef.current = null;
    }
    if (queueGrantExpiryTimerRef.current) {
      clearTimeout(queueGrantExpiryTimerRef.current);
      queueGrantExpiryTimerRef.current = null;
    }
    if (queueRecoveryTimerRef.current) {
      clearTimeout(queueRecoveryTimerRef.current);
      queueRecoveryTimerRef.current = null;
    }
    for (const timer of launchUiTimersRef.current) {
      clearTimeout(timer);
    }
    launchUiTimersRef.current.clear();
    queueEnterAbortRef.current?.abort();
    queueEnterAbortRef.current = null;
    queuePollAbortRef.current?.abort();
    queuePollAbortRef.current = null;
    queueEnterInFlightRef.current = false;
    queueReadyNotificationSentRef.current = false;
  }, []);

  const clearQueueState = useCallback(
    (errorMessage = "") => {
      queueAttemptActiveRef.current = false;
      queueAttemptRef.current += 1;
      clearQueueTimersAndRequests();
      setQueueStateSafe({
        flowState: "idle",
        snapshot: null,
        error: errorMessage,
        wasQueued: false,
      });
    },
    [clearQueueTimersAndRequests, setQueueStateSafe],
  );

  const isQueueFlowActive = useCallback((state: LauncherQueueState) => {
    return (
      state.flowState === "requesting_queue" ||
      state.flowState === "queued" ||
      state.flowState === "ready_to_enter" ||
      state.flowState === "launching" ||
      state.flowState === "game_started" ||
      Boolean(state.snapshot?.inQueue) ||
      Boolean(state.snapshot?.readyToEnter) ||
      state.wasQueued
    );
  }, []);

  const scheduleQueuePoll = useCallback(
    (delayMs?: number) => {
      if (queuePollTimerRef.current) {
        clearTimeout(queuePollTimerRef.current);
        queuePollTimerRef.current = null;
      }

      const state = queueStateRef.current;
      if (
        !queueMountedRef.current ||
        !queueAttemptActiveRef.current ||
        state.flowState === "launching" ||
        state.flowState === "game_started" ||
        !isQueueFlowActive(state) ||
        (state.flowState !== "queued" &&
          state.flowState !== "requesting_queue" &&
          !state.snapshot?.inQueue &&
          !(state.snapshot?.position && state.snapshot.position > 0))
      ) {
        return;
      }

      const connected = signalRService.isConnected();
      const defaultDelay = connected
        ? QUEUE_SIGNALR_FALLBACK_DELAY_MS
        : QUEUE_DISCONNECTED_POLL_INTERVAL_MS;

      queuePollTimerRef.current = setTimeout(() => {
        queuePollTimerRef.current = null;
        const current = queueStateRef.current;
        if (
          !queueMountedRef.current ||
          !queueAttemptActiveRef.current ||
          current.flowState === "launching" ||
          current.flowState === "game_started"
        ) {
          return;
        }

        // SignalR remains the primary source. A request is sent only when the
        // connection is unavailable or the connection has been quiet for a
        // reasonable interval.
        const signalRQuiet =
          queueLastSignalRUpdateAtRef.current === 0 ||
          Date.now() - queueLastSignalRUpdateAtRef.current >=
            QUEUE_SIGNALR_FALLBACK_DELAY_MS;
        if (!signalRService.isConnected() || signalRQuiet) {
          queueRefreshRef.current?.("poll_fallback");
        } else {
          scheduleQueuePoll(QUEUE_SIGNALR_FALLBACK_DELAY_MS);
        }
      }, delayMs ?? defaultDelay);
    },
    [isQueueFlowActive],
  );

  const armGrantExpiryTimer = useCallback(
    (snapshot: LauncherQueueSnapshot) => {
      if (queueGrantExpiryTimerRef.current) {
        clearTimeout(queueGrantExpiryTimerRef.current);
        queueGrantExpiryTimerRef.current = null;
      }

      if (
        !snapshot.readyToEnter ||
        !snapshot.grantExpiresAtUtc ||
        !Number.isFinite(Date.parse(snapshot.grantExpiresAtUtc))
      ) {
        return;
      }

      const expiresIn =
        Date.parse(snapshot.grantExpiresAtUtc) -
        Date.now() +
        QUEUE_GRANT_EXPIRY_GRACE_MS;
      queueGrantExpiryTimerRef.current = setTimeout(
        () => {
          queueGrantExpiryTimerRef.current = null;
          const current = queueStateRef.current;
          if (
            !queueMountedRef.current ||
            current.flowState === "launching" ||
            current.flowState === "game_started" ||
            current.snapshot?.grantExpiresAtUtc !== snapshot.grantExpiresAtUtc
          ) {
            return;
          }

          queueReadyNotificationSentRef.current = false;
          setQueueStateSafe((state) => ({
            ...state,
            flowState: "requesting_queue",
            error: "",
          }));
          scheduleQueuePoll(QUEUE_REFRESH_AFTER_FAILURE_MS);
        },
        Math.max(0, expiresIn),
      );
    },
    [scheduleQueuePoll, setQueueStateSafe],
  );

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

  const getMemEdits = useCallback(async () => {
    const response = await httpGet(`char-select-mempatches`);
    console.log("getMemEdits", response);
    return {
      charSelectCombos: response.charSelectCombos,
      classButtons: response.classButtons,
    };
  }, []);

  const login = async (opts?: {
    accessToken?: string;
    signal?: AbortSignal;
  }): Promise<true | false | "network_error"> => {
    const accessTokenParam = opts?.accessToken;
    const signal = opts?.signal;
    const loginSignalRGeneration = queueSignalRGenerationRef.current;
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

    let lastMsg = "";
    try {
      lastMsg = "Logging into server";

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
      const data = response;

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
      }

      const token = data.token;
      applyAccountHome(data);
      setToken(token);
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
      }

      lastMsg = "Setting token";
      await setAuthToken(token);
      await refetch();

      lastMsg = "Connecting to websocket";
      try {
        linuxLogInfo("connecting websocket", {
          tokenLength: typeof token === "string" ? token.length : 0,
        });
        await websocketService.connect(token);
        linuxLogInfo("websocket connected");
      } catch (connectError) {
        console.error("Failed to connect to websocket:", connectError);
        linuxLogError("websocket connection failed", {
          error:
            connectError instanceof Error
              ? connectError.message
              : String(connectError),
        });
        // Queue admission has an HTTP fallback, and SignalR may reconnect
        // after login. Do not discard the authoritative login queue snapshot
        // merely because realtime transport is temporarily unavailable.
        linuxLogWarn("continuing login with queue polling fallback");
      }

      try {
        linuxLogInfo("connecting SignalR");
        await signalRService.connect(token);
        linuxLogInfo("SignalR connected");
      } catch (connectError) {
        console.warn("Failed to connect to SignalR:", connectError);
        linuxLogWarn("SignalR connection failed", {
          error:
            connectError instanceof Error
              ? connectError.message
              : String(connectError),
        });
      }

      const loginQueueSnapshot = extractQueueSnapshot(data);
      if (loginQueueSnapshot) {
        applyQueueSnapshot(loginQueueSnapshot, "login_response", undefined, {
          signalRGeneration: loginSignalRGeneration,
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
      if (isTauri) {
        const launcherAccountName =
          (accessTokenParam ? data.username : undefined) ||
          stripLauncherDevSuffix(details.username);
        try {
          await invoke("set_launcher_account_name", {
            accountName: launcherAccountName,
          });
        } catch (accountNameError) {
          console.warn(
            "Failed to update launcher account name for anti-macro monitoring",
            accountNameError,
          );
        }
      }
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
    } catch (e: any) {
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
  };

  const runLaunchSequence = useCallback(async () => {
    if (isLaunchingRef.current) return;

    const launchSnapshot = queueStateRef.current.snapshot;
    if (!queueSnapshotAllowsGameLogin(launchSnapshot)) {
      if (launchSnapshot && queueGrantIsExpired(launchSnapshot)) {
        setQueueStateSafe((current) => ({
          ...current,
          flowState: "requesting_queue",
          error: "",
        }));
        scheduleQueuePoll(QUEUE_REFRESH_AFTER_FAILURE_MS);
      }
      return;
    }

    const launchSequenceId = ++launchSequenceRef.current;
    isLaunchingRef.current = true;
    queueAttemptActiveRef.current = false;
    gameStartedRef.current = false;
    if (queuePollTimerRef.current) {
      clearTimeout(queuePollTimerRef.current);
      queuePollTimerRef.current = null;
    }
    if (queueGrantExpiryTimerRef.current) {
      clearTimeout(queueGrantExpiryTimerRef.current);
      queueGrantExpiryTimerRef.current = null;
    }
    setQueueStateSafe((current) => ({
      ...current,
      flowState: "launching",
      error: "",
    }));
    setError("");
    logQueueEvent("launch started", {
      launchMode: config.uiOptions?.linuxGameLaunchMode ?? "manual",
    });

    try {
      if (accountHome?.requiresDisplayName) {
        setError("Set your display name before launching the game.");
        clearQueueState("Set your display name before launching the game.");
        return;
      }

      //if (accountHome?.requiresEmailVerification) {
      //  setError("Verify your recovery email before entering the realm.");
      //  clearQueueState("Verify your recovery email before entering the realm.");
      //  return;
      //}

      if (isTauri) {
        if (!pendingLaunch) {
          setError("Logged in, but missing launch info. Please log in again.");
          clearQueueState(
            "Logged in, but missing launch info. Please log in again.",
          );
          return;
        }

        try {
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
              setError("Session expired. Please log in again.");
              clearQueueState("Session expired. Please log in again.");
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
                clearQueueState("Session expired. Please log in again.");
                setState("ready to login");
                return;
              }
              const refreshedQueueSnapshot = extractQueueSnapshot(refreshed);
              if (refreshedQueueSnapshot) {
                if (!queueSnapshotAllowsGameLogin(refreshedQueueSnapshot)) {
                  queueAttemptActiveRef.current = true;
                  setQueueStateSafe((current) => ({
                    ...current,
                    flowState: "requesting_queue",
                    snapshot: refreshedQueueSnapshot,
                    error: "",
                    wasQueued: true,
                  }));
                  throw new Error(
                    "Queue admission expired. Waiting for a new admission.",
                  );
                }
                setQueueStateSafe((current) => ({
                  ...current,
                  snapshot: refreshedQueueSnapshot,
                }));
                armGrantExpiryTimer(refreshedQueueSnapshot);
              }
              if (refreshed.otp) {
                launchInfo = {
                  ...pendingLaunch,
                  otpOrPassword: refreshed.otp.toString(),
                  serverAddress: refreshed.ip || pendingLaunch.serverAddress,
                  loginTime: Date.now(),
                };
                setPendingLaunch(launchInfo);
                if (refreshed.accessToken && isTauri) {
                  localStorage.setItem("accessToken", refreshed.accessToken);
                }
                if (refreshed.token) {
                  setToken(refreshed.token);
                  await setAuthToken(refreshed.token);
                }
              }
            } catch (refreshError) {
              if (
                refreshError instanceof Error &&
                refreshError.message.startsWith("Queue admission expired")
              ) {
                throw refreshError;
              }
              linuxLogError("OTP refresh failed", {
                error:
                  refreshError instanceof Error
                    ? refreshError.message
                    : String(refreshError),
              });
              setError("Could not reach the server. Please try again.");
              clearQueueState("Could not reach the server. Please try again.");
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

          // The grant may expire while local preparation is running. Do not
          // start the game from a grant that is no longer valid; the failure
          // path will request a fresh backend snapshot after its backoff.
          if (!queueSnapshotAllowsGameLogin(queueStateRef.current.snapshot)) {
            throw new Error(
              "Queue admission expired. Waiting for a new admission.",
            );
          }

          await invoke("run_command", {
            command: `connect.exe`,
            args,
            charSelectCombos: memEdits.charSelectCombos,
            classButtons: memEdits.classButtons,
          });

          if (!gameStartedRef.current) {
            const gameStarted = await new Promise<boolean>((resolve) => {
              const timeoutId = setTimeout(() => {
                gameStartedWaitersRef.current.delete(resolveStarted);
                resolve(false);
              }, GAME_START_CONFIRMATION_TIMEOUT_MS);
              const resolveStarted = (started: boolean) => {
                clearTimeout(timeoutId);
                gameStartedWaitersRef.current.delete(resolveStarted);
                resolve(started);
              };
              gameStartedWaitersRef.current.add(resolveStarted);
            });

            if (!gameStarted) {
              throw new Error(
                "The game login did not complete. Please try again.",
              );
            }
          }

          if (launchSequenceId !== launchSequenceRef.current) {
            return;
          }

          const ensureFloatingUiWindow = () => {
            if (
              !readFloatingUiEnabled() ||
              !hasEnabledFloatingUiAppearance(
                normalizeFloatingUiAppearanceMap(
                  config.uiOptions.floatingUiAppearance,
                ),
              )
            ) {
              return;
            }
            void signalRService
              .setWindowOpen("FloatingUI", true)
              .catch(() => {});
            void openWindow({ WindowName: "FloatingUI" }, undefined, {
              forceShow: true,
            });
          };
          ensureFloatingUiWindow();
          const floatingUiTimer = setTimeout(() => {
            launchUiTimersRef.current.delete(floatingUiTimer);
            ensureFloatingUiWindow();
          }, 1200);
          launchUiTimersRef.current.add(floatingUiTimer);
          const btMenuTimer = setTimeout(() => {
            launchUiTimersRef.current.delete(btMenuTimer);
            // The old launcher button may still exist from a prior session.
            // Always clear it before presenting the replacement BT menu.
            if (isTauri) {
              void invoke("hide_btui_window", {
                label: "minimenutoggle",
              }).catch(() => {});
            }
            // This timer can beat PlayerInfo to the punch, so wait for the
            // character's "Show BTUI Menu on login" preference rather than
            // opening a menu the user turned off.
            void waitForBtuiMenuOnLoginEnabled().then((menuEnabled) => {
              if (!menuEnabled) return;

              return openWindow({ WindowName: "BTMenu" }, undefined, {
                forceShow: true,
              });
            });
          }, 1200);
          launchUiTimersRef.current.add(btMenuTimer);
          setError("");
          setQueueStateSafe((current) => ({
            ...current,
            flowState: "game_started",
            error: "",
          }));
          setState("logged in");
        } catch (launchError: any) {
          console.error("Can't run command", launchError);
          const message =
            typeof launchError === "string"
              ? launchError
              : launchError?.message || "Failed to start the game.";
          const resolvedMessage = message.includes("No Linux game runner found")
            ? "No Linux game runner found. Install umu-run or wine, or set BT_LAUNCHER_GAME_RUNNER."
            : message;
          if (launchSequenceId === launchSequenceRef.current) {
            queueAttemptActiveRef.current = true;
            queueReadyNotificationSentRef.current = false;
            setError(resolvedMessage);
            setQueueStateSafe((current) => ({
              ...current,
              flowState: "requesting_queue",
              error: resolvedMessage,
              wasQueued: true,
            }));
            queueRecoveryTimerRef.current = setTimeout(() => {
              queueRecoveryTimerRef.current = null;
              if (launchSequenceId === launchSequenceRef.current) {
                queueRefreshRef.current?.("game_login_failed");
              }
            }, QUEUE_REFRESH_AFTER_FAILURE_MS);
          }
        }
      } else {
        setQueueStateSafe((current) => ({
          ...current,
          flowState: "game_started",
          error: "",
        }));
        if (redirectUrl) {
          navigate(redirectUrl);
        }
      }
    } finally {
      isLaunchingRef.current = false;
    }
  }, [
    accountHome,
    armGrantExpiryTimer,
    clearQueueState,
    config.gamePath,
    config.uiOptions?.linuxGameLaunchMode,
    getMemEdits,
    hwid,
    logQueueEvent,
    navigate,
    pendingLaunch,
    redirectUrl,
    setQueueStateSafe,
    scheduleQueuePoll,
    setState,
    setToken,
    version,
    versionRef,
  ]);

  const applyQueueSnapshot = useCallback(
    (
      rawSnapshot: LauncherQueueSnapshot,
      source: QueueSnapshotSource,
      attemptId?: number,
      options?: QueueSnapshotApplyOptions,
    ) => {
      const snapshot = normalizeQueueSnapshot(rawSnapshot);
      if (!snapshot) {
        console.warn("[Queue] ignoring malformed queue snapshot", {
          source,
          rawSnapshot,
        });
        return;
      }

      if (attemptId !== undefined && attemptId !== queueAttemptRef.current) {
        return;
      }

      if (
        options?.requestId !== undefined &&
        options.requestId !== queuePollRequestRef.current
      ) {
        return;
      }

      if (
        source !== "signalr" &&
        options?.signalRGeneration !== undefined &&
        options.signalRGeneration !== queueSignalRGenerationRef.current
      ) {
        console.info("[Queue] ignoring response superseded by SignalR", {
          source,
          signalRGeneration: options.signalRGeneration,
          currentSignalRGeneration: queueSignalRGenerationRef.current,
        });
        return;
      }

      if (
        isLaunchingRef.current ||
        queueStateRef.current.flowState === "launching" ||
        queueStateRef.current.flowState === "game_started"
      ) {
        console.info("[Queue] ignoring snapshot after launch started", {
          source,
          snapshot,
        });
        return;
      }

      const previousSnapshot = queueStateRef.current.snapshot;
      const nextWasQueued = Boolean(
        queueStateRef.current.wasQueued ||
          previousSnapshot?.inQueue ||
          previousSnapshot?.readyToEnter ||
          source === "enter_response" ||
          source === "poll",
      );

      // InQueue and Position are both waiting signals. Never turn a
      // contradictory "in queue, position 0" snapshot into a launch grant.
      if (snapshot.inQueue || snapshot.position > 0) {
        queueAttemptActiveRef.current = true;
        setError("");
        logQueueEvent(
          previousSnapshot?.position !== snapshot.position
            ? "position changed"
            : source === "signalr"
              ? "queue state updated"
              : "queue entered",
          {
            position: snapshot.position,
            waitingCount: snapshot.waitingCount,
            activeLoginAdmissions: snapshot.activeLoginAdmissions,
            loginAdmissionCapacity: snapshot.loginAdmissionCapacity,
          },
        );
        logQueueEvent(
          source === "signalr" && previousSnapshot == null
            ? "reconnect restored state"
            : "queue waiting",
        );
        setQueueStateSafe({
          flowState: "queued",
          snapshot,
          error: "",
          wasQueued: true,
        });
        armGrantExpiryTimer(snapshot);
        scheduleQueuePoll();
        return;
      }

      if (
        snapshot.readyToEnter &&
        snapshot.position === 0 &&
        !queueGrantIsExpired(snapshot)
      ) {
        queueAttemptActiveRef.current = true;
        setError("");
        const shouldNotifyQueueReady = !queueReadyNotificationSentRef.current;
        logQueueEvent("ready granted", {
          queueEnabled: snapshot.queueEnabled,
          inQueue: snapshot.inQueue,
          position: snapshot.position,
          grantExpiresAtUtc: snapshot.grantExpiresAtUtc,
          wasQueued: nextWasQueued,
        });
        setQueueStateSafe({
          flowState: "ready_to_enter",
          snapshot,
          error: "",
          wasQueued: nextWasQueued,
        });
        armGrantExpiryTimer(snapshot);
        if (shouldNotifyQueueReady) {
          queueReadyNotificationSentRef.current = true;
          void notifyQueueReady();
          void focusLauncherForQueueReady();
        }
        return;
      }

      if (snapshot.readyToEnter && queueGrantIsExpired(snapshot)) {
        queueAttemptActiveRef.current = true;
        queueReadyNotificationSentRef.current = false;
        setError("");
        setQueueStateSafe({
          flowState: "requesting_queue",
          snapshot,
          error: "",
          wasQueued: nextWasQueued,
        });
        scheduleQueuePoll(QUEUE_REFRESH_AFTER_FAILURE_MS);
        return;
      }

      // A backend snapshot that is not waiting and not ready is not a grant.
      // Keep the launcher out of the game-login path and let a live admission
      // request retry through the controlled fallback rather than guessing
      // from QueueEnabled, ActiveClients, or Capacity.
      if (queueAttemptActiveRef.current || nextWasQueued) {
        setError("");
        setQueueStateSafe({
          flowState: "requesting_queue",
          snapshot,
          error: "",
          wasQueued: nextWasQueued,
        });
        scheduleQueuePoll();
      } else {
        setQueueStateSafe({
          flowState: "idle",
          snapshot,
          error: "",
          wasQueued: false,
        });
      }
    },
    [
      armGrantExpiryTimer,
      focusLauncherForQueueReady,
      logQueueEvent,
      notifyQueueReady,
      scheduleQueuePoll,
      setError,
      setQueueStateSafe,
    ],
  );

  const refreshQueueSnapshot = useCallback(
    async (reason: string) => {
      const current = queueStateRef.current;
      if (
        !queueMountedRef.current ||
        !queueAttemptActiveRef.current ||
        queueLeaveInFlightRef.current ||
        queueEnterInFlightRef.current ||
        isLaunchingRef.current ||
        current.flowState === "game_started"
      ) {
        return;
      }

      const attemptId = queueAttemptRef.current;
      const requestId = ++queuePollRequestRef.current;
      const signalRGeneration = queueSignalRGenerationRef.current;
      const controller = new AbortController();
      queuePollAbortRef.current = controller;
      queueEnterInFlightRef.current = true;
      logQueueEvent("fallback snapshot requested", {
        reason,
        attemptId,
        requestId,
        signalRGeneration,
      });

      try {
        const response = await httpPost(
          "queue/enter",
          {},
          { signal: controller.signal },
        );
        if (
          !queueMountedRef.current ||
          attemptId !== queueAttemptRef.current ||
          requestId !== queuePollRequestRef.current
        ) {
          return;
        }

        const snapshot = extractQueueSnapshot(response);
        if (!snapshot) {
          setQueueStateSafe((state) => ({
            ...state,
            flowState: "requesting_queue",
            error: "",
          }));
          scheduleQueuePoll(QUEUE_DISCONNECTED_POLL_INTERVAL_MS);
          return;
        }

        applyQueueSnapshot(snapshot, "poll", attemptId, {
          signalRGeneration,
          requestId,
        });
      } catch (queueError) {
        if (!controller.signal.aborted && queueMountedRef.current) {
          console.warn("[Queue] fallback snapshot failed", queueError);
          setQueueStateSafe((state) => ({
            ...state,
            flowState: "requesting_queue",
            error: "",
          }));
          scheduleQueuePoll(QUEUE_DISCONNECTED_POLL_INTERVAL_MS);
        }
      } finally {
        if (queuePollAbortRef.current === controller) {
          queuePollAbortRef.current = null;
        }
        if (attemptId === queueAttemptRef.current) {
          queueEnterInFlightRef.current = false;
        }
      }
    },
    [applyQueueSnapshot, logQueueEvent, scheduleQueuePoll, setQueueStateSafe],
  );

  queueRefreshRef.current = refreshQueueSnapshot;

  const tryAutoLogin = async () => {
    const storedAccessToken =
      localStorage.getItem("accessToken") ||
      (!isTauri ? await getBTToken() : undefined);
    if (!storedAccessToken) {
      linuxLogInfo("auto-login skipped; no stored access token");
      setAutoLoginStatus("failed");
      return;
    }

    if (autoLoginAbortRef.current) {
      autoLoginAbortRef.current.abort();
    }

    linuxLogInfo("auto-login starting", {
      storedAccessTokenLength: storedAccessToken.length,
    });
    setAutoLoginStatus("checking");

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
          localStorage.removeItem("accessToken");
        }
        linuxLogWarn("auto-login failed", { result });
        setAutoLoginStatus("failed");
      }
    } finally {
      clearTimeout(timeoutId);
      if (autoLoginAbortRef.current === controller) {
        autoLoginAbortRef.current = null;
      }
    }
  };

  const playNow = async () => {
    const current = queueStateRef.current;
    if (current.flowState === "ready_to_enter") {
      if (queueSnapshotAllowsGameLogin(current.snapshot)) {
        void runLaunchSequence();
      } else if (current.snapshot && queueGrantIsExpired(current.snapshot)) {
        queueAttemptActiveRef.current = true;
        setQueueStateSafe((state) => ({
          ...state,
          flowState: "requesting_queue",
          error: "",
        }));
        scheduleQueuePoll(QUEUE_REFRESH_AFTER_FAILURE_MS);
      }
      return;
    }

    if (
      isLaunchingRef.current ||
      queueEnterInFlightRef.current ||
      current.flowState === "requesting_queue" ||
      current.flowState === "queued" ||
      current.flowState === "launching" ||
      current.flowState === "game_started"
    ) {
      return;
    }

    const attemptId = ++queueAttemptRef.current;
    queueAttemptActiveRef.current = true;
    queueEnterInFlightRef.current = true;
    const controller = new AbortController();
    queueEnterAbortRef.current = controller;
    setError("");
    setQueueStateSafe({
      flowState: "requesting_queue",
      snapshot: null,
      error: "",
      wasQueued: false,
    });
    logQueueEvent("enter requested", { attemptId });

    const enterRequest = (async () => {
      try {
        const signalRGeneration = queueSignalRGenerationRef.current;
        const response = await httpPost(
          "queue/enter",
          {},
          { signal: controller.signal },
        );
        if (attemptId !== queueAttemptRef.current) {
          return;
        }

        const snapshot = extractQueueSnapshot(response);
        if (!response?.success || !snapshot) {
          const message =
            response?.error || "Could not join the queue. Please try again.";
          setError(message);
          clearQueueState(message);
          return;
        }

        applyQueueSnapshot(snapshot, "enter_response", attemptId, {
          signalRGeneration,
        });
      } catch (queueError) {
        if (controller.signal.aborted) {
          return;
        }
        const message =
          queueError instanceof Error
            ? queueError.message
            : "Could not join the queue. Please try again.";
        setError(message);
        clearQueueState(message);
      } finally {
        if (queueEnterAbortRef.current === controller) {
          queueEnterAbortRef.current = null;
        }
        if (attemptId === queueAttemptRef.current) {
          queueEnterInFlightRef.current = false;
        }
      }
    })();
    queueEnterPromiseRef.current = enterRequest;
    await enterRequest;
    if (queueEnterPromiseRef.current === enterRequest) {
      queueEnterPromiseRef.current = null;
    }
  };

  const leaveQueue = useCallback(
    async (force = false) => {
      const current = queueStateRef.current;

      queueAttemptRef.current += 1;
      launchSequenceRef.current += 1;
      isLaunchingRef.current = false;
      queueAttemptActiveRef.current = false;
      const pendingEnter = queueEnterPromiseRef.current;
      const shouldNotifyServer =
        (force && current.flowState !== "idle") ||
        current.flowState === "requesting_queue" ||
        current.flowState === "queued" ||
        current.flowState === "ready_to_enter" ||
        current.flowState === "launching" ||
        current.wasQueued ||
        Boolean(current.snapshot?.inQueue) ||
        Boolean(current.snapshot?.readyToEnter);
      const shouldSendLeaveRequest =
        shouldNotifyServer && !queueLeaveInFlightRef.current;
      if (shouldSendLeaveRequest) {
        queueLeaveInFlightRef.current = true;
      }

      clearQueueTimersAndRequests();
      for (const resolve of gameStartedWaitersRef.current) {
        resolve(false);
      }
      gameStartedWaitersRef.current.clear();

      if (queueMountedRef.current) {
        setError("");
        setQueueStateSafe({
          flowState: "idle",
          snapshot: null,
          error: "",
          wasQueued: false,
        });
      }

      if (pendingEnter) {
        try {
          await pendingEnter;
        } catch {
          // The cancelled admission request is intentionally ignored. The leave
          // request below is sent after it settles to avoid re-adding the
          // account after cancellation.
        }
      }

      if (shouldSendLeaveRequest) {
        try {
          await httpPost("queue/leave", {});
          logQueueEvent("leave/cancel");
        } catch (queueError) {
          console.warn("[Queue] leave failed", queueError);
        } finally {
          queueLeaveInFlightRef.current = false;
        }
      }
    },
    [clearQueueTimersAndRequests, logQueueEvent, setError, setQueueStateSafe],
  );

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

  useListen("accounthomeupdate", refreshAccountHome);
  useListen("clientstateupdate", (event: any) => {
    const clientState = Number(event.payload?.payload ?? event.payload);
    if (clientState === 4) {
      gameStartedRef.current = true;
      for (const resolve of gameStartedWaitersRef.current) {
        resolve(true);
      }
      gameStartedWaitersRef.current.clear();
      if (isLaunchingRef.current) {
        setQueueStateSafe((current) => ({
          ...current,
          flowState: "game_started",
          error: "",
        }));
      }
    }
  });
  useListen("queuestateupdate", (event: any) => {
    const snapshot = normalizeQueueSnapshot(event.payload);
    if (!snapshot) {
      return;
    }
    const currentQueueState = queueStateRef.current;
    if (
      !queueAttemptActiveRef.current &&
      !isQueueFlowActive(currentQueueState)
    ) {
      // A delayed event from a queue that the player already cancelled must
      // not resurrect local queue state.
      return;
    }
    queueSignalRGenerationRef.current += 1;
    queueLastSignalRUpdateAtRef.current = Date.now();
    const shouldApplySnapshot =
      snapshot.inQueue ||
      snapshot.position > 0 ||
      snapshot.readyToEnter ||
      isQueueFlowActive(currentQueueState);

    if (!shouldApplySnapshot) {
      return;
    }

    applyQueueSnapshot(snapshot, "signalr");
    scheduleQueuePoll();
  });

  useEffect(() => {
    return signalRService.onConnectionRestored(() => {
      const current = queueStateRef.current;
      if (
        queueMountedRef.current &&
        queueAttemptActiveRef.current &&
        (current.flowState === "queued" ||
          current.flowState === "requesting_queue" ||
          Boolean(current.snapshot?.inQueue))
      ) {
        // Give the restored connection a chance to deliver its authoritative
        // snapshot before using the HTTP fallback.
        scheduleQueuePoll(QUEUE_SIGNALR_FALLBACK_DELAY_MS);
      }
    });
  }, [scheduleQueuePoll]);

  useEffect(() => {
    queueMountedRef.current = true;
    const onBeforeUnload = () => {
      void leaveQueue(true);
    };

    window.addEventListener("beforeunload", onBeforeUnload);
    return () => {
      window.removeEventListener("beforeunload", onBeforeUnload);
      queueMountedRef.current = false;
      clearQueueTimersAndRequests();
      for (const resolve of gameStartedWaitersRef.current) {
        resolve(false);
      }
      gameStartedWaitersRef.current.clear();
      void leaveQueue(true);
      void signalRService.disconnect().catch((error) => {
        console.warn(
          "[Queue] failed to disconnect SignalR during cleanup",
          error,
        );
      });
    };
  }, [clearQueueTimersAndRequests, leaveQueue]);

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

  const removeFriend = async (displayName: string) => {
    try {
      const response = await httpPost(`account/friends/remove`, {
        targetIdentifier: displayName,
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
    queueState,
    setHWID,
    setUsername,
    setPassword,
    login,
    tryAutoLogin,
    playNow,
    leaveQueue,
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
