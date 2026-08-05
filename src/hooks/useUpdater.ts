import { useEffect, useState } from "react";
import { getUpdater, type UpdateState } from "../runtime";
import { ask, message } from "../runtime/dialog";
import { isTauri } from "../http/http";
import { shouldSkipLauncherAutoUpdate } from "../config";

interface UseUpdaterParams {
  executableDirectory: React.MutableRefObject<string>;
}

export function useUpdater(_params: UseUpdaterParams) {
  const [checkForLauncherUpdatesMessage, setCheckForLauncherUpdatesMessage] =
    useState("Check for launcher updates");
  const [updateProgress, setUpdateProgress] = useState({
    patching: false,
    percent: 0,
  });

  const applyState = (state: UpdateState) => {
    if (state.status === "downloading") {
      setUpdateProgress({
        patching: false,
        percent: Math.floor(state.percent ?? 0),
      });
    } else if (state.status === "downloaded") {
      setUpdateProgress({ patching: false, percent: 100 });
      setCheckForLauncherUpdatesMessage("Update ready — restart launcher");
    } else if (state.status === "error") {
      setUpdateProgress({ patching: false, percent: 0 });
      setCheckForLauncherUpdatesMessage(state.message ?? "Update failed");
    }
  };

  useEffect(() => getUpdater()?.onEvent(applyState), []);

  const checkForUpdates = async () => {
    const updater = getUpdater();
    if (!isTauri || !updater) return;
    if (shouldSkipLauncherAutoUpdate()) return;

    try {
      setCheckForLauncherUpdatesMessage("Checking for launcher updates…");
      const checked = await updater.check();
      applyState(checked);
      if (checked.status === "not-available") {
        setCheckForLauncherUpdatesMessage("Your launcher is up to date");
        await message("You are on the latest version. Stay awesome!", {
          title: "No Update Available",
          kind: "info",
          okLabel: "OK",
        });
        return;
      }
      if (checked.status !== "available") return;

      const yes = await ask(
        `Update ${checked.version ?? "the launcher"} is available. Download it now?`,
        {
          title: "BT Update Available",
          kind: "info",
          okLabel: "Update",
          cancelLabel: "Cancel",
        },
      );
      if (!yes) return;

      setUpdateProgress({ patching: false, percent: 0 });
      const downloaded = await updater.download();
      applyState(downloaded);
      if (downloaded.status === "downloaded") {
        await message(
          "The launcher update is ready. Restart the launcher when convenient to use the latest version.",
          {
            title: "Launcher Update Ready",
            kind: "info",
            okLabel: "OK",
          },
        );
      }
    } catch (error) {
      console.error("[Updater] failed:", error);
      setUpdateProgress({ patching: false, percent: 0 });
    }
  };

  return { checkForLauncherUpdatesMessage, checkForUpdates, updateProgress };
}
