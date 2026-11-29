import path from "node:path";
import { findSignature } from "../services/memory-patch.ts";
import {
  applyGameStartupBranding,
  applyLiveGameBranding,
} from "./game-branding.ts";
import {
  applyCameraDistancePatch,
  applyNpcUpdateTimeoutPatch,
  applyCharacterSelectPatches,
  applyClassicIconsDefaultPatch,
  applyMultipleInstancesPatch,
  applySpellEffectsDisplayMessagePatch,
  applyWorldEntryDelayPatch,
} from "./game-patches.ts";
import { applyNameplatePatch } from "./nameplate-patch.ts";
import { applyNameplateTablePatch } from "./nameplate-table-patch.ts";
import { applyDrawDistanceStartupPatch } from "./draw-distance-patch.ts";
import { applyInstrumentScaleStartupPatch } from "./instrument-scale-patch.ts";
import { applyStatsPanelStartupPatch } from "./stats-panel-patch.ts";
import { applyMinimapZoneTitlePatch } from "./minimap-zone-title-patch.ts";
import { applyTooltipStartupPatch } from "./tooltip-patch.ts";
import { applyRealmWarRelicMapPatch } from "./realmwar-relic-patch.ts";
import { applySiegeVehiclePatch } from "./siege-vehicle-patch.ts";
import { applyWorldEntryAcceleration } from "./world-entry-acceleration.ts";
import type { Win32Api } from "./win32-types.ts";

const FIXED_GAME_IMAGE_BASE = 0x00400000n;

export interface NativeGameLaunchRequest {
  gamePath: string;
  ip: string;
  port: number;
  account: string;
  password: string;
  character?: string;
  realm?: string;
  iconPath: string;
  disableRuntimePatches?: boolean;
  monsterRange?: number;
  charSelectOffsets?: readonly unknown[];
  classButtonOffsets?: readonly unknown[];
  btuiRegistryPath?: string;
  launcherConfigPath?: string;
  clipboardPasteEnabled?: boolean;
  /** btui_stats_panel.dll to load at startup: the resizable Stats panel. */
  statsPanelDllPath?: string;
  /** Start exports of statsPanelDllPath to call; the Stats panel's alone when omitted. */
  statsPanelStartExports?: string[];
  /** Off: keep the stock DAoC item tooltip (no native tooltip patch). */
  itemTooltipsEnabled?: boolean;
  /** Lift the client's two-copies limit (tooling that runs many clients). */
  allowManyInstances?: boolean;
}

