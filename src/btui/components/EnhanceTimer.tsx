interface EnhanceTimerProps {
  title: string;
  detail: string;
  progress: number;
  secondsRemaining: number;
}

function EnhanceTimer({
  title,
  detail,
  progress,
  secondsRemaining,
}: EnhanceTimerProps) {
  const boundedProgress = Math.max(0, Math.min(progress, 100));

  return (
    <div className="rounded-xl border border-[#6a4f25] bg-[rgba(19,14,10,0.92)] px-4 py-4 text-white shadow-[0_10px_28px_rgba(0,0,0,0.34)]">
      <div className="flex items-start justify-between gap-3">
        <div>
          <div className="text-[14px] uppercase tracking-[0.22em] text-[#f2d39e]">
            Enhancement In Progress
          </div>
          <div className="mt-1 text-[20px] font-semibold text-[#f6efe0]">
            {title}
          </div>
          <div className="mt-1 text-[17px] text-neutral-400">{detail}</div>
        </div>
        <div className="rounded-full border border-[#73552a] bg-[#21160f] px-3 py-1 text-[16px] font-semibold uppercase tracking-[0.18em] text-[#f7deb0]">
          {secondsRemaining}s
        </div>
      </div>

      <div className="mt-3 h-2 overflow-hidden rounded-full bg-[#120d09]">
        <div
          className="h-full rounded-full bg-[linear-gradient(90deg,#7f5721,#d1a85e,#f6dfb2)] transition-[width] duration-100 ease-linear"
          style={{ width: `${boundedProgress}%` }}
        ></div>
      </div>
    </div>
  );
}

export default EnhanceTimer;
