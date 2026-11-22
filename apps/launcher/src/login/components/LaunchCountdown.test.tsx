import { describe, expect, it } from "vitest";
import {
  BLACKTHORN_LAUNCH_DATE,
  formatLaunchCountdown,
  getLaunchCountdown,
} from "./LaunchCountdown";

const launchAt = new Date(BLACKTHORN_LAUNCH_DATE).getTime();

describe("getLaunchCountdown", () => {
  it("splits the time left into days, hours, minutes and seconds", () => {
    const left = ((2 * 24 + 3) * 3600 + 4 * 60 + 5) * 1000 + 500;
    const parts = getLaunchCountdown(launchAt - left);
    expect(parts).toEqual({
      days: 2,
      hours: 3,
      minutes: 4,
      seconds: 5,
      isLive: false,
    });
    expect(formatLaunchCountdown(parts)).toBe("2d 03h 04m 05s");
  });

  it("is live at and after the release moment", () => {
    expect(getLaunchCountdown(launchAt).isLive).toBe(true);
    expect(getLaunchCountdown(launchAt + 60_000).isLive).toBe(true);
  });

  it("launches at 11:00 UK time on 28 November 2026", () => {
    expect(new Date(launchAt).toISOString()).toBe("2026-11-28T11:00:00.000Z");
  });
});
