import Tooltip from "rc-tooltip";
import { Quest } from "../../models/Quest";
import { canShareQuest, shareQuestsWithGroup } from "../questSharing";

interface Props {
  quest?: Quest;
  // Undefined where the surface has no way of knowing whether the player is
  // grouped - sharing is hidden there rather than shown permanently disabled.
  isGrouped?: boolean;
}

const BUTTON_CLASS =
  "shrink-0 border border-neutral-700 px-1.5 py-0.5 text-[12px] leading-none text-neutral-300 transition-colors hover:border-neutral-500 hover:text-white disabled:cursor-not-allowed disabled:border-neutral-800 disabled:text-neutral-600 disabled:hover:border-neutral-800 disabled:hover:text-neutral-600";

const ShareButton = ({
  label,
  tooltip,
  disabled,
  onClick,
}: {
  label: string;
  tooltip: string;
  disabled: boolean;
  onClick: () => void;
}) => (
  <Tooltip
    overlayClassName="pop-in pointer-events-none"
    destroyTooltipOnHide={true}
    placement="top"
    trigger={["hover"]}
    getTooltipContainer={() => document.body}
    overlay={<div className="px-2 py-1 bg-black text-white">{tooltip}</div>}
  >
    {/* A disabled button fires no pointer events, so the wrapper is what the
        tooltip listens on. */}
    <span className="inline-flex">
      <button
        type="button"
        disabled={disabled}
        onClick={onClick}
        className={BUTTON_CLASS}
      >
        {label}
      </button>
    </span>
  </Tooltip>
);

export default function QuestShareButtons({ quest, isGrouped }: Props) {
  if (isGrouped === undefined) {
    return null;
  }

  const notGroupedTooltip = "You need to be in a group to share quests.";

  return (
    <div className="flex shrink-0 items-center gap-1.5">
      <ShareButton
        label="Share Quest"
        tooltip={
          !isGrouped
            ? notGroupedTooltip
            : canShareQuest(quest)
              ? "Offer this quest to your group."
              : "Only quests you are on and have not progressed can be shared."
        }
        disabled={!isGrouped || !canShareQuest(quest)}
        onClick={() =>
          quest && void shareQuestsWithGroup({ questId: quest.id })
        }
      />
      <ShareButton
        label="Share All"
        tooltip={
          isGrouped
            ? "Offer every shareable quest to your group."
            : notGroupedTooltip
        }
        disabled={!isGrouped}
        onClick={() => void shareQuestsWithGroup({ shareAll: true })}
      />
    </div>
  );
}
