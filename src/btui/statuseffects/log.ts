import { info } from "@tauri-apps/plugin-log";

import { isTauri } from "../../http/http";

/**
 * Every status-effect log goes through here, so the whole flow — the pushes, the
 * fetch, the sequence decisions and what finally reaches the grid — can be
 * followed by filtering on "StatusEffect".
 *
 * The effect windows are separate webviews with separate consoles, and an
 * overlay cannot be right-clicked to open one. So each line also goes to the
 * Tauri log, which lands in the launcher's own log alongside the Rust output —
 * one place to read both windows. The window name is included because two of
 * them are writing to it.
 */
export const seLog = (window: string, message: string, data?: unknown) => {
  const line = `[StatusEffect][${window}] ${message}`;

  if (data === undefined) {
    console.info(line);
  } else {
    console.info(line, data);
  }

  if (!isTauri) return;

  // Best effort: the shared log is a convenience, and a failure to write to it
  // must never interfere with the flow being logged.
  void info(data === undefined ? line : `${line} ${seJson(data)}`).catch(
    () => {},
  );
};

/** Raw payloads are logged as text as well: a console-expanded object can show
 *  what a field became later rather than what arrived, and text can be pasted
 *  into a report as-is. */
export const seJson = (value: unknown) => {
  try {
    const text = JSON.stringify(value);
    if (text === undefined) return String(value);
    return text.length > 1200 ? `${text.slice(0, 1200)}…(truncated)` : text;
  } catch (_error) {
    return "<unserialisable>";
  }
};
