import { spawn } from "node:child_process";

const env = {
  ...process.env,
  VITE_LAUNCHER_ENVIRONMENT: "local",
  VITE_SERVER_API_URL: "http://localhost:5000",
  VITE_SERVER_GAME_IP: "localhost",
  VITE_SERVER_WS_URL: "ws://localhost:5001",
  VITE_ENABLE_EMAIL_RECOVERY_UI: "false",
};

const child =
  process.platform === "win32"
    ? spawn(
        "C:\\Windows\\System32\\cmd.exe",
        ["/d", "/s", "/c", "npm run tauri dev"],
        {
          stdio: "inherit",
          env,
        },
      )
    : spawn("npm", ["run", "tauri", "dev"], {
        stdio: "inherit",
        env,
      });

child.on("error", (error) => {
  console.error(error);
  process.exit(1);
});

child.on("exit", (code) => {
  process.exit(code ?? 0);
});
