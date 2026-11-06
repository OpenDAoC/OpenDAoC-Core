import {
  app,
  type BrowserWindow,
  powerMonitor,
  screen,
  type Display,
  type Rectangle,
} from "electron";
import { mkdir, readFile, rename, writeFile } from "node:fs/promises";
import path from "node:path";
import type {
  BtuiDisplayPreference,
  BtuiPresentationMode,
  BtuiPresentationOptions,
} from "../src/models/config.ts";
import {
  clampToWorkArea,
  displayFingerprint,
  displayPreference,
  normalizeBtuiPresentation,
  resolvePreferredDisplay,
} from "./btui-display-layout.js";

export {
  clampToWorkArea,
  displayFingerprint,
  displayPreference,
  normalizeBtuiPresentation,
  resolvePreferredDisplay,
} from "./btui-display-layout.js";

export interface BtuiDisplayOption extends BtuiDisplayPreference {
  primary: boolean;
  workArea: Rectangle;
  scaleFactor: number;
  displayLabel: string;
}

interface WindowProfile {
  display?: BtuiDisplayPreference;
  x: number;
  y: number;
  width: number;
  height: number;
}

interface WindowStateFile {
  version: 1;
  profiles: Record<string, WindowProfile>;
  /** The profile used most recently by this window. */
  lastProfileKey?: string;
}

let presentation: BtuiPresentationOptions = { mode: "inGame" };
const companionWindows = new Map<
  string,
  { window: BrowserWindow; screenSized: boolean }
>();
const saveTimers = new Map<string, NodeJS.Timeout>();
const saveChains = new Map<string, Promise<void>>();

export interface RegisteredCompanionWindow {
  label: string;
  window: BrowserWindow;
}

export function setBtuiPresentation(value: unknown): BtuiPresentationOptions {
  presentation = normalizeBtuiPresentation(value);
  return presentation;
}

export function getBtuiPresentation(): BtuiPresentationOptions {
  return presentation;
}

export function getBtuiPresentationMode(): BtuiPresentationMode {
  return presentation.mode;
}

export function listBtuiDisplays(): BtuiDisplayOption[] {
  const primaryId = screen.getPrimaryDisplay().id;
  return screen.getAllDisplays().map((display, index) => ({
    ...displayPreference(display),
    primary: display.id === primaryId,
    workArea: { ...display.workArea },
    scaleFactor: display.scaleFactor,
    displayLabel: `${display.label || `Monitor ${index + 1}`} — ${display.bounds.width}×${display.bounds.height}${display.id === primaryId ? " (Primary)" : ""}`,
  }));
}

export function preferredCompanionWorkArea(): Rectangle {
  return { ...screen.getPrimaryDisplay().workArea };
}

function statePath(label: string): string {
  const safeLabel = label.toLowerCase().replace(/[^a-z0-9_-]/gu, "-");
  return path.join(
    app.getPath("userData"),
    "window-state",
    `${safeLabel}.json`,
  );
}

async function loadState(label: string): Promise<WindowStateFile> {
  try {
    const parsed = JSON.parse(
      await readFile(statePath(label), "utf8"),
    ) as Partial<WindowStateFile>;
    if (
      parsed.version === 1 &&
      parsed.profiles &&
      typeof parsed.profiles === "object"
    ) {
      const profiles = Object.fromEntries(
        Object.entries(parsed.profiles).flatMap(([key, raw]) => {
          const profile = raw as Partial<WindowProfile> | undefined;
          if (
            !profile ||
            !Number.isFinite(profile.x) ||
            !Number.isFinite(profile.y) ||
            !Number.isFinite(profile.width) ||
            !Number.isFinite(profile.height) ||
            Number(profile.width) <= 0 ||
            Number(profile.height) <= 0
          )
            return [];
          const display = normalizeBtuiPresentation({
            mode: "companion",
            display: profile.display,
          }).display;
          return [
            [
              key,
              {
                ...(display ? { display } : {}),
                x: Number(profile.x),
                y: Number(profile.y),
                width: Number(profile.width),
                height: Number(profile.height),
              } satisfies WindowProfile,
            ],
          ];
        }),
      );
      const lastProfileKey =
        typeof parsed.lastProfileKey === "string" &&
        Object.hasOwn(profiles, parsed.lastProfileKey)
          ? parsed.lastProfileKey
          : undefined;
      return {
        version: 1,
        profiles,
        ...(lastProfileKey ? { lastProfileKey } : {}),
      };
    }
  } catch (error) {
    if ((error as NodeJS.ErrnoException).code !== "ENOENT")
      console.warn(`[windows] could not read state for ${label}`, error);
  }
  return { version: 1, profiles: {} };
}

