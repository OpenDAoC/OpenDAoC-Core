import { execFileSync, spawn } from "node:child_process";
import { existsSync } from "node:fs";

const [, , environment = "prod", target = "tauri"] = process.argv;

const environments = {
  prod: {},
  local: {
    VITE_LAUNCHER_ENVIRONMENT: "local",
    VITE_SERVER_API_URL: "http://localhost:5000",
    VITE_SERVER_GAME_IP: "localhost",
    VITE_SERVER_WS_URL: "ws://localhost:5001",
    VITE_BTUI_CEF_MODE: process.platform === "win32" ? "true" : "false",
    BTUI_CEF_MODE: process.platform === "win32" ? "1" : "0",
  },
};

const targets = {
  tauri: ["npm", ["run", "tauri", "dev"]],
  web: ["npx", ["vite"]],
};

function getVisualStudio2022Path() {
  const vswherePath =
    "C:\\Program Files (x86)\\Microsoft Visual Studio\\Installer\\vswhere.exe";

  if (!existsSync(vswherePath)) {
    return null;
  }

  try {
    const installationPath = execFileSync(
      vswherePath,
      [
        "-latest",
        "-products",
        "*",
        "-version",
        "[17.0,18.0)",
        "-requires",
        "Microsoft.VisualStudio.Component.VC.Tools.x86.x64",
        "-property",
        "installationPath",
      ],
      { encoding: "utf8" },
    ).trim();
    return installationPath || null;
  } catch {
    return null;
  }
}

function applyWindowsTauriToolchainWorkaround(env, target) {
  if (process.platform !== "win32" || target !== "tauri") {
    return;
  }

  if (env.CMAKE_GENERATOR || env.AWS_LC_SYS_CMAKE_GENERATOR) {
    return;
  }

  const installationPath = getVisualStudio2022Path();
  if (!installationPath) {
    return;
  }

  // Pin Cargo's native dependencies to the supported VS 2022 toolchain.
  // Selecting the newest installed MSVC can choose VS 2026, and switching
  // between NMake and Visual Studio generators corrupts an existing CMake
  // build directory with a generator mismatch.
  env.CMAKE_GENERATOR = "Visual Studio 17 2022";
  env.CMAKE_GENERATOR_INSTANCE ??= installationPath;
  env.CMAKE_GENERATOR_PLATFORM ??= "x64";

  console.log(
    `[bt-launcher] Using Windows CMake generator: ${env.CMAKE_GENERATOR} (${installationPath})`,
  );
}

if (!Object.hasOwn(environments, environment)) {
  console.error(`Unknown environment '${environment}'. Use 'prod' or 'local'.`);
  process.exit(1);
}

if (!Object.hasOwn(targets, target)) {
  console.error(`Unknown target '${target}'. Use 'tauri' or 'web'.`);
  process.exit(1);
}

const [command, args] = targets[target];
const env = {
  ...process.env,
  ...environments[environment],
};

applyWindowsTauriToolchainWorkaround(env, target);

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
    : spawn(command, args, {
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
