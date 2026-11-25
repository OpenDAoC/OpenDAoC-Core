import { useState, useCallback, useEffect, useRef } from "react";
import { useListen } from "../hooks/useListen";
import { getVersion, invoke } from "../runtime";
import {
  error as tauriLogError,
  info as tauriLogInfo,
  warn as tauriLogWarn,
} from "../runtime/log";
import { useNavigate } from "react-router-dom";
import { Config } from "../models/config";
import { CONFIG, getGameServerAddress } from "../config";
import { isTauri, httpGet, httpPost } from "../http/http";
import { setAuthToken } from "../util";
import { useClientStore } from "../store/clientStore";
import { usePlayerInfo } from "../btui/components/PlayerInfoProvider";
import { signalRService } from "../services/signalRService";
import { websocketService } from "../services/websocketService";
import * as path from "../runtime/path";
import { isLinuxLauncher } from "../platform";
import { getBTToken } from "../auth/token";
import { loginStep } from "./loginStep";
import {
  applyFriendGraphUpdate,
  applyFriendPresenceUpdate,
  normalizeFriendGraphUpdate,
  normalizeFriendPresenceUpdate,
  type LauncherAccountHome,
  type LauncherFriendActivity,
  type LauncherFriendRequest,
  type LauncherFriendStatus,
  type LauncherFriendSummary,
  type LauncherPrivilegeInfo,
} from "./friendRealtime";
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
  | "patchingold";

export type {
  LauncherAccountHome,
  LauncherFriendActivity,
  LauncherFriendRequest,
  LauncherFriendStatus,
  LauncherFriendSummary,
  LauncherPrivilegeInfo,
} from "./friendRealtime";

const decodeAccessTokenClaims = (
  token: unknown,
): Record<string, unknown> | undefined => {
  if (typeof token !== "string") return undefined;

  const encodedPayload = token.split(".")[1];
  if (!encodedPayload || typeof atob !== "function") return undefined;

  try {
    const normalizedPayload = encodedPayload
      .replace(/-/g, "+")
      .replace(/_/g, "/");
    const padding = "=".repeat((4 - (normalizedPayload.length % 4)) % 4);
    const binaryPayload = atob(normalizedPayload + padding);
    const bytes = Uint8Array.from(binaryPayload, (character) =>
      character.charCodeAt(0),
    );
    const claims = JSON.parse(new TextDecoder().decode(bytes));
    return claims && typeof claims === "object" ? claims : undefined;
  } catch {
    return undefined;
  }
};

/** A GM (or higher) account: privilege level 2+, or the explicit GM flag. */
export const isGmPrivilege = (
  privilege: LauncherPrivilegeInfo | undefined,
): boolean =>
  privilege?.isGm === true || Number(privilege?.privLevel ?? 0) >= 2;

export const readPrivilegeInfo = (
  payload: any,
): LauncherPrivilegeInfo | undefined => {
  const rawBypassStaffLogin =
    payload?.bypassStaffLogin ?? payload?.BypassStaffLogin;
  const bypassStaffLogin =
    typeof rawBypassStaffLogin === "boolean" ? rawBypassStaffLogin : undefined;
  const candidates = [
    decodeAccessTokenClaims(payload?.token),
    decodeAccessTokenClaims(payload?.accessToken),
    payload?.playerInfo,
    payload?.PlayerInfo,
    payload?.accountInfo,
    payload?.AccountInfo,
    payload?.account,
    payload?.Account,
    payload?.accountHome,
    payload?.AccountHome,
    payload,
  ];

  for (const candidate of candidates) {
    if (!candidate || typeof candidate !== "object") continue;

    const rawPrivLevel =
      candidate.privLevel ?? candidate.PrivLevel ?? candidate.priv_level;
    const parsedPrivLevel = Number(rawPrivLevel);
    const privLevel = Number.isFinite(parsedPrivLevel)
      ? parsedPrivLevel
      : undefined;
    const rawIsGm = candidate.isGm ?? candidate.IsGm ?? candidate.is_gm;
    const isGm =
      typeof rawIsGm === "boolean"
        ? rawIsGm
        : typeof rawIsGm === "string"
          ? rawIsGm.toLowerCase() === "true"
          : undefined;

    if (privLevel !== undefined || isGm !== undefined) {
      return { privLevel, isGm, bypassStaffLogin };
    }
  }

  return bypassStaffLogin === undefined ? undefined : { bypassStaffLogin };
};

