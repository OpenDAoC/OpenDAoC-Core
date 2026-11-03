/**
 * Active hours are stored as UTC hours of the day (0-23) so a guild's schedule
 * means the same thing to everyone, and are shown and edited in the viewer's
 * own timezone. Zones on a half hour (e.g. India) are rounded to the nearest
 * whole hour.
 */

const mod24 = (value: number) => ((value % 24) + 24) % 24;

/** Whole-hour offset of the viewer's timezone from UTC right now (DST aware). */
export const getLocalOffsetHours = () =>
  Math.round(-new Date().getTimezoneOffset() / 60);

export const utcToLocalHour = (utcHour: number) =>
  mod24(utcHour + getLocalOffsetHours());

export const localToUtcHour = (localHour: number) =>
  mod24(localHour - getLocalOffsetHours());

/** e.g. "GMT+1" or "PDT", falling back to a computed offset. */
export const getTimezoneLabel = () => {
  try {
    const part = new Intl.DateTimeFormat(undefined, {
      timeZoneName: "short",
    })
      .formatToParts(new Date())
      .find((p) => p.type === "timeZoneName");
    if (part?.value) {
      return part.value;
    }
  } catch {
    // fall through
  }
  const offset = getLocalOffsetHours();
  return `UTC${offset >= 0 ? "+" : ""}${offset}`;
};

export const formatHour = (hour: number) =>
  `${String(mod24(hour)).padStart(2, "0")}:00`;

export type ActiveDay = "Weekdays" | "Weekends";
export const ACTIVE_DAYS: ActiveDay[] = ["Weekdays", "Weekends"];

/** Windows of the viewer's local day, used for quick filters. */
export const LOCAL_WINDOWS = [
  { key: "morning", label: "Morning", start: 6, end: 12 },
  { key: "afternoon", label: "Afternoon", start: 12, end: 18 },
  { key: "evening", label: "Evening", start: 18, end: 24 },
  { key: "late", label: "Late night", start: 0, end: 6 },
] as const;

export type LocalWindowKey = (typeof LOCAL_WINDOWS)[number]["key"];

/** Local hours (0-23) that a set of UTC hours covers, ascending. */
export const toLocalHours = (utcHours: number[] = []) =>
  Array.from(new Set(utcHours.map(utcToLocalHour))).sort((a, b) => a - b);

/** True when any of the UTC hours falls inside the local window. */
export const overlapsLocalWindow = (
  utcHours: number[] | undefined,
  key: LocalWindowKey,
) => {
  const window = LOCAL_WINDOWS.find((w) => w.key === key);
  if (!window || !utcHours?.length) {
    return false;
  }
  return toLocalHours(utcHours).some(
    (h) => h >= window.start && h < window.end,
  );
};

/**
 * "18:00-23:00, 02:00-04:00" in the viewer's timezone, merging consecutive
 * hours and wrapping across midnight. Empty when nothing is set.
 */
export const formatActiveRanges = (utcHours: number[] = []) => {
  const local = toLocalHours(utcHours);
  if (local.length === 0) {
    return "";
  }
  if (local.length === 24) {
    return "All day";
  }
  const set = new Set(local);
  const ranges: Array<[number, number]> = [];
  // Start each run at an hour whose predecessor is inactive, so a run that
  // crosses midnight is reported once (22:00-02:00) rather than split.
  for (const hour of local) {
    if (set.has(mod24(hour - 1))) {
      continue;
    }
    let end = hour;
    while (set.has(mod24(end + 1))) {
      end += 1;
    }
    ranges.push([hour, end + 1]);
  }
  return ranges
    .map(([start, end]) => `${formatHour(start)}-${formatHour(end)}`)
    .join(", ");
};

/** Local hours [start, end) as UTC hours, wrapping past midnight (22 to 4). */
export const localRangeToUtcHours = (startLocal: number, endLocal: number) => {
  const hours: number[] = [];
  const length = mod24(endLocal - startLocal) || 24;
  for (let i = 0; i < length; i += 1) {
    hours.push(localToUtcHour(startLocal + i));
  }
  return hours;
};

/** Quick picks for "when do you play", in the viewer's local day. */
export const HOUR_PRESETS = [
  { label: "Daytime", start: 9, end: 17 },
  { label: "Evenings", start: 18, end: 23 },
  { label: "Late night", start: 22, end: 4 },
] as const;

/**
 * Share (0-1) of a guild's active hours that fall inside the player's play
 * hours: how much of the time the guild is rolling the player is around for.
 * Undefined when either side has not said when they play.
 */
export const overlapScore = (
  guildUtcHours: number[] | undefined,
  myUtcHours: number[] | undefined,
) => {
  const guild = new Set(guildUtcHours ?? []);
  const mine = new Set(myUtcHours ?? []);
  if (guild.size === 0 || mine.size === 0) {
    return undefined;
  }
  let shared = 0;
  guild.forEach((hour) => {
    if (mine.has(hour)) {
      shared += 1;
    }
  });
  return shared / guild.size;
};
