import Tooltip from "rc-tooltip";
import { InventoryItem } from "../auctionhouse";
import ItemTooltip from "./ItemTooltip";
import { getItemImageUrl2 } from "../../util";
import { QuestStep } from "../../models/Quest";
import { useIconVersion } from "../hooks/useIconVersion";

interface Props {
  step: QuestStep;
  inventoryItems: InventoryItem[];
  playerLevel?: number;
}

export default function QuestStepDescription({
  step,
  inventoryItems,
  playerLevel,
}: Props) {
  const { iconVersion } = useIconVersion();

  return (
    <div className="flex justify-start items-center gap-1 flex-wrap w-full leading-none">
      {step.description.split(" ").map((word, index) => {
        if (word === "{trashloot}") {
          const trashloot = inventoryItems.find((item) => item.isTrash);
          if (trashloot) {
            return (
              <Tooltip
                key={index}
                overlayClassName="pop-in pointer-events-none"
                destroyTooltipOnHide={true}
                placement="top"
                trigger={["hover"]}
                overlay={
                  <ItemTooltip
                    playerLevel={playerLevel ?? 12}
                    showIcon={false}
                    item={trashloot}
                  />
                }
              >
                <div className="flex justify-start items-center">
                  <div
                    style={{
                      background: getItemImageUrl2(
                        trashloot.model,
                        1,
                        iconVersion,
                      ),
                    }}
                    className="mr-1 rounded-lg cursor-pointer border border-transparent w-[33px] h-[32px]"
                  ></div>
                  <div>{trashloot.name}</div>
                </div>
              </Tooltip>
            );
          }
          return <div key={index}>you need to find some trash loot</div>;
        }
        return <div key={index}>{word}</div>;
      })}
    </div>
  );
}
