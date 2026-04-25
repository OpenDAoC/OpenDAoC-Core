export const CONFIG = {
  SERVER_API_URL:
    import.meta.env.VITE_SERVER_API_URL ??
    "https://game-prod.blackthorn-daoc.com/api",
  DEV_SERVER_API_URL: "http://localhost:5000/api",

  SERVER_GAME_IP:
    import.meta.env.VITE_SERVER_GAME_IP ?? "game-prod.blackthorn-daoc.com",

  SERVER_WS_URL:
    import.meta.env.VITE_SERVER_WS_URL ??
    "wss://game-prod.blackthorn-daoc.com/ws",
  DEV_SERVER_WS_URL: "ws://localhost:5001",
};
/*
export const CONFIG = {
  SERVER_API_URL: "http://localhost:5000",
  DEV_SERVER_API_URL: "http://localhost:5000",
  SERVER_GAME_IP: "localhost",

  SERVER_WS_URL: "ws://localhost:5001",
  DEV_SERVER_WS_URL: "ws://localhost:5001",
  DEV_WS_SERVER_IP: "ws://localhost:5001",
};
*/
export const shouldSkipLauncherAutoUpdate = (): boolean => {
  return CONFIG.SERVER_API_URL.includes("localhost");
};
