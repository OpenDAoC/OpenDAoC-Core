import { useEffect, useRef, useState } from "react";
import { getUpdater, type UpdateState } from "../runtime";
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
  const updaterInvoked = useRef(false);

  const applyState = (state: UpdateState) => {
    if (skipRequested.current) return;
    if (state.status === "downloading") {
      setUpdateProgress({
        patching: true,
        percent: Math.floor(state.percent ?? 0),
      });
    } else if (state.status === "downloaded") {
      setUpdateProgress({ patching: true, percent: 100 });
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

      setUpdateProgress({ patching: true, percent: 0 });
      const downloaded = await updater.download();
      applyState(downloaded);
      if (skipRequested.current || downloaded.status !== "downloaded") return;

      if (updaterInvoked.current) return;
      updaterInvoked.current = true;
      await updater.install();
    } catch (error) {
      console.error("[Updater] failed:", error);
      setUpdateProgress({ patching: false, percent: 0 });
    }
  };

  return {
    checkForUpdates,
    updateProgress,
    skipUpdater: () => {
      if (updaterInvoked.current) return;
      skipRequested.current = true;
      setUpdateProgress({ patching: false, percent: 0 });
    },
  };
}
