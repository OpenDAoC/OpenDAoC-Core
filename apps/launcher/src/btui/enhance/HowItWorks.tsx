import { BTText } from "../design-system";
import { SLOT_COLORS } from "./SlotRow";

const STEPS = [
  {
    title: "Pick an item",
    text: "Yours, or a nearby group member's. They accept each change on their own screen.",
  },
  {
    title: "Add your craft",
    text: "You add your main craft's enhancement, for free. The result you see is what you get.",
  },
  {
    title: "Wear it through 3 stages",
    text: "Defeat green or harder foes. Each stage unlocks a third of every bonus.",
  },
];

/** The whole system on one screen, in place of the old How To pop-up. */
export default function HowItWorks() {
  return (
    <div className="flex h-full flex-col gap-[8px] overflow-y-auto pr-[4px] [&>*]:shrink-0">
      <div className="grid grid-cols-3 gap-[10px]">
        {STEPS.map((step, index) => (
          <div
            key={step.title}
            className="bt-border bg-black/45 px-[12px] py-[8px]"
          >
            <div className="text-[13px] uppercase tracking-[0.14em] text-[#bbab88]">
              Step {index + 1}
            </div>
            <div className="ysabeauBold mt-[4px] text-[15px] text-white">
              {step.title}
            </div>
            <div className="mt-[4px] text-[13px] leading-snug text-neutral-400">
              {step.text}
            </div>
          </div>
        ))}
      </div>

      <BTText as="div" bold size="text-sm" tone="gold" className="uppercase">
        Three enhancements, one of each
      </BTText>
      <div className="craft-ingredients-table bt-border bg-black/15">
        <RuleRow color={SLOT_COLORS.base} label="Base craft">
          +3 levels and +3% quality, from a crafter who specializes in the
          item's own craft: Weaponcrafting, Armorcrafting, Fletching or
          Tailoring.
        </RuleRow>
        <RuleRow color={SLOT_COLORS.spellcraft} label="Spellcrafting">
          A buff while worn, plus a stat that goes to whichever main stat you
          lack most.
        </RuleRow>
        <RuleRow color={SLOT_COLORS.alchemy} label="Alchemy">
          A combat proc.
        </RuleRow>
      </div>

      <BTText as="div" bold size="text-sm" tone="gold" className="uppercase">
        Stages
      </BTText>
      <div className="craft-ingredients-table bt-border bg-black/15">
        <RuleRow color={SLOT_COLORS.ready} label="First one">
          Starts stage 1.
        </RuleRow>
        <RuleRow color="#a39a8a" label="Later ones">
          Join the item's current stage. Once all stages are complete, they work
          in full at once.
        </RuleRow>
        <RuleRow color={SLOT_COLORS.seal} label="Seal items">
          Recovered Darkness Falls items are enhanced with matching seals, at a
          station inside Darkness Falls, by a crafter of the item's own craft.
        </RuleRow>
      </div>
      <div className="text-[14px] text-neutral-400">
        Skill needed: item level × 20 − 300. Level 40 needs 500, level 48 needs
        660.
      </div>
    </div>
  );
}

function RuleRow({
  color,
  label,
  children,
}: {
  color: string;
  label: string;
  children: React.ReactNode;
}) {
  return (
    <div
      className="grid grid-cols-[120px_minmax(0,1fr)] items-center gap-[10px] bt-border-b px-[12px] py-[5px] last:border-b-0"
      style={{ boxShadow: `inset 3px 0 0 ${color}` }}
    >
      <span className="ysabeauBold text-[14px]" style={{ color }}>
        {label}
      </span>
      <span className="text-[13px] text-[#eee8e2]">{children}</span>
    </div>
  );
}
