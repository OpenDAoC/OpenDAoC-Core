import { afterEach, describe, expect, it, vi } from "vitest";
import {
  formatActiveRanges,
  localRangeToUtcHours,
  localToUtcHour,
  overlapScore,
  overlapsLocalWindow,
  utcToLocalHour,
} from "./timezone";

// getTimezoneOffset is minutes *behind* UTC: UTC+1 is -60, UTC-5 is 300.
const setOffset = (minutesBehindUtc: number) =>
  vi
    .spyOn(Date.prototype, "getTimezoneOffset")
    .mockReturnValue(minutesBehindUtc);

describe("guild active hours timezone helpers", () => {
  afterEach(() => vi.restoreAllMocks());

  it("converts between UTC and local hours in both directions", () => {
    setOffset(-60);
    expect(utcToLocalHour(23)).toBe(0);
    expect(localToUtcHour(0)).toBe(23);
    setOffset(300);
    expect(utcToLocalHour(2)).toBe(21);
    expect(localToUtcHour(21)).toBe(2);
  });

  it("formats the same UTC schedule differently per timezone", () => {
    const utc = [18, 19, 20, 21, 22];
    setOffset(0);
    expect(formatActiveRanges(utc)).toBe("18:00-23:00");
    setOffset(300);
    expect(formatActiveRanges(utc)).toBe("13:00-18:00");
  });

  it("reports a run that crosses local midnight once", () => {
    setOffset(0);
    expect(formatActiveRanges([22, 23, 0, 1])).toBe("22:00-02:00");
  });

  it("matches quick-filter windows against local time", () => {
    const eveningUtc = [19, 20];
    setOffset(0);
    expect(overlapsLocalWindow(eveningUtc, "evening")).toBe(true);
    expect(overlapsLocalWindow(eveningUtc, "morning")).toBe(false);
    setOffset(-540); // UTC+9: 19-20 UTC is 04-05 local
    expect(overlapsLocalWindow(eveningUtc, "late")).toBe(true);
    expect(overlapsLocalWindow(eveningUtc, "evening")).toBe(false);
  });
  it("turns a local play window into UTC hours, wrapping midnight", () => {
    setOffset(-60); // UTC+1
    expect(localRangeToUtcHours(18, 21)).toEqual([17, 18, 19]);
    expect(localRangeToUtcHours(22, 2)).toEqual([21, 22, 23, 0]);
  });

  it("scores how much of a guild's active time is inside my hours", () => {
    const guild = [18, 19, 20, 21];
    expect(overlapScore(guild, [19, 20, 21, 22])).toBe(0.75);
    expect(overlapScore(guild, [3, 4, 5])).toBe(0);
    expect(overlapScore(guild, [])).toBeUndefined();
    expect(overlapScore(undefined, [19])).toBeUndefined();
  });

  it("scores a guild three timezones behind me as a poor fit", () => {
    // I play 18:00-23:00. A guild three hours behind me is active 21:00-02:00
    // in its own time, which is 00:00-05:00 in mine, so it never overlaps.
    setOffset(0);
    const mine = localRangeToUtcHours(18, 23);
    const theirs = [0, 1, 2, 3, 4, 5];
    expect(overlapScore(theirs, mine)).toBe(0);
  });
});
