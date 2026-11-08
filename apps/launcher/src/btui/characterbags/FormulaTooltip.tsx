import type { CharacterSheetFormula } from "./useCharacterSheet";

/** A combat number's tooltip: its name and value, the formula, then each part the server added up. */
export default function FormulaTooltip({
  name,
  value,
  formula,
}: {
  name: string;
  value: React.ReactNode;
  formula: CharacterSheetFormula;
}) {
  return (
    <div className="max-w-[340px] text-left text-[13px] leading-5">
      <div className="flex justify-between gap-4">
        <span className="ysabeauBold text-white">{name}</span>
        <span className="text-white">{value}</span>
      </div>
      <div className="mb-[4px] text-neutral-400">{formula.formula}</div>
      {formula.lines.map((line) => (
        <div key={line.label} className="flex justify-between gap-4">
          <span className="text-neutral-300">{line.label}</span>
          <span className="shrink-0 text-white">{line.value}</span>
        </div>
      ))}
      {formula.note ? <div className="mt-[4px] text-neutral-500">{formula.note}</div> : null}
    </div>
  );
}
