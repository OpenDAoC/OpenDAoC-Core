export interface LauncherVisibilityWindow {
  isDestroyed(): boolean;
  isMinimized(): boolean;
  setSkipTaskbar(skip: boolean): void;
  restore(): void;
  show(): void;
  hide(): void;
  focus(): void;
}

export interface LauncherVisibilityController {
  hideForGame(): void;
  showFromTray(): void;
  updateForGameActivity(activity: string): void;
}

/**
 * Own the launcher/tray visibility transitions in one place. The launcher is
 * never destroyed while DAoC is running: closing it is the same as hiding it
 * to the tray, and the next game-exit transition brings it back and focuses it.
 */
export function createLauncherVisibilityController(options: {
  getLauncher: () => LauncherVisibilityWindow | undefined;
  noHideForGame?: boolean;
}): LauncherVisibilityController {
  let hiddenForGame = false;

  const getUsableLauncher = (): LauncherVisibilityWindow | undefined => {
    const launcher = options.getLauncher();
    return launcher && !launcher.isDestroyed() ? launcher : undefined;
  };

  const showLauncher = (): void => {
    const launcher = getUsableLauncher();
    if (!launcher) return;
    launcher.setSkipTaskbar(false);
    if (launcher.isMinimized()) launcher.restore();
    launcher.show();
    launcher.focus();
  };

  const hideForGame = (): void => {
    if (options.noHideForGame) return;
    const launcher = getUsableLauncher();
    if (!launcher) return;
    hiddenForGame = true;
    launcher.setSkipTaskbar(true);
    launcher.hide();
  };

  const showFromTray = (): void => {
    // This is an explicit user action. It is allowed while DAoC is running,
    // but hiddenForGame stays true so the game-exit transition still restores
    // and focuses the launcher after the player closes DAoC.
    showLauncher();
  };

  const restoreAfterGame = (): void => {
    if (!hiddenForGame) return;
    hiddenForGame = false;
    showLauncher();
  };

  return {
    hideForGame,
    showFromTray,
    updateForGameActivity(activity) {
      if (activity === "running") hideForGame();
      else if (activity === "stopped") restoreAfterGame();
    },
  };
}
