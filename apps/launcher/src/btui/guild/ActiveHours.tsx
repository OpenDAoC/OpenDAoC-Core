import { useEffect, useRef } from "react";
import { formatHour, localToUtcHour, getTimezoneLabel } from "./timezone";

const HOURS = Array.from({ length: 24 }, (_, hour) => hour);

interface Props {
  /** Active UTC hours of the day. */
  value: number[];
  /** UTC hours to mark underneath, e.g. when the viewer plays. */
  mine?: number[];
  /** When set, cells can be clicked or dragged across to toggle them. */
  onChange?: (utcHours: number[]) => void;
  disabled?: boolean;
}

/**
 * 24 cells for the viewer's local day. Stored values are UTC hours, so the
 * strip rotates with the viewer's timezone while the schedule stays fixed.
 */
export default function ActiveHours({
  value,
  mine,
  onChange,
  disabled,
}: Props) {
  const editable = Boolean(onChange) && !disabled;
  const paint = useRef<boolean | null>(null);
  const active = new Set(value);
  const mineSet = new Set(mine ?? []);

  useEffect(() => {
    const stop = () => {
      paint.current = null;
    };
    window.addEventListener("mouseup", stop);
    return () => window.removeEventListener("mouseup", stop);
  }, []);

  const setHour = (localHour: number, on: boolean) => {
    const utc = localToUtcHour(localHour);
    const has = active.has(utc);
    if (has === on || !onChange) {
      return;
    }
    onChange(on ? [...value, utc] : value.filter((h) => h !== utc));
  };

  return (
    <div className="flex flex-col gap-[3px]">
      <div className="flex gap-px" role="group" aria-label="Active hours">
        {HOURS.map((hour) => {
          const on = active.has(localToUtcHour(hour));
          const label = `${formatHour(hour)} to ${formatHour(hour + 1)}`;
          return (
            <button
              key={hour}
              type="button"
              aria-pressed={on}
              aria-label={label}
              disabled={!editable}
              onMouseDown={() => {
                paint.current = !on;
                setHour(hour, !on);
              }}
              onMouseEnter={() => {
                if (paint.current !== null) {
                  setHour(hour, paint.current);
                }
              }}
              onKeyDown={(event) => {
                if (event.key === " " || event.key === "Enter") {
                  event.preventDefault();
                  setHour(hour, !on);
                }
              }}
              className={`h-[18px] flex-1 border ${
                on
                  ? "border-[#d9b770]/70 bg-[#d9b770]/45"
                  : "border-neutral-700/60 bg-black/40"
              } ${mineSet.has(localToUtcHour(hour)) ? "shadow-[inset_0_-3px_0_#7dd3fc]" : ""} ${editable ? "cursor-pointer hover:border-neutral-400" : "cursor-default"}`}
            />
          );
        })}
      </div>
      <div className="flex justify-between text-[13px] text-neutral-500">
        {[0, 6, 12, 18].map((hour) => (
          <span key={hour}>{formatHour(hour)}</span>
        ))}
        <span>{getTimezoneLabel()}</span>
      </div>
    </div>
  );
}
