import { execFileSync, spawn } from "node:child_process";
import { existsSync, readdirSync } from "node:fs";
import path from "node:path";

const [, , environment = "prod", target = "tauri"] = process.argv;

const environments = {
  prod: {},
  local: {
    VITE_LAUNCHER_ENVIRONMENT: "local",
    VITE_SKIP_LAUNCHER_AUTO_UPDATE: "true",
    VITE_SERVER_API_URL: "http://localhost:5000",
    VITE_SERVER_GAME_IP: "localhost",
    VITE_SERVER_WS_URL: "ws://localhost:5001",
  },
};

const targets = {
  tauri: ["npm", ["run", "tauri", "dev"]],
  web: ["npx", ["vite"]],
};

function getLatestMsvcToolPath(relativeToolPath) {
  const vswherePath =
    "C:\\Program Files (x86)\\Microsoft Visual Studio\\Installer\\vswhere.exe";

  if (!existsSync(vswherePath)) {
    return null;
  }

  try {
    const rawInstallations = execFileSync(
      vswherePath,
      ["-latest", "-products", "*", "-format", "json"],
      { encoding: "utf8" },
    );
    const [installation] = JSON.parse(rawInstallations);

    if (!installation?.installationPath) {
      return null;
    }

    const msvcRoot = path.join(
      installation.installationPath,
      "VC",
      "Tools",
      "MSVC",
    );

    if (!existsSync(msvcRoot)) {
      return null;
    }

    const [latestToolset] = readdirSync(msvcRoot, { withFileTypes: true })
      .filter((entry) => entry.isDirectory())
      .map((entry) => entry.name)
      .sort((left, right) => right.localeCompare(left, undefined, { numeric: true }));

    if (!latestToolset) {
      return null;
    }

    const toolPath = path.join(msvcRoot, latestToolset, ...relativeToolPath);
    return existsSync(toolPath) ? toolPath : null;
  } catch {
    return null;
  }
}

// The workaround below exists because aws-lc-sys (rustls' crypto backend) asks
// CMake for the Visual Studio generator matching the newest installed VS. A
// CMake older than that VS release does not know the generator and the build
// dies with "Could not create named generator Visual Studio <major> <year>".
// When CMake does know it, prefer it: the NMake fallback builds serially and is
// dramatically slower.
function cmakeSupportsLatestVisualStudioGenerator() {
  const vsMajor = getLatestVisualStudioMajorVersion();

  if (!vsMajor) {
    return false;
  }

  try {
    const help = execFileSync("cmake", ["--help"], { encoding: "utf8" });
    return new RegExp(`Visual Studio ${vsMajor} \\d{4}`).test(help);
  } catch {
    return false;
  }
}

// -prerelease matters: cc-rs and CMake both see Insiders/preview installs, so a
// check that ignores them would report the wrong Visual Studio version.
function getLatestVisualStudioMajorVersion() {
  const vswherePath =
    "C:\\Program Files (x86)\\Microsoft Visual Studio\\Installer\\vswhere.exe";

  if (!existsSync(vswherePath)) {
    return null;
  }

  try {
    const version = execFileSync(
      vswherePath,
      [
        "-latest",
        "-prerelease",
        "-products",
        "*",
        "-property",
        "installationVersion",
      ],
      { encoding: "utf8" },
    ).trim();

    const [major] = version.split(".");
    return /^\d+$/.test(major) ? major : null;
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

  if (cmakeSupportsLatestVisualStudioGenerator()) {
    return;
  }

  const nmakePath = getLatestMsvcToolPath([
    "bin",
    "Hostx64",
    "x64",
    "nmake.exe",
  ]);

  if (!nmakePath) {
    return;
  }

  env.CMAKE_GENERATOR = "NMake Makefiles";
  env.CMAKE_MAKE_PROGRAM ??= nmakePath;

  const clPath = getLatestMsvcToolPath(["bin", "Hostx64", "x64", "cl.exe"]);
  if (clPath) {
    env.CMAKE_C_COMPILER ??= clPath;
    env.CMAKE_CXX_COMPILER ??= clPath;
  }

  console.log(`[bt-launcher] Using Windows CMake generator: ${env.CMAKE_GENERATOR}`);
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
