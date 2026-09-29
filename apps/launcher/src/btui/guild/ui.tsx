import { ReactNode } from "react";

export const guildPanelClass = "bt-border bg-black/40";

export function ToggleChip({
  label,
  on,
  disabled,
  onClick,
}: {
  label: string;
  on: boolean;
  disabled?: boolean;
  onClick: () => void;
}) {
  return (
    <button
      type="button"
      aria-pressed={on}
      disabled={disabled}
      onClick={onClick}
      className={`h-[26px] border px-[10px] text-[13px] ${
        on
          ? "border-[#d9b770]/70 bg-[#d9b770]/10 text-[#f1d08a]"
          : "border-neutral-600/80 bg-black/35 text-[#cfc6ba] hover:border-neutral-400 hover:text-white"
      } ${disabled ? "cursor-default opacity-70" : "cursor-pointer"}`}
    >
      {label}
    </button>
  );
}

export function SectionTitle({ children }: { children: ReactNode }) {
  return <div className="ysabeauBold text-base text-[#d9b770]">{children}</div>;
}

export function Stat({
  label,
  children,
  tone,
}: {
  label: string;
  children: ReactNode;
  tone?: string;
}) {
  return (
    <div className="flex min-w-0 flex-col gap-[2px]">
      <span className="text-[13px] text-neutral-400">{label}</span>
      <span className={`truncate text-sm ${tone || "text-neutral-100"}`}>
        {children}
      </span>
    </div>
  );
}

export function OnlineDot({ online }: { online: boolean }) {
  return (
    <span
      aria-hidden="true"
      className={`inline-block h-[8px] w-[8px] shrink-0 rounded-full border ${
        online ? "border-black/60 bg-green-400" : "border-neutral-600"
      }`}
    />
  );
}
