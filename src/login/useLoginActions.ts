import { useState, useCallback, useRef } from "react";
import { useListen } from "../hooks/useListen";
import { invoke } from "@tauri-apps/api/core";
import { useNavigate } from "react-router-dom";
import { Config } from "../models/config";
import { CONFIG } from "../config";
import { isTauri, httpGet, httpPost } from "../http/http";
import { setAuthToken } from "../util";
import { useClientStore } from "../store/clientStore";
import { usePlayerInfo } from "../btui/components/PlayerInfoProvider";
import { websocketService } from "../services/websocketService";
import * as path from "@tauri-apps/api/path";

export type LoginState =
  | ""
  | "missing game"
  | "logged in"
  | "ready to login"
  | "patching"
  | "settings"
  | "patchingold"
  | "keybindings";

export interface LauncherFriendSummary {
  friendId?: string;
  accountName: string;
  displayName: string;
  isFavorite: boolean;
  isOnline: boolean;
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
  characterName: string;
  zoneName: string;
  className: string;
  createdAt: string;
}

export interface LauncherAccountHome {
  accountName: string;
  displayName: string;
  requiresDisplayName: boolean;
  status: LauncherFriendStatus;
  friends: LauncherFriendSummary[];
  pendingFriendRequests: LauncherFriendRequest[];
  activityFeed: LauncherFriendActivity[];
  characterPage?: number;
}

interface UseLoginActionsParams {
  version: string;
  config: Config;
  saveConfig: (conf: Config) => void;
  setConfig: (conf: Config) => void;
  setState: (state: LoginState) => void;
}

export function useLoginActions({
  version,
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

  const [autoLoginStatus, setAutoLoginStatus] = useState<
    "checking" | "failed" | "succeeded"
  >("checking");

  const [pendingLaunch, setPendingLaunch] = useState<null | {
    username: string;
    otpOrPassword: string;
    serverAddress?: string;
    createdCharacter?: string;
    createdCharacterRealm?: number;
  }>(null);

  const [hwid, setHWID] = useState<string>("");
  const [accountHome, setAccountHome] = useState<LauncherAccountHome | null>(
    null,
  );

  const { setToken, token } = useClientStore();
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

  const login = async (opts?: { accessToken?: string }) => {
    const accessTokenParam = opts?.accessToken;
    setError("");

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

      const requestBody: any = { version };

      if (accessTokenParam) {
        requestBody.accessToken = accessTokenParam;
      } else {
        requestBody.username = details.username.replace("_dev", "");
        requestBody.password = details.password;
      }

      const response = await httpPost(`login`, requestBody);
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

        if (data.accessToken) {
          localStorage.setItem("accessToken", data.accessToken);
          console.log("Stored access token for auto-login");
        }

        lastMsg = "Setting token";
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
            return false;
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
          });
          return true;
        }
      }
    } catch (e: any) {
      setError("The gameserver is currently closed for connections ");
      console.error("ghmm login issue" + lastMsg, e);
      return false;
    }
    return false;
  };

  const tryAutoLogin = async () => {
    const storedAccessToken = localStorage.getItem("accessToken");
    if (!storedAccessToken) {
      setAutoLoginStatus("failed");
      return;
    }

    console.log("Found stored access token, attempting auto-login...");
    setAutoLoginStatus("checking");
    const ok = await login({ accessToken: storedAccessToken });
    if (ok) {
      setAutoLoginStatus("succeeded");
    } else {
      console.error("Auto-login failed");
      localStorage.removeItem("accessToken");
      setAutoLoginStatus("failed");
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

      if (isTauri) {
        if (!pendingLaunch) {
          setError("Logged in, but missing launch info. Please log in again.");
          return;
        }
        try {
          // Always fetch a fresh OTP immediately before launch so a stale
          // session (user was idle) never produces a "wrong password" error.
          let launchInfo = pendingLaunch;
          let tokenForWs: string | undefined;
          const storedAccessToken = localStorage.getItem("accessToken");
          if (storedAccessToken) {
            try {
              const refreshed = await httpPost("login", {
                accessToken: storedAccessToken,
                version,
              });
              if (!refreshed.error && refreshed.otp) {
                launchInfo = {
                  ...pendingLaunch,
                  otpOrPassword: refreshed.otp.toString(),
                  serverAddress: refreshed.ip || pendingLaunch.serverAddress,
                };
                // Keep the stored access token in sync — the server may rotate it.
                if (refreshed.accessToken) {
                  localStorage.setItem("accessToken", refreshed.accessToken);
                }
                // Capture the new JWT so we can reconnect the WebSocket below.
                if (refreshed.token) {
                  setToken(refreshed.token);
                  await setAuthToken(refreshed.token);
                  tokenForWs = refreshed.token;
                }
              }
            } catch (refreshErr) {
              console.warn(
                "OTP refresh failed, using cached credentials",
                refreshErr,
              );
            }
          }

          // Always reconnect the WebSocket before launching so a stale
          // connection (user was idle for a long time) never causes ingame
          // commands (/btmap, /j, etc.) to fail with "Please reconnect".
          try {
            const wsToken = tokenForWs ?? token;
            if (wsToken) {
              await websocketService.connect(wsToken);
            }
          } catch (wsErr) {
            console.warn("Failed to reconnect WebSocket before launch", wsErr);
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
          await invoke("run_command", {
            command: `connect.exe`,
            args,
            charSelectCombos: memEdits.charSelectCombos,
            classButtons: memEdits.classButtons,
          });
          // Keep the user logged in after the game closes.
          // run_command blocks until the game process exits, so we land here
          // when the user has quit the game — not when they first launched it.
          setState("logged in");
        } catch (e: any) {
          console.error("Can't run command", e);
          setError(
            "Failed to start the game. Run the launcher as administrator.",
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
          if (ok) setAutoLoginStatus("succeeded");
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
    updateStatus,
    setFriendFavorite,
    sendFriendRequest,
    respondToFriendRequest,
    removeFriend,
    setCharacterPage,
    handleKeyDown,
    shouldSuppressErrorMessage,
  };
}
