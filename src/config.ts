type LauncherEnvironment = "prod" | "local";

const PROD_SERVER_API_URL = "https://game-prod.blackthorn-daoc.com/api";
const PROD_SERVER_GAME_IP = "game-prod.blackthorn-daoc.com";
const PROD_SERVER_WS_URL = "wss://game-prod.blackthorn-daoc.com/ws";
const LOCAL_SERVER_API_URL = "http://localhost:5000";
const LOCAL_SERVER_WS_URL = "ws://localhost:5001";

const env = import.meta.env;
const environment = (env.VITE_LAUNCHER_ENVIRONMENT ??
  "prod") as LauncherEnvironment;
const defaultServerApiUrl =
  environment === "local" ? LOCAL_SERVER_API_URL : PROD_SERVER_API_URL;
const defaultServerGameIp =
  environment === "local" ? "localhost" : PROD_SERVER_GAME_IP;
const defaultServerWsUrl =
  environment === "local" ? LOCAL_SERVER_WS_URL : PROD_SERVER_WS_URL;
const serverApiUrl = env.VITE_SERVER_API_URL ?? defaultServerApiUrl;
const serverWsUrl = env.VITE_SERVER_WS_URL ?? defaultServerWsUrl;

const trimTrailingSlash = (value: string) => value.replace(/\/+$/, "");
const trimSlashes = (value: string) => value.replace(/^\/+|\/+$/g, "");
const readBoolean = (value: string | undefined, defaultValue = false) => {
  if (value === undefined) return defaultValue;
  return value.toLowerCase() === "true";
};

export const CONFIG = {
  ENVIRONMENT: environment,
  SERVER_API_URL: trimTrailingSlash(serverApiUrl),
  DEV_SERVER_API_URL: trimTrailingSlash(serverApiUrl),
  SERVER_GAME_IP: env.VITE_SERVER_GAME_IP ?? defaultServerGameIp,

  SERVER_WS_URL: trimTrailingSlash(serverWsUrl),
  DEV_SERVER_WS_URL: trimTrailingSlash(serverWsUrl),
  DEV_WS_SERVER_IP: trimTrailingSlash(serverWsUrl),
  ENABLE_EMAIL_RECOVERY_UI: readBoolean(
    env.VITE_ENABLE_EMAIL_RECOVERY_UI,
    true,
  ),
};

export const getApiUrl = (path: string): string => {
  const normalizedPath = trimSlashes(path);
  return normalizedPath
    ? `${CONFIG.SERVER_API_URL}/${normalizedPath}`
    : CONFIG.SERVER_API_URL;
};

export const getLauncherHubUrl = (): string => getApiUrl("launcherhub");

export const shouldSkipLauncherAutoUpdate = (): boolean => {
  return CONFIG.ENVIRONMENT === "local";
};
