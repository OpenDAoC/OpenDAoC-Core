import type { MapMarker, Quest, QuestStep } from "../../models/Quest";

export interface HeatmapMarkerPoint {
  marker: MapMarker;
  x: number;
  y: number;
}

export interface QuestHeatmapTooltipEntry {
  questId: number;
  title: string;
  progress: string;
}

// Markers at nearly the same draw coordinate represent the same map point.
// Keep this small so nearby, unrelated objectives remain separate tooltips.
export const HEATMAP_SHARED_POINT_DISTANCE = 8;

const getProgressStep = (
  quest: Quest,
  marker: MapMarker,
): QuestStep | undefined =>
  quest.steps.find((step) => step.id === marker.questStepId) ??
  quest.steps.find((step) => step.id === quest.currentStepId) ??
  quest.steps.find((step) => step.isActive) ??
  quest.steps.find((step) => !step.isComplete);

export const getQuestHeatmapProgress = (
  quest: Quest,
  marker: MapMarker,
): string => {
  const step = getProgressStep(quest, marker);
  if (step?.max && step.max > 0) {
    return `${Math.max(0, step.current ?? 0)}/${step.max}`;
  }

  const activeStepIndex = quest.steps.findIndex(
    (candidate) => candidate.id === step?.id,
  );
  if (activeStepIndex !== -1 && quest.steps.length > 1) {
    return `Step ${activeStepIndex + 1}/${quest.steps.length}`;
  }

  return "In progress";
};

/**
 * Returns the distinct quests represented at the selected heatmap point.
 * Quest ids are supplied while combining each quest's markers, which also
 * keeps this reliable for marker payloads that omit the optional questId.
 */
export const getQuestHeatmapTooltipEntries = (
  markerPoints: HeatmapMarkerPoint[],
  closestMarker: MapMarker,
  quests: Quest[],
): QuestHeatmapTooltipEntry[] => {
  const closestPoint = markerPoints.find(
    (point) => point.marker === closestMarker,
  );
  if (!closestPoint) {
    return [];
  }

  const questsById = new Map(quests.map((quest) => [quest.id, quest]));
  const seenQuestIds = new Set<number>();

  return markerPoints.flatMap(({ marker, x, y }) => {
    if (
      Math.hypot(x - closestPoint.x, y - closestPoint.y) >
      HEATMAP_SHARED_POINT_DISTANCE
    ) {
      return [];
    }

    const questId = marker.questId;
    const quest = questId == null ? undefined : questsById.get(questId);
    if (!quest || seenQuestIds.has(quest.id)) {
      return [];
    }

    seenQuestIds.add(quest.id);
    return [
      {
        questId: quest.id,
        title: quest.name || "Quest",
        progress: getQuestHeatmapProgress(quest, marker),
      },
    ];
  });
};
