import { afterEach, describe, expect, it, vi } from "vitest";
import {
  formatActiveRanges,
  localToUtcHour,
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
});
