import { invoke, platform } from "./runtime";
import { isTauri } from "./http/http";

export type LauncherPlatform = "windows" | "linux" | "macos" | "web" | string;

export function getLauncherPlatform(): LauncherPlatform {
  if (!isTauri && !window.blackthorn) {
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
  wineAvailable: boolean;
  selectedGameRunner: string | null;
}

export interface LinuxWinePreflightResult {
  ready: boolean;
  executable: string;
  prefix: string | null;
  prefixArchitecture: "win32" | "win64" | null;
  checks: Array<{
    key: "executable" | "version" | "prefix" | "windowsRuntime" | "gamePath";
    status: "pass" | "warning" | "fail";
    message: string;
  }>;
}

export async function checkLinuxWineSetup(options: {
  wineExecutable: string;
  winePrefix: string;
  gamePath: string;
}): Promise<LinuxWinePreflightResult> {
  return invoke<LinuxWinePreflightResult>("check_linux_wine_setup", options);
}

export async function getLinuxRuntimeStatus(): Promise<LinuxRuntimeStatus> {
  if (!isTauri && !window.blackthorn) {
    return {
      isLinux: false,
      displayServer: null,
      x11Available: false,
      waylandDetected: false,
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
      wineAvailable: false,
      selectedGameRunner: null,
    };
  }
}

export async function getChatInputTopY(): Promise<number | null> {
  if ((!isTauri && !window.blackthorn) || !isWindowsLauncher()) {
    return null;
  }

  try {
    return await invoke<number | null>("get_chat_input_top_y");
  } catch (_error) {
    return null;
  }
}

export type ChatInputTextEncoding = "latin1" | "utf16";

export interface ChatInputTextAddress {
  address: number;
  addressHex: string;
  encoding: ChatInputTextEncoding;
  currentText: string;
  adapterAddress?: number | null;
  adapterAddressHex?: string | null;
}

export async function findChatInputTextAddress(
  probe: string,
): Promise<ChatInputTextAddress | null> {
  if (
    (!isTauri && !window.blackthorn) ||
    !isWindowsLauncher() ||
    !probe.trim()
  ) {
    return null;
  }

  try {
    return await invoke<ChatInputTextAddress | null>(
      "find_chat_input_text_address",
      { probe },
    );
  } catch (_error) {
    return null;
  }
}

export async function getChatInputTextAddress(): Promise<ChatInputTextAddress | null> {
  if ((!isTauri && !window.blackthorn) || !isWindowsLauncher()) {
    return null;
  }

  try {
    return await invoke<ChatInputTextAddress | null>(
      "get_chat_input_text_address",
    );
  } catch (_error) {
    return null;
  }
}

export async function readChatInputText(
  address: number,
  encoding: ChatInputTextEncoding,
  maxChars = 256,
): Promise<string> {
  if ((!isTauri && !window.blackthorn) || !isWindowsLauncher() || !address) {
    return "";
  }

  try {
    return await invoke<string>("read_chat_input_text", {
      address,
      encoding,
      maxChars,
    });
  } catch (_error) {
    return "";
  }
}