export function quoteWindowsArgument(value: string): string {
  if (!/[\s"]/u.test(value)) return value;
  return `"${value.replace(/(\\*)"/g, '$1$1\\"').replace(/(\\+)$/g, "$1$1")}"`;
}

export function buildWindowsDaocCommandLine(
  request: NativeGameLaunchRequest,
): string {
  const host = request.ip.includes("localhost") ? "127.0.0.1" : request.ip;
  const args = [
    request.gamePath,
    host,
    String(request.port),
    "42",
    request.account,
    request.password,
  ];
  if (request.character?.trim() && request.realm?.trim()) {
    args.push(request.character, request.realm);
  }
  return args.map(quoteWindowsArgument).join(" ");
}

function applyEncryptionPatch(api: Win32Api, pid: number): void {
  const start = 0x40f000n;
  const handle = api.openProcess(pid, 0x0400 | 0x0010 | 0x0020 | 0x0008);
  try {
    const bytes = api.readProcessMemory(handle, start, 0x5000);
    const signature = [
      80,
      199,
      5,
      null,
      null,
      null,
      null,
      2,
      0,
      0,
      0,
      232,
      null,
      null,
      null,
      null,
      89,
      199,
      5,
      null,
      null,
      null,
      null,
      3,
      0,
      0,
      0,
    ] as const;
    let matches = findSignature(bytes, signature);
    if (matches.length === 0) {
      const alreadyPatched: Array<number | null> = [...signature];
      alreadyPatched[7] = 1;
      alreadyPatched[23] = 1;
      matches = findSignature(bytes, alreadyPatched);
      if (matches.length === 1) return;
    }
    if (matches.length !== 1)
      throw new Error(`Encryption signature matches=${matches.length}.`);
    for (const relative of [7, 23]) {
      const address = start + BigInt(matches[0] + relative);
      api.withWritableMemory(handle, address, 1, () =>
        api.writeProcessMemory(handle, address, Buffer.from([1])),
      );
    }
  } finally {
    api.closeHandle(handle);
  }
}

function usesEmbeddedRsaKey(gamePath: string): boolean {
  return path.basename(gamePath).toLowerCase() === "game1127.dll";
}

async function waitForExit(api: Win32Api, handle: unknown): Promise<number> {
  for (;;) {
    const code = api.pollProcessExit(handle);
    if (code !== null) return code;
    await new Promise((resolve) => setTimeout(resolve, 500));
  }
}

export async function launchWindowsGameSuspended(
  api: Win32Api,
  request: NativeGameLaunchRequest,
): Promise<{ processId: number; exit: Promise<number> }> {
  const environment =
    request.btuiRegistryPath ||
    request.launcherConfigPath ||
    request.clipboardPasteEnabled !== undefined
      ? {
          ...globalThis.process.env,
          ...(request.btuiRegistryPath
            ? { BTUI_MVP_REGISTRY_PATH: request.btuiRegistryPath }
            : {}),
          ...(request.launcherConfigPath
            ? { BTUI_LAUNCHER_CONFIG_PATH: request.launcherConfigPath }
            : {}),
          ...(request.clipboardPasteEnabled !== undefined
            ? {
                BTUI_CLIPBOARD_PASTE_ENABLED: request.clipboardPasteEnabled
                  ? "1"
                  : "0",
              }
            : {}),
        }
      : undefined;
  const process = api.createSuspendedProcess(
    request.gamePath,
    buildWindowsDaocCommandLine(request),
    path.dirname(request.gamePath),
    environment,
  );
  let resumed = false;
  try {
    if (!request.disableRuntimePatches) {
      // Reserve the tooltip's fixed address before relocatable draw-distance
      // allocations can occupy it.
      if (request.itemTooltipsEnabled !== false)
        applyTooltipStartupPatch(api, process.processId);
      if (
        globalThis.process.env.BT_LAUNCHER_DISABLE_DRAW_DISTANCE_PATCH !== "1"
      )
        applyDrawDistanceStartupPatch(api, process.processId);
      applyInstrumentScaleStartupPatch(api, process.processId);
      if (request.statsPanelDllPath)
        try {
          applyStatsPanelStartupPatch(
            api,
            process.processId,
            request.statsPanelDllPath,
            request.statsPanelStartExports,
          );
        } catch (error) {
          // Optional: without it the game keeps its stock Stats panel and
          // character select list.
          console.warn("DAoC stats panel patch failed", error);
        }
    }
    if (!usesEmbeddedRsaKey(request.gamePath)) {
      try {
        applyEncryptionPatch(api, process.processId);
      } catch (error) {
        console.warn(
          "DAoC encryption patch failed; preserving legacy best-effort behavior",
          error,
        );
      }
    }
    if (!request.disableRuntimePatches) {
      await applyGameStartupBranding(api, process.processId, request.iconPath);
      applyClassicIconsDefaultPatch(api, process.processId);
      if (request.allowManyInstances)
        applyMultipleInstancesPatch(api, process.processId);
      applyCameraDistancePatch(api, process.processId, FIXED_GAME_IMAGE_BASE);
      applyNpcUpdateTimeoutPatch(api, process.processId, FIXED_GAME_IMAGE_BASE);
      applyWorldEntryDelayPatch(api, process.processId, FIXED_GAME_IMAGE_BASE);
      if (!applyWorldEntryAcceleration(api, process.processId))
        console.warn(
          "World-entry acceleration skipped for incompatible client code.",
        );
      applySpellEffectsDisplayMessagePatch(
        api,
        process.processId,
        FIXED_GAME_IMAGE_BASE,
      );
      applyMinimapZoneTitlePatch(api, process.processId, FIXED_GAME_IMAGE_BASE);
      applyRealmWarRelicMapPatch(api, process.processId, FIXED_GAME_IMAGE_BASE);
      // The image is mapped before a suspended process is returned, but the
      // loader has not populated Toolhelp's module list yet. Client 1.127 is a
      // fixed-base 32-bit image, as required by the absolute startup patches.
      applyNameplateTablePatch(api, process.processId, FIXED_GAME_IMAGE_BASE);
      try {
        applySiegeVehiclePatch(api, process.processId, FIXED_GAME_IMAGE_BASE);
      } catch (error) {
        // Keep this optional runtime adjustment best-effort, like the Linux
        // patcher, so a supported client can still launch if its collision
        // state was changed by another tool.
        console.warn("DAoC siege vehicle patch failed", error);
      }
      if (request.monsterRange !== undefined)
        try {
          applyNameplatePatch(
            api,
            process.processId,
            request.monsterRange,
            FIXED_GAME_IMAGE_BASE,
          );
        } catch (error) {
          console.warn("DAoC nameplate distance patch failed", error);
        }
    }
    api.resumeThread(process.threadHandle);
    resumed = true;
    api.closeHandle(process.threadHandle);
    if (!request.disableRuntimePatches) {
      void applyLiveGameBranding(
        api,
        process.processId,
        request.iconPath,
      ).catch((error) => console.warn("DAoC live branding failed", error));
      void (async () => {
        const deadline = Date.now() + 30_000;
        do {
          try {
            applyCharacterSelectPatches(
              api,
              process.processId,
              request.charSelectOffsets ?? [],
              request.classButtonOffsets ?? [],
            );
            return;
          } catch (error) {
            if (Date.now() >= deadline) {
              console.error("DAoC character-select patches failed", error);
              return;
            }
            await new Promise((resolve) => setTimeout(resolve, 1_000));
          }
        } while (true);
      })();
    }
    const exit = waitForExit(api, process.processHandle).finally(() =>
      api.closeHandle(process.processHandle),
    );
    return { processId: process.processId, exit };
  } catch (error) {
    if (!resumed) {
      try {
        api.terminateProcess(process.processHandle, 1);
      } catch {}
      try {
        api.closeHandle(process.threadHandle);
      } catch {}
      try {
        api.closeHandle(process.processHandle);
      } catch {}
    }
    throw error;
  }
}
