import { useEffect, useState } from "react";

// Release is 11:00 UK time on 28 Nov 2026 (GMT, so UTC that day).
export const BLACKTHORN_LAUNCH_DATE = "2026-11-28T11:00:00Z";
const BLACKTHORN_LAUNCH_TIMESTAMP = new Date(BLACKTHORN_LAUNCH_DATE).getTime();

export type LaunchCountdownParts = {
  days: number;
  hours: number;
  minutes: number;
  seconds: number;
  isLive: boolean;
};

export function getLaunchCountdown(
  now = Date.now(),
  launchAt = BLACKTHORN_LAUNCH_TIMESTAMP,
): LaunchCountdownParts {
  const remaining = launchAt - now;
  if (remaining <= 0) {
    return { days: 0, hours: 0, minutes: 0, seconds: 0, isLive: true };
  }

  const totalSeconds = Math.floor(remaining / 1000);
  return {
    days: Math.floor(totalSeconds / 86400),
    hours: Math.floor((totalSeconds % 86400) / 3600),
    minutes: Math.floor((totalSeconds % 3600) / 60),
    seconds: totalSeconds % 60,
    isLive: false,
  };
}

export function formatLaunchCountdown(parts: LaunchCountdownParts) {
  const pad = (value: number) => String(value).padStart(2, "0");
  return `${parts.days}d ${pad(parts.hours)}h ${pad(parts.minutes)}m ${pad(parts.seconds)}s`;
}

/**
 * Release countdown matching the website. Renders nothing once the server
 * has launched, so it can stay in the launcher without a follow-up removal.
 */
export function LaunchCountdown({ className = "" }: { className?: string }) {
  const [countdown, setCountdown] = useState(() => getLaunchCountdown());

  useEffect(() => {
    if (countdown.isLive) {
      return;
    }
    const interval = window.setInterval(
      () => setCountdown(getLaunchCountdown()),
      1000,
    );
    return () => window.clearInterval(interval);
  }, [countdown.isLive]);

  if (countdown.isLive) {
    return null;
  }

  return (
    <div
      className={`flex flex-col items-center gap-1 text-center ${className}`}
      aria-label="Blackthorn release day: November 28, 2026"
      data-testid="launch-countdown"
    >
      <div className="text-[10px] uppercase tracking-[0.22em] text-neutral-400">
        Release <time dateTime="2026-11-28">28 Nov 2026</time>
      </div>
      <div
        className="text-[15px] font-medium tabular-nums tracking-[0.06em] text-neutral-100"
        role="timer"
      >
        {formatLaunchCountdown(countdown)}
      </div>
    </div>
  );
}
