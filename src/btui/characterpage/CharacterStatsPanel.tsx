import ClassStatAccent from "../components/ClassStatAccent";
import { PlayerBaseStats } from "../api/player";
import {
  CHARACTER_ATTRIBUTE_DEFINITIONS,
  CharacterAttributeKey,
  getClassStatImportance,
  getStatImportancePresentation,
} from "../templatebuilder/shared";

interface CharacterStatsPanelProps {
  classId: number;
  currentStats?: PlayerBaseStats;
  baseStats?: PlayerBaseStats;
  startingStats?: PlayerBaseStats;
}

const getStatValue = (
  stats: PlayerBaseStats | undefined,
  key: CharacterAttributeKey,
) => stats?.[key] ?? 0;

function CharacterStatsPanel({
  classId,
  currentStats,
  baseStats,
  startingStats,
}: CharacterStatsPanelProps) {
  return (
    <section className="flex h-full flex-col rounded-md border border-[#5b4a27] bg-[rgba(12,10,6,0.88)] px-4 py-3 text-[#e7dcc1] shadow-[inset_0_1px_0_rgba(255,223,140,0.08)]">
      <div className="mb-3 flex items-center justify-between">
        <div>
          <div className="text-[17px] font-serif text-[#e5c56d]">
            Current Attributes
          </div>
          <div className="text-[11px] uppercase tracking-[0.18em] text-[#8f7a49]">
            Live, allocated, and origin values
          </div>
        </div>
      </div>

      <div className="grid grid-cols-[minmax(0,1fr)_72px_62px_62px] gap-x-3 border-b border-[#4d4026] pb-2 text-[10px] uppercase tracking-[0.18em] text-[#8f7a49]">
        <div>Attribute</div>
        <div className="text-right">Current</div>
        <div className="text-right">Base</div>
        <div className="text-right">Start</div>
      </div>

      <div className="mt-2 flex-1 space-y-1 overflow-auto pr-1">
        {CHARACTER_ATTRIBUTE_DEFINITIONS.map((definition) => {
          const importance = getClassStatImportance(
            definition.property,
            classId,
          );
          const presentation = getStatImportancePresentation(importance);
          const currentValue = getStatValue(currentStats, definition.key);
          const baseValue = getStatValue(baseStats, definition.key);
          const startingValue = getStatValue(startingStats, definition.key);
          const bonusValue = currentValue - baseValue;

          return (
            <div
              key={definition.key}
              className={`grid grid-cols-[minmax(0,1fr)_72px_62px_62px] items-center gap-x-3 rounded px-2 py-2 text-[13px] ${presentation.rowClass}`}
            >
              <div className="min-w-0">
                <div className="flex items-center gap-2">
                  <span className={`truncate ${presentation.labelClass}`}>
                    {definition.name}
                  </span>
                  <ClassStatAccent importance={importance} />
                </div>
                <div className="mt-1 text-[11px] text-[#8a7c5c]">
                  {bonusValue > 0
                    ? `+${bonusValue} active bonus`
                    : "No active bonus"}
                </div>
              </div>
              <div className="text-right text-[18px] leading-none text-[#f6ebc8]">
                {currentValue}
              </div>
              <div className="text-right text-[#c1b38e]">{baseValue}</div>
              <div className="text-right text-[#8f8366]">{startingValue}</div>
            </div>
          );
        })}
      </div>
    </section>
  );
}

export default CharacterStatsPanel;
