import { spawn } from "node:child_process";

const env = {
  ...process.env,
  VITE_SERVER_API_URL: "http://localhost:5000",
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