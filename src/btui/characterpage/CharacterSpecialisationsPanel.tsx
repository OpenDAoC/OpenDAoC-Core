import { useMemo } from "react";
import { PlayerSpecialisation, PlayerSpecSwapInfo } from "../api/player";

interface CharacterSpecialisationsPanelProps {
  activeSpecSwapId?: number;
  specialisations?: PlayerSpecialisation[];
  specSwap?: PlayerSpecSwapInfo;
}

function CharacterSpecialisationsPanel({
  activeSpecSwapId,
  specialisations,
  specSwap,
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
  const maximumSlots = specSwap?.maximumSlots ?? 3;
  const unlockedSlots = specSwap?.unlockedSlots ?? 1;
  const investedStoneCount = specSwap?.investedStoneCount ?? 0;
  const maximumStoneUnlocks = specSwap?.maximumPermanentStoneUnlocks ?? 2;
  const isRealmLoyal = specSwap?.isRealmLoyalToCurrentRealm ?? false;
  const paidSpecSwapCostText = specSwap?.paidSpecSwapCostText ?? "25g";
  const requiredStonesForSecondFreeSwap =
    specSwap?.requiredStoneCountForSecondSlotFreeSwap ??
    specSwap?.requiredStoneCountForSecondSlot ??
    1;
  const requiredStonesForThirdFreeSwap =
    specSwap?.requiredStoneCountForThirdSlotFreeSwap ??
    specSwap?.requiredStoneCountForThirdSlot ??
    2;
  const secondSlotFeeWaived =
    specSwap?.secondSlotFeeWaived ??
    investedStoneCount >= requiredStonesForSecondFreeSwap;
  const thirdSlotFeeWaived =
    specSwap?.thirdSlotFeeWaived ??
    investedStoneCount >= requiredStonesForThirdFreeSwap;
  const paidSlotsMadeFree = Math.min(
    maximumStoneUnlocks,
    specSwap?.paidSlotsMadeFree ?? investedStoneCount,
  );
  const nextPaidSlot = !secondSlotFeeWaived
    ? 2
    : !thirdSlotFeeWaived
      ? 3
      : null;
  const nextRequiredStones =
    nextPaidSlot === 2
      ? requiredStonesForSecondFreeSwap
      : requiredStonesForThirdFreeSwap;
  const feeText =
    nextPaidSlot === null
      ? "All paid swaps are free"
      : `Slot ${nextPaidSlot}: ${paidSpecSwapCostText} until ${nextRequiredStones} stone${nextRequiredStones === 1 ? "" : "s"}`;

  return (
    <section className="flex h-full flex-col rounded-md border border-[#5b4a27] bg-[rgba(12,10,6,0.88)] px-4 py-3 text-[#e7dcc1] shadow-[inset_0_1px_0_rgba(255,223,140,0.08)]">
      <div className="mb-2 flex items-start justify-between gap-3">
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

      <div className="mb-2 grid grid-cols-3 gap-1 text-[10px] leading-[11px]">
        {Array.from({ length: maximumSlots }, (_, index) => {
          const slot = index + 1;
          const isActive = slot === (activeSpecSwapId ?? 1);
          const isUnlocked = slot <= unlockedSlots;
          const isFeeWaived =
            slot === 1 ||
            (slot === 2 ? secondSlotFeeWaived : thirdSlotFeeWaived);
          const slotStatus = isActive
            ? "Active"
            : !isUnlocked
              ? "Loyalty"
              : isFeeWaived
                ? "Free"
                : paidSpecSwapCostText;

          return (
            <div
              key={slot}
              className={`h-[35px] border px-2 py-[5px] ${
                isActive
                  ? "border-[#b99b4e] bg-[#2a2111] text-[#f3e4b5]"
                  : isUnlocked
                    ? "border-[#564628] bg-black/35 text-[#cdbb8f]"
                    : "border-[#383225] bg-black/25 text-[#716753]"
              }`}
            >
              <div className="uppercase tracking-[0.12em]">Slot {slot}</div>
              <div className="mt-[2px] truncate">
                {slotStatus}
              </div>
            </div>
          );
        })}
      </div>

      <div className="mb-2 grid h-[42px] grid-cols-3 gap-1 text-[10px] leading-[11px] text-[#a99b78]">
        <SpecSwapStat
          label="Slots"
          value={`${unlockedSlots}/${maximumSlots}`}
        />
        <SpecSwapStat
          label="Free"
          value={`${paidSlotsMadeFree}/${maximumStoneUnlocks}`}
        />
        <SpecSwapStat label="Realm" value={isRealmLoyal ? "Loyal" : "Needed"} />
      </div>

      <div className="mb-2 h-[20px] overflow-hidden border border-[#3d3525] bg-black/30 px-2 py-[3px] text-[10px] leading-[12px] text-[#8f8366]">
        {feeText}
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

function SpecSwapStat({ label, value }: { label: string; value: string }) {
  return (
    <div className="border border-[#3f331e] bg-black/35 px-2 py-[5px]">
      <div className="uppercase tracking-[0.12em] text-[#766c55]">{label}</div>
      <div className="mt-[3px] truncate text-[13px] leading-[14px] text-[#eadfbf]">
        {value}
      </div>
    </div>
  );
}

export default CharacterSpecialisationsPanel;
