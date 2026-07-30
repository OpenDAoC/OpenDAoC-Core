import type { Environment, Platform, ProcessAdapter } from "./types.ts";

export interface LinuxRuntimeStatus {
  isLinux: boolean;
  displayServer: "x11" | "wayland" | null;
  x11Available: boolean;
  waylandDetected: boolean;
  wineAvailable: boolean;
  selectedGameRunner: string | null;
}

export async function getLinuxRuntimeStatus(
  processes: Pick<ProcessAdapter, "commandExists">,
  platform: Platform = process.platform,
  environment: Environment = process.env,
): Promise<LinuxRuntimeStatus> {
  if (platform !== "linux") {
    return {
      isLinux: false,
      displayServer: null,
      x11Available: false,
      waylandDetected: false,
      wineAvailable: false,
      selectedGameRunner: null,
    };
  }
  const x11Available = Boolean(environment.DISPLAY);
  const waylandDetected = Boolean(environment.WAYLAND_DISPLAY);
  const wineCommand = environment.BT_LAUNCHER_WINE_BINARY?.trim() || "wine";
  const wineAvailable = await processes.commandExists(wineCommand);
  return {
    isLinux: true,
    displayServer: waylandDetected ? "wayland" : x11Available ? "x11" : null,
    x11Available,
    waylandDetected,
    wineAvailable,
    selectedGameRunner: wineCommand,
  };
}

export async function resolveLinuxGameRunner(
  processes: Pick<ProcessAdapter, "commandExists">,
  environment: Environment = process.env,
): Promise<string> {
  const configured =
    environment.BT_LAUNCHER_WINE_BINARY?.trim() ||
    environment.BT_LAUNCHER_GAME_RUNNER?.trim();
  if (configured) return configured;
  if (await processes.commandExists("wine")) return "wine";
  throw new Error(
    "Wine was not found. Install wine or configure the Wine executable in launcher settings.",
  );
}
