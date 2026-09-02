import { toast } from "react-toastify";
import { Quest } from "../models/Quest";
import { shareQuests } from "./api/player";

export type ShareQuestTarget = { questId: number } | { shareAll: true };

// The server only offers a quest that is still on its first step, so a quest
// the player has already progressed is refused rather than shared.
export const canShareQuest = (quest?: Quest) => {
  if (!quest?.playerHas || quest.isFinished) {
    return false;
  }

  const firstStep = quest.steps?.[0];
  return !firstStep || firstStep.id === quest.currentStepId;
};

// Every member gets a single dialog covering everything offered to them, and a
// new offer auto-declines the one still on their screen, so overlapping shares
// are dropped rather than queued.
let sharePending = false;

export const shareQuestsWithGroup = async (target: ShareQuestTarget) => {
  if (sharePending) {
    return;
  }

  sharePending = true;
  try {
    const response = await shareQuests(target);

    if (!response?.success) {
      toast.error(response?.error || "Failed to share quests.");
      return;
    }

    if (!response.sharedCount) {
      toast.info("No new quests shared");
      return;
    }

    const questCount = response.questCount ?? 1;
    toast.success(
      questCount > 1 ? `${questCount} quests shared` : "Quest shared",
    );
  } catch (error) {
    console.error("[QuestSharing] Failed to share quests", { target, error });
    toast.error("Failed to share quests.");
  } finally {
    sharePending = false;
  }
};
