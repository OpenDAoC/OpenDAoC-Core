import { useRef, useState } from "react";
import { download } from "@tauri-apps/plugin-upload";
import { fetch } from "@tauri-apps/plugin-http";
import { invoke } from "@tauri-apps/api/core";
import { platform } from "@tauri-apps/plugin-os";
import { getVersion } from "@tauri-apps/api/app";
import { isTauri } from "../http/http";
import { shouldSkipLauncherAutoUpdate } from "../config";

const LAUNCHER_MANIFEST_URL = "https://patch.blackthorn-daoc.com/launcher.json";

interface LauncherManifest {
  newVersion: string;
  platforms: Record<string, { url: string; signature?: string }>;
}

function getPlatformKey(p: string): string {
  if (p === "linux" || p === "macos") return "unix";
  return p;
}

interface UseCheckForUpdatesParams {
  executableDirectory: React.MutableRefObject<string>;
}

export function useCheckForUpdates(_params: UseCheckForUpdatesParams) {
  const [updateProgress, setUpdateProgress] = useState<{
    patching: boolean;
    percent: number;
  }>({ patching: false, percent: 0 });
  const skipRequested = useRef<boolean>(false);

  const updaterInvoked = useRef<boolean>(false);

  const checkForUpdates = async (): Promise<void> => {
    if (!isTauri) return;
    if (skipRequested.current) {
      console.log("[Updater] skipped by user request");
      return;
    }
    if (shouldSkipLauncherAutoUpdate()) {
      console.log("[Updater] skipped launcher auto-update for local API");
      return;
    }

    try {
      const response = await fetch(LAUNCHER_MANIFEST_URL);
      if (!response.ok) {
        console.warn(`[Updater] manifest fetch failed: ${response.status}`);
        return;
      }

      const manifest: LauncherManifest = await response.json();
      if (skipRequested.current) {
        console.log("[Updater] skipped by user request");
        return;
      }
      const appVersion = await getVersion();

      if (!isUpdateAvailable(appVersion, manifest.newVersion)) {
        console.log(`[Updater] up to date (${appVersion})`);
        return;
      }

      console.log(
        `[Updater] update available: ${appVersion} → ${manifest.newVersion}`,
      );

      const currentPlatform = getPlatformKey(platform());
      const downloadUrl = manifest.platforms[currentPlatform]?.url;
      if (!downloadUrl) {
        console.warn(
          `[Updater] no download URL for platform: ${currentPlatform}`,
        );
        return;
      }

      const exePath: string = await invoke("get_exe_path");
      if (skipRequested.current) {
        console.log("[Updater] skipped by user request");
        return;
      }
      const exeDir = exePath.replace(/[\\/][^\\/]+$/, "");
      const sep = currentPlatform === "windows" ? "\\" : "/";
      const destination = `${exeDir}${sep}${currentPlatform === "windows" ? "BlackthornLauncherNew.exe" : "BlackthornLauncherNew"}`;

      setUpdateProgress({ patching: true, percent: 0 });

      await download(downloadUrl, destination, ({ progress, total }) => {
        if (skipRequested.current) {
          return;
        }
        const percent =
          total > 0 ? Math.min(Math.floor((progress / total) * 100), 99) : 0;
        setUpdateProgress({ patching: true, percent });
      });

      if (skipRequested.current) {
        setUpdateProgress({ patching: false, percent: 0 });
        console.log("[Updater] skipped by user request");
        return;
      }

      setUpdateProgress({ patching: true, percent: 100 });

      if (skipRequested.current) {
        setUpdateProgress({ patching: false, percent: 0 });
        console.log("[Updater] skipped by user request");
        return;
      }

      if (updaterInvoked.current) return;
      updaterInvoked.current = true;
      await invoke("run_updater");
    } catch (error) {
      console.error("[Updater] failed:", error);
      setUpdateProgress({ patching: false, percent: 0 });
    }
  };

  return {
    checkForUpdates,
    updateProgress,
    skipUpdater: () => {
      if (updaterInvoked.current) {
        return;
      }
      skipRequested.current = true;
      setUpdateProgress({ patching: false, percent: 0 });
    },
  };
}

function isUpdateAvailable(current: string, latest: string): boolean {
  const normalize = (v: string) =>
    v
      .split("-")[0]
      .split(".")
      .map((n) => parseInt(n, 10));

  const [cMaj = 0, cMin = 0, cPatch = 0] = normalize(current);
  const [lMaj = 0, lMin = 0, lPatch = 0] = normalize(latest);

  if (lMaj !== cMaj) return lMaj > cMaj;
  if (lMin !== cMin) return lMin > cMin;
  return lPatch > cPatch;
}
