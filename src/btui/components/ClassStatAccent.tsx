import {
  StatImportance,
  getStatImportancePresentation,
} from "../templatebuilder/shared";

interface ClassStatAccentProps {
  importance: StatImportance | null;
  compact?: boolean;
}

function ClassStatAccent({
  importance,
  compact = false,
}: ClassStatAccentProps) {
  if (!importance) {
    return null;
  }

  const presentation = getStatImportancePresentation(importance);

  return (
    <span
      className={`inline-flex items-center rounded-sm border px-1.5 py-px text-[9px] uppercase tracking-[0.2em] ${presentation.badgeClass}`}
    >
      {compact ? presentation.shortLabel : presentation.label}
    </span>
  );
}

export default ClassStatAccent;
