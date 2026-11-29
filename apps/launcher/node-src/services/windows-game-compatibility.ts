import path from "node:path";
import { resolveWindowsRegPath } from "./processes.ts";
import type { Environment, ProcessAdapter } from "./types.ts";

const APP_COMPAT_LAYERS_KEY =
  "HKCU\\Software\\Microsoft\\Windows NT\\CurrentVersion\\AppCompatFlags\\Layers";
const USER_GPU_PREFERENCES_KEY =
  "HKCU\\Software\\Microsoft\\DirectX\\UserGpuPreferences";
const REG_TIMEOUT_MS = 5_000;

export interface WindowsGameCompatibilityResult {
  gamePath: string;
  arm64ChpeDisabled: boolean;
  highPerformanceGpu: boolean;
  errors: string[];
}

/** Keep existing compatibility layers and add the Windows-on-ARM fix. */
export function mergeAppCompatLayers(value?: string): string {
  const current = value?.trim() ?? "";
  if (/\bARM64CHPEDISABLED\b/i.test(current)) return current;
  return current ? `${current} ARM64CHPEDISABLED` : "~ ARM64CHPEDISABLED";
}

/** Keep other per-game graphics preferences while selecting the high-power GPU. */
export function mergeUserGpuPreferences(value?: string): string {
  const preferences = (value ?? "")
    .split(";")
    .map((item) => item.trim())
    .filter((item) => item && !/^GpuPreference\s*=/i.test(item));
  preferences.push("GpuPreference=2");
  return preferences.map((item) => `${item};`).join("");
}

function readRegistryString(stdout: string): string | undefined {
  for (const line of stdout.split(/\r?\n/)) {
    const match = /\bREG_SZ\s+(.*)$/i.exec(line);
    if (match) return match[1].trim();
  }
  return undefined;
}

async function readRegistryValue(
  regPath: string,
  key: string,
  valueName: string,
  processes: Pick<ProcessAdapter, "run">,
): Promise<{ value?: string; error?: string }> {
  let result;
  try {
    result = await processes.run(regPath, ["query", key, "/v", valueName], {
      timeout: REG_TIMEOUT_MS,
      windowsHide: true,
    });
  } catch (error) {
    return { error: error instanceof Error ? error.message : String(error) };
  }
  // reg.exe returns 1 when the key/value does not exist, which is the normal
  // first-launch case. Other failures should not cause us to overwrite an
  // existing user setting that we could not read.
  if (result.exitCode !== 0 && result.exitCode !== 1)
    return { error: result.stderr || `reg query failed (${result.exitCode})` };
  return { value: readRegistryString(result.stdout) };
}

async function writeRegistryValue(
  regPath: string,
  key: string,
  valueName: string,
  value: string,
  processes: Pick<ProcessAdapter, "run">,
): Promise<string | undefined> {
  let result;
  try {
    result = await processes.run(
      regPath,
      ["add", key, "/v", valueName, "/t", "REG_SZ", "/d", value, "/f"],
      { timeout: REG_TIMEOUT_MS, windowsHide: true },
    );
  } catch (error) {
    return error instanceof Error ? error.message : String(error);
  }
  return result.exitCode === 0
    ? undefined
    : result.stderr || `reg add failed (${result.exitCode})`;
}

async function ensureRegistryValue(
  regPath: string,
  key: string,
  valueName: string,
  merge: (value?: string) => string,
  processes: Pick<ProcessAdapter, "run">,
): Promise<{ applied: boolean; error?: string }> {
  const current = await readRegistryValue(regPath, key, valueName, processes);
  if (current.error) return { applied: false, error: current.error };
  const desired = merge(current.value);
  if (current.value === desired) return { applied: true };
  const error = await writeRegistryValue(
    regPath,
    key,
    valueName,
    desired,
    processes,
  );
  return error ? { applied: false, error } : { applied: true };
}

/**
 * Prepare Windows to run Blackthorn's x86 D3D9 client on ARM and hybrid-GPU
 * systems. These are per-file HKCU preferences; Blackthorn's runtime patches
 * and in-game UI remain enabled.
 */
export async function applyWindowsGameCompatibility(
  gamePath: string,
  options: {
    processes: Pick<ProcessAdapter, "run">;
    environment?: Environment;
  },
): Promise<WindowsGameCompatibilityResult> {
  const normalizedPath = path.win32.normalize(gamePath.trim());
  const result: WindowsGameCompatibilityResult = {
    gamePath: normalizedPath,
    arm64ChpeDisabled: false,
    highPerformanceGpu: false,
    errors: [],
  };
  if (!gamePath.trim()) {
    result.errors.push("The game path is empty.");
    return result;
  }

  const regPath = resolveWindowsRegPath(options.environment);
  const settings = [
    {
      key: APP_COMPAT_LAYERS_KEY,
      merge: mergeAppCompatLayers,
      set: (applied: boolean) => {
        result.arm64ChpeDisabled = applied;
      },
    },
    {
      key: USER_GPU_PREFERENCES_KEY,
      merge: mergeUserGpuPreferences,
      set: (applied: boolean) => {
        result.highPerformanceGpu = applied;
      },
    },
  ];
  for (const setting of settings) {
    const settingResult = await ensureRegistryValue(
      regPath,
      setting.key,
      normalizedPath,
      setting.merge,
      options.processes,
    );
    setting.set(settingResult.applied);
    if (settingResult.error) result.errors.push(settingResult.error);
  }
  return result;
}
