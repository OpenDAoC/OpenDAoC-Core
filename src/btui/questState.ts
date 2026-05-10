import { Quest } from "../models/Quest";

export const ButtonQuestFinishType = 1;

export const isQuestReadyToFinish = (quest: Quest | undefined) => {
  if (!quest || !quest.playerHas || quest.isFinished) {
    return false;
  }

  if (quest.isComplete) {
    return true;
  }

  if (quest.finishType !== ButtonQuestFinishType || !quest.steps?.length) {
    return false;
  }

  return quest.steps.every(
    (step) => step.isComplete || step.current >= step.max,
  );
};
