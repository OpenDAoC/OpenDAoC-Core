import { platform } from "@tauri-apps/plugin-os";
import { invoke } from "@tauri-apps/api/core";
import { isTauri } from "./http/http";

export type LauncherPlatform = "windows" | "linux" | "macos" | "web" | string;

export function getLauncherPlatform(): LauncherPlatform {
  if (!isTauri) {
    return "web";
  }

  try {
    return platform();
  } catch (_error) {
    return "web";
  }
}

export function isWindowsLauncher(): boolean {
  return getLauncherPlatform() === "windows";
}

export function isLinuxLauncher(): boolean {
  return getLauncherPlatform() === "linux";
}

export function supportsWindowsOverlayFocus(): boolean {
  return isWindowsLauncher();
}

export interface LinuxRuntimeStatus {
  isLinux: boolean;
  displayServer: string | null;
  x11Available: boolean;
  waylandDetected: boolean;
  umuRunAvailable: boolean;
  wineAvailable: boolean;
  selectedGameRunner: string | null;
}

export async function getLinuxRuntimeStatus(): Promise<LinuxRuntimeStatus> {
  if (!isTauri) {
    return {
      isLinux: false,
      displayServer: null,
      x11Available: false,
      waylandDetected: false,
      umuRunAvailable: false,
      wineAvailable: false,
      selectedGameRunner: null,
    };
  }

  try {
    return await invoke<LinuxRuntimeStatus>("get_linux_runtime_status");
  } catch (_error) {
    return {
      isLinux: false,
      displayServer: null,
      x11Available: false,
      waylandDetected: false,
      umuRunAvailable: false,
      wineAvailable: false,
      selectedGameRunner: null,
    };
  }
}
