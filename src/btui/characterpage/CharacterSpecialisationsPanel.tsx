import { useMemo } from "react";
import { PlayerSpecialisation } from "../api/player";

interface CharacterSpecialisationsPanelProps {
  activeSpecSwapId?: number;
  specialisations?: PlayerSpecialisation[];
}

function CharacterSpecialisationsPanel({
  activeSpecSwapId,
  specialisations,
}: CharacterSpecialisationsPanelProps) {
  const sortedSpecialisations = useMemo(() => {
    if (!specialisations) {
      return [];
    }

    return [...specialisations].sort((left, right) => {
      if (right.effectiveLevel !== left.effectiveLevel) {
        return right.effectiveLevel - left.effectiveLevel;
      }

      if (right.level !== left.level) {
        return right.level - left.level;
      }

      return left.name.localeCompare(right.name);
    });
  }, [specialisations]);

  return (
    <section className="flex h-full flex-col rounded-md border border-[#5b4a27] bg-[rgba(12,10,6,0.88)] px-4 py-3 text-[#e7dcc1] shadow-[inset_0_1px_0_rgba(255,223,140,0.08)]">
      <div className="mb-3 flex items-start justify-between gap-3">
        <div>
          <div className="text-[17px] font-serif text-[#e5c56d]">
            Specialisation
          </div>
          <div className="text-[11px] uppercase tracking-[0.18em] text-[#8f7a49]">
            Active page {activeSpecSwapId ?? 1}
          </div>
        </div>
        <div className="rounded border border-[#4c3d21] bg-[rgba(10,8,3,0.65)] px-2 py-1 text-right text-[11px] text-[#cab98d]">
          <div>Total lines</div>
          <div className="text-[16px] leading-none text-[#f2e6bc]">
            {sortedSpecialisations.length}
          </div>
        </div>
      </div>

      <div className="grid grid-cols-[minmax(0,1fr)_56px_70px] gap-x-3 border-b border-[#4d4026] pb-2 text-[10px] uppercase tracking-[0.18em] text-[#8f7a49]">
        <div>Line</div>
        <div className="text-right">Base</div>
        <div className="text-right">Effective</div>
      </div>

      <div className="mt-2 flex-1 space-y-1 overflow-auto pr-1">
        {sortedSpecialisations.length === 0 && (
          <div className="rounded border border-dashed border-[#4d4026] px-3 py-4 text-[12px] text-[#968863]">
            No active specialisation data is available for this character.
          </div>
        )}

        {sortedSpecialisations.map((specialisation) => {
          const bonus = specialisation.effectiveLevel - specialisation.level;

          return (
            <div
              key={specialisation.name}
              className="grid grid-cols-[minmax(0,1fr)_56px_70px] items-center gap-x-3 rounded border border-[#3f331e] bg-[rgba(8,7,4,0.72)] px-2 py-2"
            >
              <div className="min-w-0">
                <div className="truncate text-[13px] text-[#f0e3bb]">
                  {specialisation.name}
                </div>
                <div className="mt-1 text-[11px] text-[#8f8366]">
                  {bonus > 0 ? `+${bonus} from bonuses` : "No bonus levels"}
                </div>
              </div>
              <div className="text-right text-[#cfbf97]">
                {specialisation.level}
              </div>
              <div className="text-right text-[18px] leading-none text-[#f6ebc8]">
                {specialisation.effectiveLevel}
              </div>
            </div>
          );
        })}
      </div>
    </section>
  );
}

export default CharacterSpecialisationsPanel;
