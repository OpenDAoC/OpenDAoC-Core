import type { ProcessAdapter } from "../node-src/services/types.ts";

export type ForegroundProbe = () => Promise<boolean | undefined>;

/**
 * A companion panel is allowed to own the foreground while the player is
 * interacting with it. Windows can legitimately refuse a programmatic
 * foreground transfer back to the game after an overlay has been shown, so
 * the panel itself is also a valid foreground state for the focus policy.
 */
export function hasFocusedCompanionWindow(
  windows: readonly { label: string; focused: boolean }[],
): boolean {
  return windows.some(
    ({ label, focused }) =>
      focused && label !== "launcher" && label !== "splashscreen",
  );
}

export interface CompanionFocusMonitorOptions {
  enabled: () => boolean;
  isGameForeground: ForegroundProbe;
  getVisibleWindowLabels: () => readonly string[];
  hideWindows: (labels: readonly string[]) => Promise<void> | void;
  restoreWindows: (labels: readonly string[]) => Promise<void> | void;
  pollIntervalMs?: number;
  stableSamples?: number;
  logger?: Pick<Console, "info" | "warn">;
}

export interface CompanionFocusMonitor {
  stop(): void;
  poll(): Promise<void>;
  /**
   * Forget the windows hidden by the focus policy without showing them again.
   *
   * A game-process exit is a session boundary, not an ordinary focus change.
   * The next session must restore through the authoritative client-state
   * transition, otherwise the focus monitor can race character-select cleanup.
   */
  discardHiddenWindows(): readonly string[];
}

let companionFocusSuppressed = false;

export function isCompanionFocusSuppressed(): boolean {
  return companionFocusSuppressed;
}

function setCompanionFocusSuppressed(value: boolean): void {
  companionFocusSuppressed = value;
}

/**
 * Track the game foreground state independently from Electron's window focus.
 * The monitor intentionally has a small hysteresis: a single transient
 * foreground-window sample must not make all companion panels disappear.
 */
export function startCompanionFocusMonitor(
  options: CompanionFocusMonitorOptions,
): CompanionFocusMonitor {
  const pollIntervalMs = Math.max(25, options.pollIntervalMs ?? 50);
  const stableSamples = Math.max(1, options.stableSamples ?? 2);
  const logger = options.logger ?? console;
  let stopped = false;
  let timer: NodeJS.Timeout | undefined;
  let polling = false;
  let candidate: boolean | undefined;
  let candidateCount = 0;
  let desiredFocus: boolean | undefined;
  let appliedFocus: boolean | undefined;
  let hiddenLabels: string[] | undefined;
  let draining = false;

  const discardHiddenWindows = (): readonly string[] => {
    const labels = hiddenLabels ? [...hiddenLabels] : [];
    hiddenLabels = undefined;
    candidate = undefined;
    candidateCount = 0;
    desiredFocus = undefined;
    appliedFocus = undefined;
    setCompanionFocusSuppressed(false);
    return labels;
  };

  const restoreHiddenWindowsWhileDisabled = async (): Promise<void> => {
    candidate = undefined;
    candidateCount = 0;
    desiredFocus = undefined;
    appliedFocus = undefined;

    if (hiddenLabels !== undefined) {
      const labels = hiddenLabels;
      setCompanionFocusSuppressed(true);
      try {
        await options.restoreWindows(labels);
        hiddenLabels = undefined;
      } catch (error) {
        // Keep the labels so a later poll retries the restore. This matters
        // when the setting is enabled while a transition is still settling.
        logger.warn(
          "[BTUI] Companion focus restore while disabled failed",
          error,
        );
        return;
      }
    }
    setCompanionFocusSuppressed(false);
  };

  const applyFocusState = async (focused: boolean): Promise<void> => {
    if (!options.enabled()) {
      await restoreHiddenWindowsWhileDisabled();
      return;
    }

    if (!focused) {
      if (hiddenLabels === undefined)
        hiddenLabels = [...options.getVisibleWindowLabels()];
      // Suppress new/opened companion windows before hiding the old set. This
      // closes the race where a renderer asks to show a panel during the
      // asynchronous transition.
      setCompanionFocusSuppressed(true);
      await options.hideWindows(hiddenLabels);
      return;
    }

    if (hiddenLabels !== undefined) {
      // The restore callback deliberately bypasses the normal show guard, but
      // suppression remains enabled until every saved panel has been shown.
      setCompanionFocusSuppressed(true);
      await options.restoreWindows(hiddenLabels);
      hiddenLabels = undefined;
    }
    setCompanionFocusSuppressed(false);
  };

  const drain = async (): Promise<void> => {
    if (draining) return;
    draining = true;
    try {
      while (
        !stopped &&
        options.enabled() &&
        desiredFocus !== undefined &&
        desiredFocus !== appliedFocus
      ) {
        const target = desiredFocus;
        try {
          await applyFocusState(target);
          appliedFocus = target;
        } catch (error) {
          logger.warn("[BTUI] Companion focus transition failed", error);
          // Leave appliedFocus unchanged. The next poll retries the same
          // transition without losing the saved visible-window set.
          break;
        }
      }
      if (!options.enabled()) await restoreHiddenWindowsWhileDisabled();
    } finally {
      draining = false;
    }
  };

  const schedule = () => {
    if (stopped || timer) return;
    timer = setTimeout(() => {
      timer = undefined;
      void poll();
    }, pollIntervalMs);
    timer.unref();
  };

  const poll = async (): Promise<void> => {
    if (stopped || polling) return;
    polling = true;
    try {
      if (!options.enabled()) {
        await restoreHiddenWindowsWhileDisabled();
        return;
      }

      let observed: boolean | undefined;
      try {
        observed = await options.isGameForeground();
      } catch (error) {
        logger.warn("[BTUI] Could not determine DAoC foreground state", error);
        observed = undefined;
      }

      // Unsupported/temporarily unavailable probes are deliberately neutral:
      // they must not cause a hide/show flicker or steal focus.
      if (observed === undefined) return;

      if (observed === candidate) candidateCount++;
      else {
        candidate = observed;
        candidateCount = 1;
      }
      if (candidateCount >= stableSamples && desiredFocus !== observed) {
        desiredFocus = observed;
        await drain();
      } else if (desiredFocus !== undefined && desiredFocus !== appliedFocus) {
        await drain();
      }
    } finally {
      polling = false;
      schedule();
    }
  };

  const stop = () => {
    if (stopped) return;
    stopped = true;
    if (timer) clearTimeout(timer);
    timer = undefined;
    discardHiddenWindows();
  };

  void poll();
  return { stop, poll, discardHiddenWindows };
}

