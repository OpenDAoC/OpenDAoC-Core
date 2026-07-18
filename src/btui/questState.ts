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
