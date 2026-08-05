import { useEffect, useRef, useState } from "react";
import { getUpdater, type UpdateState } from "../runtime";
import { message } from "../runtime/dialog";
import { isTauri } from "../http/http";
import { shouldSkipLauncherAutoUpdate } from "../config";

interface UseCheckForUpdatesParams {
  executableDirectory: React.MutableRefObject<string>;
}

export function useCheckForUpdates(_params: UseCheckForUpdatesParams) {
  const [updateProgress, setUpdateProgress] = useState({
    patching: false,
    percent: 0,
  });
  const skipRequested = useRef(false);
  const restartNoticeShown = useRef(false);

  const showRestartNotice = () => {
    if (restartNoticeShown.current || skipRequested.current) return;
    restartNoticeShown.current = true;
    void message(
      "The launcher update is ready. Restart the launcher when convenient to use the latest version.",
      {
        title: "Launcher Update Ready",
        kind: "info",
        okLabel: "OK",
      },
    );
  };

  const applyState = (state: UpdateState) => {
    if (skipRequested.current) return;
    if (state.status === "downloading") {
      // Launcher updates download in the background so login and play remain
      // available while the package is staged.
      setUpdateProgress({ patching: false, percent: state.percent ?? 0 });
    } else if (state.status === "downloaded") {
      setUpdateProgress({ patching: false, percent: 100 });
      showRestartNotice();
    } else if (state.status === "error") {
      setUpdateProgress({ patching: false, percent: 0 });
      console.error("[Updater]", state.message);
    }
  };

  useEffect(() => getUpdater()?.onEvent(applyState), []);

  const checkForUpdates = async (): Promise<void> => {
    const updater = getUpdater();
    if (!isTauri || !updater || skipRequested.current) return;
    if (shouldSkipLauncherAutoUpdate()) {
      console.log("[Updater] skipped launcher auto-update for local API");
      return;
    }

    try {
      const checked = await updater.check();
      applyState(checked);
      if (checked.status !== "available" || skipRequested.current) return;

      setUpdateProgress({ patching: false, percent: 0 });
      const downloaded = await updater.download();
      applyState(downloaded);
    } catch (error) {
      console.error("[Updater] failed:", error);
      setUpdateProgress({ patching: false, percent: 0 });
    }
  };

  return {
    checkForUpdates,
    updateProgress,
    skipUpdater: () => {
      skipRequested.current = true;
      setUpdateProgress({ patching: false, percent: 0 });
    },
  };
}
