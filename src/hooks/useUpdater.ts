import { useEffect, useRef, useState } from "react";
import { getVersion } from "@tauri-apps/api/app";
import { download } from "@tauri-apps/plugin-upload";
import { fetch } from "@tauri-apps/plugin-http";
import { invoke } from "@tauri-apps/api/core";
import { ask, message } from "@tauri-apps/plugin-dialog";
import { platform } from "@tauri-apps/plugin-os";
import { getCurrentWindow } from "@tauri-apps/api/window";
import { isTauri } from "../http/http";
import { shouldSkipLauncherAutoUpdate } from "../config";
import { useListen } from "./useListen";

interface UseUpdaterParams {
  executableDirectory: React.MutableRefObject<string>;
}

export function useUpdater({ executableDirectory }: UseUpdaterParams) {
  const [checkForLauncherUpdatesMessage, setCheckForLauncherUpdatesMessage] =
    useState<string>("Check for launcher updates");
  const [updateProgress, setUpdateProgress] = useState<{
    patching: boolean;
    percent: number;
  }>({ patching: false, percent: 0 });
  const calledUpdater = useRef<boolean>(false);

  const checkForUpdates = async () => {
    if (!isTauri) return;
    if (shouldSkipLauncherAutoUpdate()) {
      console.log("[Updater] skipped launcher auto-update for local API");
      return;
    }

    try {
      const response = await fetch(
        "https://patch.blackthorn-daoc.com/launcher.json",
      );
      const data = await response.json();
      console.debug("[Updater] got data: " + JSON.stringify(data));
      const appVersion = await getVersion();
      const currentVersions = appVersion.split(".");
      console.debug("Current Version: " + currentVersions.join("."));
      if (currentVersions[2].includes("-")) {
        console.debug("[Updater] got debug build");
        currentVersions[2] = currentVersions[2].split("-")[0];
      }
      const newVersions = data.newVersion.split(".");
      const currentPlatform = platform();
      console.debug(
        "[Updater] Current platform: " +
          currentPlatform +
          " new version: " +
          data.newVersion,
      );
      const majorCurr = parseInt(currentVersions[1]);
      const minorCurr = parseInt(currentVersions[2]);
      const majorNew = parseInt(newVersions[1]);
      const minorNew = parseInt(newVersions[2]);
      if (majorCurr >= majorNew && minorCurr >= minorNew) {
        console.log("No update available");
        setCheckForLauncherUpdatesMessage("Your launcher is up to date");
        return;
      } else if (majorCurr < majorNew || minorCurr < minorNew) {
        const yes = await ask(
          "Update to " +
            data.version +
            " is available!\n\nRelease notes: " +
            data.patchNotes,
          {
            title: "BT Update Available",
            kind: "info",
            okLabel: "Update",
            cancelLabel: "Cancel",
          },
        );
        if (yes) {
          await download(
            data.platforms[currentPlatform].url,
            currentPlatform === "windows"
              ? ".\\BlackthornLauncherNew.exe"
              : "./BlackthornLauncherNew",
            ({ progress, total }) =>
              console.debug(
                "Downloaded " + progress + " of " + total + " bytes",
              ),
          );
          await invoke("run_updater");
        }
      } else {
        await message("You are on the latest version. Stay awesome!", {
          title: "No Update Available",
          kind: "info",
          okLabel: "OK",
        });
      }
    } catch (ex) {
      console.error(ex);
    }
  };

  const handleDownloadProgressUpdate = async (wspayload: any) => {
    console.log("Download progress", wspayload);
    const percent = Number(wspayload.payload);
    setUpdateProgress({ patching: true, percent });
    if (percent >= 1000) {
      console.log(
        "Running patcher",
        executableDirectory.current + "\\BlackthornLauncherUpdater.exe",
      );
      if (calledUpdater.current) return;
      calledUpdater.current = true;
      await invoke("run_command_async", {
        command: "BlackthornLauncherUpdater.exe",
        args: [],
      });
      console.log("ran updater");
      getCurrentWindow().close();
    }
  };

  useListen("update-progress", handleDownloadProgressUpdate);
  useListen("tauri://update-status", (wspayload: any) => {
    console.log("update-status", wspayload);
  });

  return {
    checkForLauncherUpdatesMessage,
    checkForUpdates,
    updateProgress,
  };
}
