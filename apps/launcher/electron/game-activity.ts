import type { GameActivity } from "./contracts.js";

let current: GameActivity = "unknown";
const listeners = new Set<(activity: GameActivity) => void>();

export function getGameActivity(): GameActivity {
  return current;
}

// Called only by the trusted process monitor in the Electron main process.
// Renderer IPC deliberately cannot set this value.
export function setGameActivity(activity: GameActivity): void {
  if (activity === current) return;
  current = activity;
  for (const listener of listeners) listener(activity);
}

export function onGameActivityChanged(
  listener: (activity: GameActivity) => void,
): () => void {
  listeners.add(listener);
  return () => listeners.delete(listener);
}