function cascadeOffset(label: string): number {
  let hash = 0;
  for (const character of label)
    hash = (hash * 31 + character.charCodeAt(0)) >>> 0;
  return (hash % 5) * 24;
}

export async function companionInitialBounds(
  label: string,
  width: number,
  height: number,
): Promise<Rectangle> {
  const displays = screen.getAllDisplays();
  const state = await loadState(label);
  const profiles = Object.entries(state.profiles);
  // New state files identify the exact profile that was last used. For old
  // files, there is no recency marker, so use the last serialized profile as
  // a one-time compatibility fallback and record the correct marker on the
  // next move/resize/close.
  const lastProfile = state.lastProfileKey
    ? state.profiles[state.lastProfileKey]
    : profiles.at(-1)?.[1];
  const display = lastProfile?.display
    ? resolvePreferredDisplay(
        displays,
        lastProfile.display,
        screen.getPrimaryDisplay(),
      )
    : screen.getPrimaryDisplay();
  const resolvedProfile = lastProfile;
  if (resolvedProfile) {
    // The renderer owns the logical content size. Width/height in older state
    // files were written while companion geometry still went through raw
    // Win32 coordinates, and can therefore be physical pixels (or a stale
    // user-resized frame) rather than the current BTUI layout. Keep the
    // player's saved position, but let the current descriptor/layout provide
    // the dimensions that will be reconciled before the window is shown.
    return clampToWorkArea(
      {
        x: display.workArea.x + resolvedProfile.x,
        y: display.workArea.y + resolvedProfile.y,
        width,
        height,
      },
      display.workArea,
    );
  }
  const offset = cascadeOffset(label);
  return clampToWorkArea(
    {
      x:
        display.workArea.x +
        Math.round((display.workArea.width - width) / 2) +
        offset,
      y:
        display.workArea.y +
        Math.round((display.workArea.height - height) / 2) +
        offset,
      width,
      height,
    },
    display.workArea,
  );
}

async function writeCompanionWindow(
  label: string,
  window: BrowserWindow,
): Promise<void> {
  if (window.isDestroyed()) return;
  const bounds = window.getBounds();
  const display = screen.getDisplayMatching(bounds);
  const state = await loadState(label);
  const profileKey = displayFingerprint(display);
  state.profiles[profileKey] = {
    display: displayPreference(display),
    x: bounds.x - display.workArea.x,
    y: bounds.y - display.workArea.y,
    width: bounds.width,
    height: bounds.height,
  };
  state.lastProfileKey = profileKey;
  const destination = statePath(label);
  await mkdir(path.dirname(destination), { recursive: true });
  const temporary = `${destination}.${process.pid}.tmp`;
  await writeFile(temporary, JSON.stringify(state), "utf8");
  await rename(temporary, destination);
}

export function persistCompanionWindow(
  label: string,
  window: BrowserWindow,
): Promise<void> {
  const previous = saveChains.get(label) ?? Promise.resolve();
  const current = previous.then(
    () => writeCompanionWindow(label, window),
    () => writeCompanionWindow(label, window),
  );
  saveChains.set(label, current);
  const cleanup = () => {
    if (saveChains.get(label) === current) saveChains.delete(label);
  };
  void current.then(cleanup, cleanup);
  return current;
}

function queueSave(label: string, window: BrowserWindow): void {
  const existing = saveTimers.get(label);
  if (existing) clearTimeout(existing);
  saveTimers.set(
    label,
    setTimeout(() => {
      saveTimers.delete(label);
      void persistCompanionWindow(label, window).catch((error) =>
        console.warn(`[windows] could not save state for ${label}`, error),
      );
    }, 250),
  );
}

