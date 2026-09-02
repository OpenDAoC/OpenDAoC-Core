import Tooltip from "rc-tooltip";
import { type ReactElement } from "react";
import { InventoryItem } from "../auctionhouse";
import ItemCompareTooltip from "./ItemCompareTooltip";
import { usePlayerInfo } from "./PlayerInfoProvider";

interface Props {
  item: InventoryItem;
  // Equipped item(s) the reward would replace, shown beside its tooltip.
  compareItems: InventoryItem[];
  children: ReactElement;
}

export default function QuestRewardTooltip({
  item,
  compareItems,
  children,
}: Props) {
  const { playerInfo } = usePlayerInfo();

  return (
    <Tooltip
      overlayClassName="pop-in pointer-events-none"
      destroyTooltipOnHide={true}
      placement="top"
      trigger={["hover"]}
      overlay={
        <ItemCompareTooltip
          playerLevel={playerInfo ? playerInfo.level : 12}
          showIcon={false}
          item={item}
          compareItems={compareItems}
        />
      }
    >
      {children}
    </Tooltip>
  );
}
