/**
 * Whether the in-game compass is offered at all.
 *
 * The feature is shelved rather than removed: the window, its settings panel
 * and everything they read are still wired up, so flipping this back to true
 * brings back the window, its auto-open toggle and its settings tab together.
 *
 * While it is false nothing opens the window, and since the compass only talks
 * to the server from inside it — announcing itself open and asking for map
 * objects — a compass that never opens also never sends or receives anything.
 */
export const COMPASS_ENABLED: boolean = false;

/** The server window names that reach the compass. */
export const COMPASS_WINDOW_ALIASES = ["EzCompass", "Compass"] as const;
