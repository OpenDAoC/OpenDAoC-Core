import { spawn } from "node:child_process";

const [, , environment = "prod", target = "electron"] = process.argv;

const environments = {
  prod: {},
  local: {
    VITE_LAUNCHER_ENVIRONMENT: "local",
    VITE_SKIP_LAUNCHER_AUTO_UPDATE: "true",
    VITE_SKIP_CLIENT_PATCHING: process.env.VITE_SKIP_CLIENT_PATCHING ?? "false",
    VITE_SERVER_API_URL: "http://localhost:5000",
    VITE_SERVER_GAME_IP: "localhost",
    VITE_SERVER_WS_URL: "ws://localhost:5001",
    VITE_BTUI_CEF_MODE:
      process.platform === "win32" || process.platform === "linux"
        ? "true"
        : "false",
    BTUI_CEF_MODE:
      process.platform === "win32" || process.platform === "linux" ? "1" : "0",
  },
};

const targets = {
  electron: ["npm", ["run", "electron:dev"]],
  web: ["npx", ["vite"]],
};

if (!Object.hasOwn(environments, environment)) {
  console.error(`Unknown environment '${environment}'. Use 'prod' or 'local'.`);
  process.exit(1);
}

if (!Object.hasOwn(targets, target)) {
  console.error(`Unknown target '${target}'. Use 'electron' or 'web'.`);
  process.exit(1);
}

const [command, args] = targets[target];
const env = { ...process.env, ...environments[environment] };

console.log(`[bt-launcher] Starting ${target} in ${environment} mode.`);
if (environment === "local") {
  console.log(`[bt-launcher] API: ${env.VITE_SERVER_API_URL}`);
  console.log(`[bt-launcher] WS: ${env.VITE_SERVER_WS_URL}`);
}

const child =
  process.platform === "win32"
    ? spawn(
        "C:\\Windows\\System32\\cmd.exe",
        ["/d", "/s", "/c", [command, ...args].join(" ")],
        {
          stdio: "inherit",
          env,
        },
      )
    : spawn(command, args, { stdio: "inherit", env });

child.on("error", (error) => {
  console.error(error);
  process.exit(1);
});
child.on("exit", (code) => process.exit(code ?? 0));