function parseActiveWindowId(output: string): string | undefined {
  const match = /window\s+id\s+#\s*(0x[\da-f]+|\d+)/iu.exec(output);
  if (!match) return undefined;
  return match[1];
}

function parseWindowPid(output: string): number | undefined {
  const match = /=\s*(\d+)/u.exec(output);
  const pid = match ? Number(match[1]) : NaN;
  return Number.isInteger(pid) && pid > 0 ? pid : undefined;
}

export const x11ForegroundParsers = { parseActiveWindowId, parseWindowPid };

/**
 * X11 exposes the active desktop window and its owning PID through EWMH.
 * Native Wayland intentionally returns undefined: Electron cannot query a
 * global foreground-window identity there without a compositor-specific
 * privileged integration.
 */
export function createX11GameForegroundProbe(options: {
  processes: Pick<ProcessAdapter, "commandExists" | "run">;
  getGamePids: () => Promise<readonly number[]>;
  environment?: NodeJS.ProcessEnv;
}): ForegroundProbe {
  const environment = options.environment ?? process.env;
  let xpropAvailable: boolean | undefined;

  return async () => {
    const gamePids = await options.getGamePids();
    if (gamePids.length === 0) return false;
    if (environment.WAYLAND_DISPLAY || !environment.DISPLAY) return undefined;
    if (xpropAvailable === undefined)
      xpropAvailable = await options.processes.commandExists("xprop");
    if (!xpropAvailable) return undefined;

    const active = await options.processes.run("xprop", [
      "-root",
      "_NET_ACTIVE_WINDOW",
    ]);
    if (active.exitCode !== 0) return undefined;
    const windowId = parseActiveWindowId(active.stdout);
    if (!windowId) return undefined;
    if (/^0x0+$/iu.test(windowId) || windowId === "0") return false;

    const owner = await options.processes.run("xprop", [
      "-id",
      windowId,
      "_NET_WM_PID",
    ]);
    if (owner.exitCode !== 0) return undefined;
    const pid = parseWindowPid(owner.stdout);
    if (pid === undefined) return false;
    return gamePids.includes(pid);
  };
}
