import { useRef, useState } from "react";
import { invoke } from "../runtime";
import * as path from "../runtime/path";
import { isTauri } from "../http/http";
import { httpGet, httpPost } from "../http/http";
import { Config } from "../models/config";
import { CONFIG, getGameServerAddress } from "../config";
import { setAuthToken } from "../util";
import { websocketService } from "../services/websocketService";
import { useClientStore } from "../store/clientStore";
import { usePlayerInfo } from "../btui/components/PlayerInfoProvider";
import { useNavigate } from "react-router-dom";
import { LoginState } from "../types/login";
import { API_ERROR } from "../const/error";
import { isLinuxLauncher } from "../platform";
import { getBTToken } from "../auth/token";
import {
  stripLauncherDevSuffix,
  validateLauncherUsername,
} from "../login/usernameValidation";

const shellQuote = (value: string) => `'${value.replace(/'/g, "'\\''")}'`;

const buildManualLinuxCommand = (
  args: string[],
  wineExecutable: string,
  winePrefix: string,
) =>
  [
    ...(winePrefix.trim()
      ? [`WINEPREFIX=${shellQuote(winePrefix.trim())}`]
      : []),
    shellQuote(wineExecutable.trim() || "wine"),
    ...args.map(shellQuote),
  ].join(" ");

interface UseLoginAuthParams {
  config: Config;
  version: string;
  details: { username: string; password: string };
  setState: React.Dispatch<React.SetStateAction<LoginState>>;
}

export function useLoginAuth({
  config,
  version,
  details,
  setState,
}: UseLoginAuthParams) {
  const paramsRef = useRef({ config, version, details });
  paramsRef.current = { config, version, details };

  const [error, setError] = useState<string>("");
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

  const { setToken } = useClientStore();
  const { refetch } = usePlayerInfo();
  const navigate = useNavigate();

  const shouldSuppressErrorMessage = (msg: string) =>
    msg.trim().toLowerCase() === "invalid access token";

  const getMemEdits = async () => {
    const response = await httpGet("char-select-mempatches");
    console.log("getMemEdits", response);
    return {
      charSelectCombos: response.charSelectCombos,
      classButtons: response.classButtons,
    };
  };

  const login = async (opts?: { accessToken?: string }) => {
    const { details: dets, version: ver } = paramsRef.current;
    const accessTokenParam = opts?.accessToken;
    setError("");

    if (!accessTokenParam) {
      const usernameError = validateLauncherUsername(dets.username);
      if (usernameError) {
        setError(usernameError);
        return false;
      }
      if (!dets.password) {
        setError("Enter username and password");
        return false;
      }
      localStorage.setItem("last_username", dets.username);
    }

    console.log("login 2");
    let lastMsg = "";
    try {
      lastMsg = "Logging into server";
      const requestBody: any = { version: ver };
      if (accessTokenParam) {
        requestBody.accessToken = accessTokenParam;
      } else {
        requestBody.username = stripLauncherDevSuffix(dets.username);
        requestBody.password = dets.password;
      }

      const response = await httpPost("login", requestBody);
      console.log("response", response);
      const data = response;

      if (data.error) {
        const errMsg =
          typeof data.error === "string" ? data.error : String(data.error);

        // Suppress saved accessToken errrors
        if (!shouldSuppressErrorMessage(errMsg)) {
          setError(errMsg);
        }

        // Cleanup expired/invalid saved accessToken
        if (errMsg === API_ERROR.ACCESS_TOKEN) {
          localStorage.removeItem("accessToken");
        }

        return false;
      } else {
        const token = data.token;
        setToken(token);
        console.debug("got token " + token);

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
        } catch (wsError) {
          console.error("Failed to connect to websocket:", wsError);
          setError(
            "Failed to connect to game server. Run the launcher as administrator.",
          );
          return false;
        }

        setState("logged in");
        setPendingLaunch({
          username:
            (accessTokenParam ? data.username : undefined) ||
            stripLauncherDevSuffix(dets.username),
          otpOrPassword: data.otp ? data.otp.toString() : dets.password,
          serverAddress: getGameServerAddress(data.ip),
          createdCharacter: data.createdCharacter,
          createdCharacterRealm: data.createdCharacterRealm,
        });
        return true;
      }
    } catch (e: any) {
      setError("The gameserver is currently closed for connections ");
      console.error("ghmm login issue" + lastMsg, e);
      return false;
    }
    return false;
  };

  const tryAutoLogin = async () => {
    const storedAccessToken =
      localStorage.getItem("accessToken") ||
      (!isTauri ? await getBTToken() : undefined);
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
    const { config: cfg } = paramsRef.current;
    setError("");
    if (isTauri) {
      if (!pendingLaunch) {
        setError("Logged in, but missing launch info. Please log in again.");
        return;
      }
      try {
        const memEdits = await getMemEdits();
        const gamePath = await path.join(cfg.gamePath, "game1127.dll");
        const serverHostOrIp = getGameServerAddress(
          pendingLaunch.serverAddress,
        );
        const serverIp = await invoke<string>("resolve_hostname_to_ipv4", {
          host: serverHostOrIp,
        });
        const args: string[] = [
          gamePath,
          serverIp,
          pendingLaunch.username,
          pendingLaunch.otpOrPassword,
        ];
        if (pendingLaunch.createdCharacter) {
          args.push(pendingLaunch.createdCharacter);
          args.push((pendingLaunch.createdCharacterRealm ?? 0).toString());
        }
        if (
          isLinuxLauncher() &&
          (cfg.uiOptions?.linuxGameLaunchMode ?? "manual") === "manual"
        ) {
          setError(
            `Linux manual launch mode is waiting for DAoC. Start it with: ${buildManualLinuxCommand(
              args,
              cfg.uiOptions?.linuxWineExecutable ?? "wine",
              cfg.uiOptions?.linuxWinePrefix ?? "",
            )}`,
          );
        }
        await invoke("run_command", {
          args,
          charSelectCombos: memEdits.charSelectCombos,
          classButtons: memEdits.classButtons,
        });
        if (
          isLinuxLauncher() &&
          (cfg.uiOptions?.linuxGameLaunchMode ?? "manual") === "manual"
        ) {
          setError(
            `Waiting for DAoC in Wine. Start it with: ${buildManualLinuxCommand(
              args,
              cfg.uiOptions?.linuxWineExecutable ?? "wine",
              cfg.uiOptions?.linuxWinePrefix ?? "",
            )}`,
          );
        } else {
          setError("");
        }
        setState("ready to login");
      } catch (e: any) {
        console.error("Can't run command", e);
        const message =
          typeof e === "string" ? e : e?.message || "Failed to start the game.";
        setError(message);
      }
    } else {
      const params = new URLSearchParams(window.location.search);
      const redirectUrl = params.get("redirect");
      if (redirectUrl) {
        navigate(redirectUrl);
      }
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

  return {
    error,
    setError,
    autoLoginStatus,
    setAutoLoginStatus,
    pendingLaunch,
    login,
    tryAutoLogin,
    playNow,
    handleKeyDown,
    shouldSuppressErrorMessage,
  };
}
