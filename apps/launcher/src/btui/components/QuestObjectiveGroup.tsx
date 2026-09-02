import { InventoryItem } from "../auctionhouse";
import BoringCheckbox from "./BoringCheckbox";
import QuestStepDescription from "./QuestStepDescription";
import { QuestStepGroup } from "../questState";

interface Props {
  group: QuestStepGroup;
  inventoryItems: InventoryItem[];
  playerLevel?: number;
}

/**
 * One objective: either a single required step, or a set of alternatives joined
 * by OR. Once the group is resolved the whole block is checked off and dimmed -
 * an alternative whose own counter never filled up is satisfied, not failed.
 */
export default function QuestObjectiveGroup({
  group,
  inventoryItems,
  playerLevel,
}: Props) {
  return (
    <div className={group.isComplete ? "opacity-50" : ""}>
      {group.steps.map((step, index) => (
        <div key={step.id}>
          {index > 0 && (
            <div className="my-2 flex items-center gap-2 text-[11px] uppercase tracking-widest text-neutral-500">
              <span className="h-px flex-1 bg-neutral-800" />
              or
              <span className="h-px flex-1 bg-neutral-800" />
            </div>
          )}
          <div className="flex justify-start items-center gap-2">
            <BoringCheckbox
              defaultValue={group.isComplete}
              onToggled={() => {}}
            />
            <div className="whitespace-nowrap">
              <div className="mb-2 text-sm">
                <QuestStepDescription
                  step={step}
                  inventoryItems={inventoryItems}
                  playerLevel={playerLevel}
                />
              </div>

              {step.max > 1 && (
                <div className="flex justify-start items-center">
                  <div className="w-[200px] bg-black border border-neutral-800 h-[5px] relative">
                    <div
                      className="redbar h-[5px] absolute top-0 left-0"
                      style={{
                        transition: "1s all",
                        width: 200 * Math.min(1, step.current / step.max),
                      }}
                    ></div>
                  </div>
                  <div className="ml-1 text-sm leading-none relative">
                    <div className="absolute left-0 top-0 alignMiddle">
                      {step.current}/{step.max}
                    </div>
                  </div>
                </div>
              )}
            </div>
          </div>
        </div>
      ))}
    </div>
  );
}
