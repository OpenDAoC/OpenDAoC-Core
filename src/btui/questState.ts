import { MapMarker, Quest } from "../models/Quest";
import { MapMarkerType } from "./components/MapMarker";

export const ButtonQuestFinishType = 1;

export const isAreaQuestValue = (value: unknown) =>
  String(value ?? "").toLowerCase() === "areaquest";

export const isAreaTaskQuestStart = (marker: MapMarker, quest: Quest) =>
  marker.type === MapMarkerType.QuestAccept &&
  (quest.isAreaQuest === true ||
    isAreaQuestValue(quest.type) ||
    isAreaQuestValue(quest.questType) ||
    isAreaQuestValue(quest.category) ||
    isAreaQuestValue(quest.customDesign) ||
    marker.metadata?.isAreaTask === true ||
    marker.metadata?.isAreaQuest === true ||
    isAreaQuestValue(marker.metadata?.type) ||
    isAreaQuestValue(marker.metadata?.questType));

/**
 * Area tasks are the "skull" quests: they are discovered from their map marker
 * rather than the quest list, so they are filtered out of the list itself.
 * The area-task signal is spread across several server-supplied fields, so a
 * quest counts if it is flagged directly or via any of its start markers.
 */
export const isAreaTaskQuest = (quest: Quest | undefined) => {
  if (!quest) {
    return false;
  }

  return (
    quest.isAreaQuest === true ||
    (quest.markers ?? []).some((marker) => isAreaTaskQuestStart(marker, quest))
  );
};

/**
 * Which step of a multi-step quest the player is on, for a "2/3" hint in the
 * quest lists. Single-step quests return null - the hint would say nothing.
 * The active step is authoritative; a quest that is finished or has none marked
 * active falls back to how many of its steps are done, so an untouched quest
 * reads as step 1 and a completed one as its last step.
 */
export const getQuestStepProgress = (quest: Quest | undefined) => {
  const steps = quest?.steps ?? [];
  if (steps.length < 2) {
    return null;
  }

  const activeIndex = steps.findIndex(
    (step) => step.isActive || step.id === quest?.currentStepId,
  );
  if (activeIndex !== -1) {
    return { current: activeIndex + 1, total: steps.length };
  }

  const completedCount = steps.filter(
    (step) => step.isComplete || step.current >= step.max,
  ).length;

  return {
    current: Math.min(completedCount + 1, steps.length),
    total: steps.length,
  };
};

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
