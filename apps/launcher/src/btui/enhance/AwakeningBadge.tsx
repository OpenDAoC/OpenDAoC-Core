import { AWAKENING_STEPS, type Awakening } from "./model";

interface AwakeningBadgeProps {
  awakening?: Awakening;
  /** Whether the item has any enhancement to awaken yet. */
  hasEnhancement: boolean;
}

/**
 * Every enhancement unlocks in three equal steps while the item is worn and
 * its owner defeats green-or-harder foes. Shown in the item header.
 */
export default function AwakeningBadge({
  awakening,
  hasEnhancement,
}: AwakeningBadgeProps) {
  const steps = awakening?.steps || AWAKENING_STEPS;
  const step = hasEnhancement ? Math.min(awakening?.step || 0, steps) : 0;
  const complete = hasEnhancement && step >= steps;

  const title = !hasEnhancement
    ? "No stages yet"
    : complete
      ? "All stages complete"
      : `Stage ${step}/${steps}`;
  const detail = !hasEnhancement
    ? undefined
    : complete
      ? "All bonuses active"
      : `Progress ${awakening?.points || 0}/${awakening?.pointsNeeded || 0}`;

  return (
    <div
      className="flex shrink-0 flex-col items-end gap-[4px] text-right"
      title="Wear the item and defeat green or harder foes. Each stage unlocks a third of every bonus."
    >
      <div
        className="flex gap-[3px]"
        role="img"
        aria-label={`${step} of ${steps} stages complete`}
      >
        {Array.from({ length: steps }, (_, index) => (
          <span
            key={index}
            className="h-[4px] w-[18px]"
            style={{ background: index < step ? "#9fd2aa" : "#2a2826" }}
          />
        ))}
      </div>
      <div
        className={`text-[13px] leading-none ${complete ? "text-[#9fd2aa]" : hasEnhancement ? "text-[#e5ddd0]" : "text-neutral-500"}`}
      >
        {title}
      </div>
      {detail && (
        <div className="text-[12px] leading-none text-neutral-500">
          {detail}
        </div>
      )}
    </div>
  );
}