export interface LauncherQueueSnapshot {
  queueEnabled: boolean;
  bypassQueue: boolean;
  inQueue: boolean;
  readyToEnter: boolean;
  position: number;
  waitingCount: number;
  activeLoginAdmissions: number;
  loginAdmissionCapacity: number;
  activeClients: number;
  capacity: number;
  grantExpiresAtUtc: string | null;
  // Local Date.now() time at which the grant runs out, worked out from the
  // server's remaining milliseconds when the snapshot arrived. Null when the
  // server did not send a remaining time.
  grantDeadlineMs?: number | null;
}

export type LauncherQueueFlowState =
  | "idle"
  | "requesting_queue"
  | "queued"
  | "ready_to_enter"
  | "launching";

// While waiting, ask the server for the queue state now and then. Pushes can
// be missed (a dropped connection, a removed entry), and without this the
// launcher would show its last queue position forever.
const QUEUE_REFRESH_INTERVAL_MS = 20_000;

export interface LauncherQueueState {
  flowState: LauncherQueueFlowState;
  snapshot: LauncherQueueSnapshot | null;
  error: string;
  wasQueued: boolean;
}

const readQueueField = (payload: any, camelName: string, pascalName: string) =>
  payload?.[camelName] ?? payload?.[pascalName];

export const normalizeQueueSnapshot = (
  payload: any,
): LauncherQueueSnapshot | null => {
  if (!payload || typeof payload !== "object") {
    return null;
  }

  const queueEnabled = readQueueField(payload, "queueEnabled", "QueueEnabled");
  const inQueue = readQueueField(payload, "inQueue", "InQueue");
  const readyToEnter = readQueueField(payload, "readyToEnter", "ReadyToEnter");
  const position = Number(readQueueField(payload, "position", "Position"));

  if (
    typeof queueEnabled !== "boolean" ||
    typeof inQueue !== "boolean" ||
    typeof readyToEnter !== "boolean" ||
    !Number.isFinite(position)
  ) {
    return null;
  }

  const numberField = (camelName: string, pascalName: string) => {
    const value = Number(readQueueField(payload, camelName, pascalName) ?? 0);
    return Number.isFinite(value) ? value : 0;
  };
  const grantExpiresAtUtc = readQueueField(
    payload,
    "grantExpiresAtUtc",
    "GrantExpiresAtUtc",
  );
  const normalizedGrantExpiresAtUtc =
    typeof grantExpiresAtUtc === "string" && grantExpiresAtUtc.trim()
      ? grantExpiresAtUtc
      : grantExpiresAtUtc instanceof Date &&
          Number.isFinite(grantExpiresAtUtc.getTime())
        ? grantExpiresAtUtc.toISOString()
        : null;
  const grantRemainingMs = Number(
    readQueueField(payload, "grantRemainingMs", "GrantRemainingMs"),
  );
  const grantDeadlineMs =
    normalizedGrantExpiresAtUtc &&
    readQueueField(payload, "grantRemainingMs", "GrantRemainingMs") != null &&
    Number.isFinite(grantRemainingMs)
      ? Date.now() + Math.max(0, grantRemainingMs)
      : null;

  return {
    queueEnabled,
    bypassQueue: Boolean(readQueueField(payload, "bypassQueue", "BypassQueue")),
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
    grantExpiresAtUtc: normalizedGrantExpiresAtUtc,
    grantDeadlineMs,
  };
};

const extractQueueSnapshot = (payload: any): LauncherQueueSnapshot | null =>
  normalizeQueueSnapshot(
    payload?.queue ??
      payload?.Queue ??
      payload?.queueSnapshot ??
      payload?.QueueSnapshot ??
      payload?.queueState ??
      payload?.QueueState ??
      payload,
  );

