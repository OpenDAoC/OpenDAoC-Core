import { MapMarker, Quest, QuestStep } from "../models/Quest";
import { MapMarkerType } from "./components/MapMarker";

export const ButtonQuestFinishType = 1;

/** Realm Chronicle lore quests: listed with ordinary quests, drawn with a faint gold accent. */
export const isLoreQuest = (quest: Quest | undefined) =>
  quest?.customDesign === "lore";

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
 * A goal group is a set of alternative steps that are OR'd together: the server
 * marks every member complete as soon as one of them is done, so a member can
 * report isComplete with current still below max. Steps carrying goalGroup 0
 * (or no goalGroup at all) are ordinary required steps and form a group of one.
 */
export interface QuestStepGroup {
  goalGroup: number;
  steps: QuestStep[];
  isComplete: boolean;
  isActive: boolean;
}

/**
 * Completion comes from the server, never from current >= max - an alternative
 * that was satisfied by its sibling is complete while its own counter is still
 * short. The counter is only a fallback for ungrouped steps on payloads that
 * predate the flag.
 */
export const isQuestStepComplete = (step: QuestStep) =>
  step.isComplete === true ||
  (!(step.goalGroup ?? 0) && step.current >= step.max);

/**
 * Folds consecutive steps sharing a non-zero goalGroup into one objective, so
 * an OR group is counted and rendered as a single entry rather than as several
 * steps the player has to do all of.
 */
export const groupQuestSteps = (
  steps: QuestStep[] | undefined,
): QuestStepGroup[] => {
  const groups: QuestStepGroup[] = [];

  for (const step of steps ?? []) {
    const goalGroup = step.goalGroup ?? 0;
    const previous = groups[groups.length - 1];

    if (goalGroup > 0 && previous?.goalGroup === goalGroup) {
      previous.steps.push(step);
      previous.isComplete = previous.isComplete || isQuestStepComplete(step);
      previous.isActive = previous.isActive || step.isActive === true;
      continue;
    }

    groups.push({
      goalGroup,
      steps: [step],
      isComplete: isQuestStepComplete(step),
      isActive: step.isActive === true,
    });
  }

  return groups;
};

/** The objective a step belongs to, including its OR alternatives. */
export const getQuestStepGroup = (
  quest: Quest | undefined,
  stepId: number | undefined,
) =>
  groupQuestSteps(quest?.steps).find((group) =>
    group.steps.some((step) => step.id === stepId),
  );

/**
 * Which objective of a multi-objective quest the player is on, for a "2/3" hint
 * in the quest lists. Single-objective quests return null - the hint would say
 * nothing. The active objective is authoritative; a quest that is finished or
 * has none marked active falls back to how many of its objectives are done, so
 * an untouched quest reads as objective 1 and a completed one as its last.
 */
export const getQuestStepProgress = (quest: Quest | undefined) => {
  const groups = groupQuestSteps(quest?.steps);
  if (groups.length < 2) {
    return null;
  }

  const activeIndex = groups.findIndex(
    (group) =>
      group.isActive ||
      group.steps.some((step) => step.id === quest?.currentStepId),
  );
  if (activeIndex !== -1) {
    return { current: activeIndex + 1, total: groups.length };
  }

  const completedCount = groups.filter((group) => group.isComplete).length;

  return {
    current: Math.min(completedCount + 1, groups.length),
    total: groups.length,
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

  return groupQuestSteps(quest.steps).every((group) => group.isComplete);
};
