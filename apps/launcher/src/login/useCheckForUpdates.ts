import { useEffect, useRef, useState } from "react";
import { getUpdater, type UpdateState } from "../runtime";
import { isTauri } from "../http/http";
import { shouldSkipLauncherAutoUpdate } from "../config";

interface UseCheckForUpdatesParams {
  executableDirectory: React.MutableRefObject<string>;
}

export type LauncherUpdateProgress = {
  patching: boolean;
  percent: number;
  phase: "downloading" | "restarting";
  countdown: number | null;
};

export function useCheckForUpdates(_params: UseCheckForUpdatesParams) {
  const [updateProgress, setUpdateProgress] = useState<LauncherUpdateProgress>({
    patching: false,
    percent: 0,
    phase: "downloading",
    countdown: null,
  });
  const skipRequested = useRef(false);
  const installScheduled = useRef(false);
  const installTimer = useRef<ReturnType<typeof setTimeout> | null>(null);
  const countdownTimer = useRef<ReturnType<typeof setInterval> | null>(null);

  const clearInstallTimers = () => {
    if (installTimer.current) {
      clearTimeout(installTimer.current);
      installTimer.current = null;
    }
    if (countdownTimer.current) {
      clearInterval(countdownTimer.current);
      countdownTimer.current = null;
    }
  };

  const scheduleInstall = () => {
    if (skipRequested.current || installScheduled.current) return;

    installScheduled.current = true;
    setUpdateProgress({
      patching: true,
      percent: 100,
      phase: "restarting",
      countdown: 5,
    });
    countdownTimer.current = setInterval(() => {
      setUpdateProgress((current) => ({
        ...current,
        countdown: Math.max((current.countdown ?? 1) - 1, 0),
      }));
    }, 1000);
    installTimer.current = setTimeout(() => {
      clearInstallTimers();
      const updater = getUpdater();
      if (!updater) return;
      void updater.install().catch((error) => {
        installScheduled.current = false;
        setUpdateProgress({
          patching: false,
          percent: 0,
          phase: "downloading",
          countdown: null,
        });
        console.error("[Updater] failed to install downloaded update:", error);
      });
    }, 5000);
  };

  const applyState = (state: UpdateState) => {
    if (skipRequested.current) return;
    if (state.status === "downloading") {
      // Keep the launcher update visible while the package is staged so the
      // user can see exactly how far the download has progressed.
      setUpdateProgress({
        patching: true,
        percent: state.percent ?? 0,
        phase: "downloading",
        countdown: null,
      });
    } else if (state.status === "downloaded") {
      scheduleInstall();
    } else if (state.status === "error") {
      setUpdateProgress({
        patching: false,
        percent: 0,
        phase: "downloading",
        countdown: null,
      });
      console.error("[Updater]", state.message);
    }
  };

  useEffect(() => {
    const unlisten = getUpdater()?.onEvent(applyState);
    return () => {
      unlisten?.();
      clearInstallTimers();
    };
  }, []);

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

      setUpdateProgress({
        patching: true,
        percent: 0,
        phase: "downloading",
        countdown: null,
      });
      const downloaded = await updater.download();
      applyState(downloaded);
    } catch (error) {
      console.error("[Updater] failed:", error);
      setUpdateProgress({
        patching: false,
        percent: 0,
        phase: "downloading",
        countdown: null,
      });
    }
  };

  return {
    checkForUpdates,
    updateProgress,
    skipUpdater: () => {
      skipRequested.current = true;
      installScheduled.current = false;
      clearInstallTimers();
      setUpdateProgress({
        patching: false,
        percent: 0,
        phase: "downloading",
        countdown: null,
      });
    },
  };
}