export function registerCompanionWindow(
  label: string,
  window: BrowserWindow,
  options: { screenSized?: boolean } = {},
): void {
  companionWindows.set(label, {
    window,
    screenSized: options.screenSized ?? false,
  });
  window.on("moved", () => queueSave(label, window));
  window.on("resized", () => queueSave(label, window));
  window.on(
    "close",
    () => void persistCompanionWindow(label, window).catch(() => undefined),
  );
  window.once("closed", () => {
    // Interactive companion windows can be recreated during a region
    // transition before Electron emits `closed` for the old instance.
    // Preserve the replacement's presentation entry.
    if (companionWindows.get(label)?.window === window)
      companionWindows.delete(label);
  });
}

export function getRegisteredCompanionWindows(): RegisteredCompanionWindow[] {
  return [...companionWindows.entries()].map(([label, { window }]) => ({
    label,
    window,
  }));
}

function intersects(left: Rectangle, right: Rectangle): boolean {
  return (
    left.x < right.x + right.width &&
    left.x + left.width > right.x &&
    left.y < right.y + right.height &&
    left.y + left.height > right.y
  );
}

export function rehomeOrphanedCompanionWindows(): void {
  const displays = screen.getAllDisplays();
  const fallback = resolvePreferredDisplay(
    displays,
    presentation.display,
    screen.getPrimaryDisplay(),
  );
  for (const entry of companionWindows.values()) {
    const { window } = entry;
    if (window.isDestroyed()) continue;
    const bounds = window.getBounds();
    if (entry.screenSized) {
      const current = displays.find((display) =>
        intersects(bounds, display.bounds),
      );
      window.setBounds({ ...(current ?? fallback).workArea }, false);
      continue;
    }
    if (displays.some((display) => intersects(bounds, display.workArea)))
      continue;
    window.setBounds(
      clampToWorkArea(
        { ...bounds, x: fallback.workArea.x, y: fallback.workArea.y },
        fallback.workArea,
      ),
      false,
    );
  }
}

// Windows drops secondary monitors while asleep and can reset the GPU on
// wake. Transparent frameless companion windows then keep a stale DWM surface
// and never repaint (BTUI looks frozen until restarted). After wake, re-home
// the windows, force a new compositor frame and nudge the native bounds so
// DWM rebuilds the surface. Repeat once later because monitors often come
// back a few seconds after the resume event.
const WAKE_RECOVERY_DELAYS_MS = [750, 4000];

export function recoverCompanionWindowsAfterWake(): void {
  rehomeOrphanedCompanionWindows();
  for (const { window } of companionWindows.values()) {
    if (window.isDestroyed()) continue;
    const contents = window.webContents;
    if (contents.isDestroyed()) continue;
    if (contents.isCrashed()) {
      console.warn("Reloading crashed companion window after wake");
      contents.reload();
      continue;
    }
    if (!window.isVisible()) continue;
    const bounds = window.getBounds();
    window.setBounds({ ...bounds, width: bounds.width + 1 }, false);
    window.setBounds(bounds, false);
    contents.invalidate();
  }
}

export function installCompanionDisplayListeners(): () => void {
  const listener = () => rehomeOrphanedCompanionWindows();
  const timers = new Set<NodeJS.Timeout>();
  const wake = () => {
    for (const delay of WAKE_RECOVERY_DELAYS_MS) {
      const timer = setTimeout(() => {
        timers.delete(timer);
        recoverCompanionWindowsAfterWake();
      }, delay);
      timers.add(timer);
    }
  };
  const gpuGone = (
    _event: unknown,
    details: { type: string; reason: string },
  ) => {
    if (details.type === "GPU") wake();
  };
  screen.on("display-added", listener);
  screen.on("display-removed", listener);
  screen.on("display-metrics-changed", listener);
  powerMonitor.on("resume", wake);
  powerMonitor.on("unlock-screen", wake);
  app.on("child-process-gone", gpuGone);
  return () => {
    screen.off("display-added", listener);
    screen.off("display-removed", listener);
    screen.off("display-metrics-changed", listener);
    powerMonitor.off("resume", wake);
    powerMonitor.off("unlock-screen", wake);
    app.off("child-process-gone", gpuGone);
    for (const timer of timers) clearTimeout(timer);
    timers.clear();
  };
}

export async function flushCompanionWindowStates(): Promise<void> {
  await Promise.all(
    [...companionWindows.entries()].map(([label, { window }]) =>
      persistCompanionWindow(label, window),
    ),
  );
}

export function hideCompanionWindows(): void {
  for (const [, { window }] of companionWindows) {
    if (window.isDestroyed()) continue;
    window.hide();
  }
}