const queueGrantIsExpired = (
  snapshot: LauncherQueueSnapshot,
  now = Date.now(),
) => {
  if (!snapshot.readyToEnter || !snapshot.grantExpiresAtUtc) {
    return false;
  }

  // Never compare grantExpiresAtUtc with this PC's clock: a clock that is a
  // few minutes fast made every grant look expired on arrival, leaving the
  // player waiting while the server held their slot. Older servers send no
  // remaining time; the game login re-checks the grant, so trust it then.
  if (snapshot.grantDeadlineMs == null) {
    return false;
  }

  return snapshot.grantDeadlineMs <= now;
};

export const queueSnapshotAllowsGameLogin = (
  snapshot: LauncherQueueSnapshot | null,
) => {
  if (!snapshot || !snapshot.readyToEnter || snapshot.position !== 0) {
    return false;
  }

  if (!snapshot.queueEnabled) {
    return true;
  }

  // The server's explicit bypass decision is valid without a queue grant.
  if (snapshot.bypassQueue) {
    return true;
  }

  // Every ordinary queued admission must have a current, expiring grant.
  return Boolean(snapshot.grantExpiresAtUtc) && !queueGrantIsExpired(snapshot);
};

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

  const [autoLoginStatus, setAutoLoginStatus] = useState<
    "checking" | "failed" | "succeeded"
  >("checking");
  const [loginProgress, setLoginProgress] = useState("Preparing launcher…");
  const loginAttemptRef = useRef(0);

  const [pendingLaunch, setPendingLaunch] = useState<null | {
    username: string;
    otpOrPassword: string;
    serverAddress?: string;
    createdCharacter?: string;
    createdCharacterRealm?: number;
    loginTime: number;
  }>(null);

  // A character to log straight into on the next launch (automation, see
  // electron/automation.ts). It wins over a just-created character.
  const launchCharacterRef = useRef<{
    character: string;
    realm: number;
  } | null>(null);
  const setLaunchCharacter = useCallback(
    (character: string | null, realm: number | null) => {
      launchCharacterRef.current =
        character && realm ? { character, realm } : null;
    },
    [],
  );

  const [hwid, setHWIDState] = useState<string>("");
  const hwidRef = useRef("");
  const setHWID = useCallback((value: string) => {
    hwidRef.current = value;
    setHWIDState(value);
  }, []);
  const [accountHome, setAccountHome] = useState<LauncherAccountHome | null>(
    null,
  );
  const [accountPrivilege, setAccountPrivilege] = useState<
    LauncherPrivilegeInfo | undefined
  >(undefined);
  // Read at launch time, so the launch callback never sees a stale value.
  const accountPrivilegeRef = useRef(accountPrivilege);
  accountPrivilegeRef.current = accountPrivilege;

  const { setToken } = useClientStore();
  const { refetch } = usePlayerInfo();
  const navigate = useNavigate();
  const redirectUrl = new URLSearchParams(window.location.search).get(
    "redirect",
  );

  useEffect(() => {
    queueStateRef.current = queueState;
  }, [queueState]);

  const pollQueueState =
    queueState.flowState === "queued" ||
    (queueState.flowState === "ready_to_enter" && queueState.wasQueued);
  useEffect(() => {
    if (!pollQueueState) {
      return;
    }

    const intervalId = window.setInterval(() => {
      void signalRService.refreshQueueState();
    }, QUEUE_REFRESH_INTERVAL_MS);
    return () => window.clearInterval(intervalId);
  }, [pollQueueState]);

  const shouldSuppressErrorMessage = (message: string) =>
    message.trim().toLowerCase() === "invalid access token";

  const setQueueStateSafe = useCallback(
    (
      next:
        | LauncherQueueState
        | ((current: LauncherQueueState) => LauncherQueueState),
    ) => {
      setQueueState((current) => {
        const resolved = typeof next === "function" ? next(current) : next;
        queueStateRef.current = resolved;
        return resolved;
      });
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

  const clearQueueState = useCallback(
    (errorMessage = "") => {
      queueAttemptActiveRef.current = false;
      queueEnterInFlightRef.current = false;
      queueReadyNotificationSentRef.current = false;
      setQueueStateSafe({
        flowState: "idle",
        snapshot: null,
        error: errorMessage,
        wasQueued: false,
      });
    },
    [setQueueStateSafe],
  );

  const isQueueFlowActive = useCallback((state: LauncherQueueState) => {
    return (
      state.flowState === "requesting_queue" ||
      state.flowState === "queued" ||
      state.flowState === "ready_to_enter" ||
      state.flowState === "launching" ||
      Boolean(state.snapshot?.inQueue) ||
      Boolean(state.snapshot?.readyToEnter) ||
      state.wasQueued
    );
  }, []);

  const applyAccountHome = (payload: any) => {
    if (payload?.accountHome) {
      setAccountHome(payload.accountHome as LauncherAccountHome);
    }
    const privilege = readPrivilegeInfo(payload);
    if (privilege) setAccountPrivilege(privilege);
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
      disableRuntimePatches: response.disableRuntimePatches,
      charSelectCombos: response.charSelectCombos,
      classButtons: response.classButtons,
    };
  }, []);

  const recordLauncherDevice = useCallback(
    async (launcherVersion: string, signal?: AbortSignal) => {
      const currentHwid = hwidRef.current;
      if (!currentHwid) throw new Error("Hardware identity is unavailable.");

      const response = await httpPost(
        "session/device",
        {
          hwid: currentHwid,
          version: launcherVersion,
          os: isLinuxLauncher() ? "Linux" : "Windows",
        },
        { signal },
      );
      if (response?.success === false || response?.error) {
        throw new Error(
          response.error || "The server rejected the hardware identity.",
        );
      }
    },
    [],
  );

  const login = async (opts?: {
    accessToken?: string;
    signal?: AbortSignal;
  }): Promise<true | false | "network_error"> => {
    const accessTokenParam = opts?.accessToken;
    const controller = new AbortController();
    const signal = opts?.signal ?? controller.signal;
    setError("");
    setAccountPrivilege(undefined);
    if (isTauri && !hwidRef.current) {
      const message = isLinuxLauncher()
        ? "Unable to read enough stable hardware identifiers from this computer. Check the launcher log for the unavailable identifier categories, then retry."
        : "Unable to read this computer's hardware identity. Check PowerShell/WMI access and retry the launcher.";
      setError(message);
      linuxLogError("login blocked because HWID is unavailable");
      return false;
    }
    linuxLogInfo("login requested", {
      mode: accessTokenParam ? "accessToken" : "credentials",
      username: accessTokenParam
        ? "<access-token-login>"
        : stripLauncherDevSuffix(details.username),
      launcherVersion: versionRef.current || version || "<pending>",
      hwidSet: Boolean(hwidRef.current),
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
      if (details.password.length > 20) {
        setError("Your password is too long for the game to handle!");
        return false;
      }
      localStorage.setItem("last_username", details.username);
    }

    let lastMsg = "";
    const attempt = ++loginAttemptRef.current;
    const timeoutId = setTimeout(() => controller.abort(), 15_000);
    const step = async <T>(label: string, operation: () => Promise<T>) => {
      lastMsg = label;
      setLoginProgress(`${label}…`);
      const startedAt = performance.now();
      try {
        return await loginStep(signal, operation);
      } finally {
        console.info("[Login] stage completed", {
          stage: label,
          durationMs: Math.round(performance.now() - startedAt),
          aborted: signal.aborted,
        });
      }
    };
    try {
      lastMsg = "Logging into server";

      let ver = versionRef.current || version;
      if (!ver && isTauri) {
        ver = await step("Reading launcher version", () => getVersion());
        versionRef.current = ver;
      }

      const requestBody: any = { version: ver };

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
        deviceMetadataDeferred: Boolean(hwidRef.current),
      });
      const response = await step("Checking credentials", () =>
        httpPost(`login`, requestBody, { signal }),
      );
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
      await step("Preparing session", () => setAuthToken(token));
      if (isTauri) {
        try {
          await step("Registering this computer", () =>
            recordLauncherDevice(ver, signal),
          );
        } catch (deviceError) {
          if (signal.aborted) throw deviceError;
          const message =
            deviceError instanceof Error
              ? deviceError.message
              : "The launcher could not register this computer's hardware identity.";
          setError(message);
          console.error("Failed to record launcher device", deviceError);
          linuxLogError("launcher device registration failed", {
            error:
              deviceError instanceof Error
                ? deviceError.message
                : String(deviceError),
          });
          return false;
        }
      }
      // The login response already supplies the account snapshot. Refresh
      // social data after login instead of adding another HTTP round trip
      // to the time before the player can see their account.

      lastMsg = "Connecting to websocket";
      try {
        linuxLogInfo("connecting websocket", {
          tokenLength: typeof token === "string" ? token.length : 0,
        });
        await step("Connecting to live updates", () =>
          websocketService.connect(token),
        );
        linuxLogInfo("websocket connected");
      } catch (connectError) {
        console.error("Failed to connect to websocket:", connectError);
        linuxLogError("websocket connection failed", {
          error:
            connectError instanceof Error
              ? connectError.message
              : String(connectError),
        });
        throw connectError;
      }

      // websocketService.connect already connects SignalR.
      signal.throwIfAborted();

      setState("logged in");

      if (redirectUrl) {
        navigate(redirectUrl);
      }

      setPendingLaunch({
        username:
          (accessTokenParam ? data.username : undefined) ||
          stripLauncherDevSuffix(details.username),
        otpOrPassword: data.otp?.toString() || details.password,
        serverAddress: getGameServerAddress(data.ip),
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
        serverAddress: getGameServerAddress(data.ip),
        createdCharacter: data.createdCharacter || "",
        createdCharacterRealm: data.createdCharacterRealm ?? null,
      });
      void refetch();
      void refreshAccountHome(true);
      return true;
    } catch (e: any) {
      if (attempt === loginAttemptRef.current) {
        setError(
          signal.aborted
            ? `Login timed out while ${lastMsg.toLowerCase()}. Please try signing in again.`
            : `Login failed while ${lastMsg.toLowerCase()}. Check your connection and try again.`,
        );
      }
      console.error("login network error at: " + lastMsg, e);
      linuxLogError("login request failed", {
        mode: accessTokenParam ? "accessToken" : "credentials",
        lastStep: lastMsg,
        error: e instanceof Error ? e.message : String(e),
        name: e?.name,
      });
      return "network_error";
    } finally {
      clearTimeout(timeoutId);
    }
  };

  const runLaunchSequence = useCallback(async () => {
    if (isLaunchingRef.current) return;
    isLaunchingRef.current = true;
    queueAttemptActiveRef.current = false;
    setQueueStateSafe((current) => ({
      ...current,
      flowState: "launching",
      error: "",
    }));
    setError("");
    logQueueEvent("launch started", {});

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
              });
              if (refreshed.error) {
                localStorage.removeItem("accessToken");
                setError("Session expired. Please log in again.");
                clearQueueState("Session expired. Please log in again.");
                setState("ready to login");
                return;
              }
              if (refreshed.otp) {
                launchInfo = {
                  ...pendingLaunch,
                  otpOrPassword: refreshed.otp.toString(),
                  serverAddress: getGameServerAddress(
                    refreshed.ip || pendingLaunch.serverAddress,
                  ),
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
          const serverHostOrIp = getGameServerAddress(launchInfo.serverAddress);
          const serverIp = await invoke<string>("resolve_hostname_to_ipv4", {
            host: serverHostOrIp,
          });
          const args: string[] = [
            gamePath,
            serverIp,
            launchInfo.username,
            launchInfo.otpOrPassword,
          ];
          if (launchCharacterRef.current) {
            args.push(launchCharacterRef.current.character);
            args.push(launchCharacterRef.current.realm.toString());
          } else if (launchInfo.createdCharacter) {
            args.push(launchInfo.createdCharacter);
            args.push((launchInfo.createdCharacterRealm ?? 0).toString());
          }

          await invoke("run_command", {
            args,
            disableRuntimePatches: memEdits.disableRuntimePatches,
            charSelectCombos: memEdits.charSelectCombos,
            classButtons: memEdits.classButtons,
            // /weatherfx in game is for GM accounts only.
            weatherCommandsAllowed: isGmPrivilege(accountPrivilegeRef.current),
          });
          setError("");
          // BTMenu is opened by SignalR only after ClientStateUpdated(4). The
          // old launch timer ran during character selection and could win the
          // race against the server preference/state, leaving a menu visible
          // before the player had entered the world.
          clearQueueState();
          setState("logged in");
        } catch (launchError: any) {
          console.error("Can't run command", launchError);
          const message =
            typeof launchError === "string"
              ? launchError
              : launchError?.message || "Failed to start the game.";
          const resolvedMessage = message.includes("Wine was not found")
            ? "Wine was not found. Install Wine or configure its executable in Settings."
            : message;
          setError(resolvedMessage);
          clearQueueState(resolvedMessage);
        }
      } else {
        clearQueueState();
        if (redirectUrl) {
          navigate(redirectUrl);
        }
      }
    } finally {
      isLaunchingRef.current = false;
    }
  }, [
    accountHome,
    clearQueueState,
    config.gamePath,
    getMemEdits,
    logQueueEvent,
    navigate,
    pendingLaunch,
    redirectUrl,
    setQueueStateSafe,
    setState,
    setToken,
    version,
    versionRef,
  ]);

  const applyQueueSnapshot = useCallback(
    (
      snapshot: LauncherQueueSnapshot,
      source: "enter_response" | "signalr",
      attemptId?: number,
    ) => {
      if (attemptId !== undefined && attemptId !== queueAttemptRef.current) {
        return;
      }

      if (
        isLaunchingRef.current ||
        queueStateRef.current.flowState === "launching"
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
          (source === "signalr" && snapshot.inQueue),
      );

      queueAttemptActiveRef.current =
        queueAttemptActiveRef.current ||
        snapshot.inQueue ||
        snapshot.readyToEnter ||
        nextWasQueued;

      // The server owns whether admission is enabled. When it is disabled,
      // bypass the queue state machine and use the normal game login path.
      if (!snapshot.queueEnabled) {
        logQueueEvent("queue disabled; continuing normal launch", {
          queueEnabled: snapshot.queueEnabled,
          readyToEnter: snapshot.readyToEnter,
          inQueue: snapshot.inQueue,
        });
        setQueueStateSafe({
          flowState: "launching",
          snapshot,
          error: "",
          wasQueued: false,
        });
        void runLaunchSequence();
        return;
      }

      if (snapshot.inQueue || snapshot.position > 0) {
        if (
          source === "signalr" &&
          previousSnapshot == null &&
          snapshot.position > 0
        ) {
          logQueueEvent("reconnect restored state", {
            position: snapshot.position,
            waitingCount: snapshot.waitingCount,
          });
        }

        logQueueEvent(
          previousSnapshot?.position !== snapshot.position
            ? "position changed"
            : "queue entered",
          {
            position: snapshot.position,
            waitingCount: snapshot.waitingCount,
            activeLoginAdmissions: snapshot.activeLoginAdmissions,
            loginAdmissionCapacity: snapshot.loginAdmissionCapacity,
          },
        );
        setQueueStateSafe({
          flowState: "queued",
          snapshot,
          error: "",
          wasQueued: true,
        });
        return;
      }

      if (
        snapshot.readyToEnter &&
        snapshot.position === 0 &&
        queueSnapshotAllowsGameLogin(snapshot)
      ) {
        const shouldNotifyQueueReady =
          nextWasQueued && !queueReadyNotificationSentRef.current;
        logQueueEvent("ready granted", {
          queueEnabled: snapshot.queueEnabled,
          inQueue: snapshot.inQueue,
          position: snapshot.position,
          bypassQueue: snapshot.bypassQueue,
          loginAdmissionCapacity: snapshot.loginAdmissionCapacity,
          grantExpiresAtUtc: snapshot.grantExpiresAtUtc,
          wasQueued: nextWasQueued,
        });
        setQueueStateSafe({
          flowState: "ready_to_enter",
          snapshot,
          error: "",
          wasQueued: nextWasQueued,
        });
        if (shouldNotifyQueueReady) {
          queueReadyNotificationSentRef.current = true;
          void notifyQueueReady();
          void focusLauncherForQueueReady();
        }
        if (!nextWasQueued) {
          void runLaunchSequence();
        }
        return;
      }

      if (!snapshot.inQueue && !snapshot.readyToEnter && nextWasQueued) {
        logQueueEvent("queue admission no longer exists; allowing rejoin", {
          source,
          waitingCount: snapshot.waitingCount,
          activeClients: snapshot.activeClients,
          capacity: snapshot.capacity,
        });
        queueAttemptActiveRef.current = false;
        queueEnterInFlightRef.current = false;
        queueReadyNotificationSentRef.current = false;
        setQueueStateSafe({
          flowState: "idle",
          snapshot,
          error: "",
          wasQueued: false,
        });
        return;
      }

      if (snapshot.readyToEnter) {
        logQueueEvent("invalid queue grant; waiting for server update", {
          bypassQueue: snapshot.bypassQueue,
          loginAdmissionCapacity: snapshot.loginAdmissionCapacity,
          grantExpiresAtUtc: snapshot.grantExpiresAtUtc,
        });
        setQueueStateSafe({
          flowState: "queued",
          snapshot,
          error: "",
          wasQueued: true,
        });
        return;
      }

      // A queue-enabled response without a waiting entry or a valid grant is
      // not permission to start the game. Keep waiting for the server's next
      // queue state notification rather than making another API request.
      setError("");
      setQueueStateSafe({
        flowState: nextWasQueued ? "queued" : "requesting_queue",
        snapshot,
        error: "",
        wasQueued: nextWasQueued,
      });
    },
    [
      focusLauncherForQueueReady,
      logQueueEvent,
      notifyQueueReady,
      runLaunchSequence,
      setError,
      setQueueStateSafe,
    ],
  );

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
      // Manual sign-in may have superseded this attempt while it was waiting.
      if (autoLoginAbortRef.current !== controller) return;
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
      } else if (current.snapshot?.queueEnabled) {
        logQueueEvent(
          "queue grant invalid or expired; waiting for server update",
          {
            bypassQueue: current.snapshot.bypassQueue,
            loginAdmissionCapacity: current.snapshot.loginAdmissionCapacity,
            grantExpiresAtUtc: current.snapshot.grantExpiresAtUtc,
          },
        );
        setQueueStateSafe((state) => ({
          ...state,
          flowState: "queued",
          wasQueued: true,
          error: "",
        }));
      }
      return;
    }

    if (
      isLaunchingRef.current ||
      queueEnterInFlightRef.current ||
      current.flowState === "queued" ||
      current.flowState === "requesting_queue" ||
      current.flowState === "launching"
    ) {
      return;
    }

    const attemptId = ++queueAttemptRef.current;
    queueAttemptActiveRef.current = true;
    queueEnterInFlightRef.current = true;
    setError("");
    setQueueStateSafe({
      flowState: "requesting_queue",
      snapshot: null,
      error: "",
      wasQueued: false,
    });
    logQueueEvent("enter requested", { attemptId });

    try {
      const response = await httpPost("queue/enter", {});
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

      applyQueueSnapshot(snapshot, "enter_response", attemptId);
    } catch (queueError) {
      const message =
        queueError instanceof Error
          ? queueError.message
          : "Could not join the queue. Please try again.";
      setError(message);
      clearQueueState(message);
    } finally {
      if (attemptId === queueAttemptRef.current) {
        queueEnterInFlightRef.current = false;
      }
    }
  };

  const leaveQueue = useCallback(async () => {
    const current = queueStateRef.current;
    if (isLaunchingRef.current || current.flowState === "launching") {
      return;
    }

    queueAttemptRef.current += 1;
    const shouldNotifyServer =
      current.flowState === "requesting_queue" ||
      current.flowState === "queued" ||
      current.flowState === "ready_to_enter" ||
      Boolean(current.snapshot?.inQueue);

    if (shouldNotifyServer && !queueLeaveInFlightRef.current) {
      queueLeaveInFlightRef.current = true;
      try {
        await httpPost("queue/leave", {});
        logQueueEvent("leave/cancel");
      } catch (queueError) {
        console.warn("[Queue] leave failed", queueError);
      } finally {
        queueLeaveInFlightRef.current = false;
      }
    }

    clearQueueState();
  }, [clearQueueState, logQueueEvent]);

  const handleKeyDown = (e: React.KeyboardEvent) => {
    if (e.key === "Enter") {
      if (autoLoginStatus !== "checking") {
        login().then((ok) => {
          if (ok === true) setAutoLoginStatus("succeeded");
        });
      }
    }
  };

  const refreshAccountHome = useCallback(async (fresh = false) => {
    const attempt = loginAttemptRef.current;
    try {
      const response = await httpGet(`account/home${fresh ? "?fresh=1" : ""}`);
      if (attempt !== loginAttemptRef.current) return { success: false };
      if (response?.success && response.accountHome) {
        setAccountHome(response.accountHome as LauncherAccountHome);
        const privilege = readPrivilegeInfo(response);
        if (privilege) setAccountPrivilege(privilege);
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

  useListen("accounthomeupdate", () => refreshAccountHome(true));
  useListen("friendpresenceupdated", (event: any) => {
    const update = normalizeFriendPresenceUpdate(event?.payload ?? event);
    if (!update) {
      console.warn(
        "[Friends] Ignoring malformed friend presence update",
        event,
      );
      return;
    }

    setAccountHome((current) =>
      current ? applyFriendPresenceUpdate(current, update) : current,
    );
  });
  useListen("friendgraphupdated", (event: any) => {
    const update = normalizeFriendGraphUpdate(event?.payload ?? event);
    if (!update) {
      console.warn("[Friends] Ignoring malformed friend graph update", event);
      return;
    }

    setAccountHome((current) =>
      current ? applyFriendGraphUpdate(current, update) : current,
    );
  });
  useListen("queuestateupdate", (event: any) => {
    const snapshot = normalizeQueueSnapshot(event.payload);
    if (!snapshot) {
      return;
    }
    const currentQueueState = queueStateRef.current;
    // The server may publish an initial informational snapshot as soon as
    // SignalR connects. It must not start admission (or launch the game) before
    // the user explicitly presses Enter the Realm/Play Now.
    const shouldApplySnapshot = isQueueFlowActive(currentQueueState);

    if (!shouldApplySnapshot) {
      return;
    }

    applyQueueSnapshot(snapshot, "signalr");
  });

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
    if (newPassword.length < 4) {
      return {
        success: false,
        error: "Password must be at least 4 characters long.",
      };
    }

    if (newPassword.length > 20) {
      return {
        success: false,
        error: "Your password is too long for the game to handle!",
      };
    }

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
        if (response.accountHome) {
          applyAccountHome(response);
        } else {
          await refreshAccountHome(true);
        }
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
        if (response.accountHome) {
          applyAccountHome(response);
        } else {
          await refreshAccountHome(true);
        }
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
        if (response.accountHome) {
          applyAccountHome(response);
        } else {
          await refreshAccountHome(true);
        }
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
    loginProgress,
    setAutoLoginStatus,
    pendingLaunch,
    setLaunchCharacter,
    hwid,
    accountHome,
    accountPrivilege,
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
