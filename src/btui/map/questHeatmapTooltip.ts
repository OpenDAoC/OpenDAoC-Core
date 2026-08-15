import type { MapMarker, Quest, QuestStep } from "../../models/Quest";

export interface HeatmapMarkerPoint {
  marker: MapMarker;
  x: number;
  y: number;
}

export interface HeatmapPoint {
  x: number;
  y: number;
}

export interface CanvasBounds {
  left: number;
  top: number;
  width: number;
  height: number;
}

export interface QuestHeatmapTooltipEntry {
  questId: number;
  title: string;
  progress: string;
}

// Keep the rendered heatmap and its deterministic quest association in sync.
export const HEATMAP_RADIUS = 25;
export const HEATMAP_BLUR_RADIUS = 50;
export const HEATMAP_FOOTPRINT_RADIUS = HEATMAP_RADIUS + HEATMAP_BLUR_RADIUS;
export const HEATMAP_ALPHA_THRESHOLD = 0;

/**
 * Converts a viewport pointer position to the canvas backing-store coordinate
 * used for both heatmap pixels and marker draw coordinates. getBoundingClientRect
 * reflects the map's CSS pan/zoom transform while canvas.width does not.
 */
export const getHeatmapCanvasPoint = (
  clientX: number,
  clientY: number,
  bounds: CanvasBounds,
  canvasWidth: number,
  canvasHeight: number,
): HeatmapPoint | null => {
  if (bounds.width <= 0 || bounds.height <= 0) {
    return null;
  }

  const x = ((clientX - bounds.left) * canvasWidth) / bounds.width;
  const y = ((clientY - bounds.top) * canvasHeight) / bounds.height;
  if (x < 0 || y < 0 || x >= canvasWidth || y >= canvasHeight) {
    return null;
  }

  return { x, y };
};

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
 * Returns each quest whose rendered heat footprint can contribute to a point.
 * A quest may have several markers in that footprint; its closest one determines
 * the step-specific progress shown in the single deduplicated tooltip entry.
 */
export const getQuestHeatmapTooltipEntries = (
  markerPoints: HeatmapMarkerPoint[],
  hoveredPoint: HeatmapPoint,
  quests: Quest[],
): QuestHeatmapTooltipEntry[] => {
  const questsById = new Map(quests.map((quest) => [quest.id, quest]));
  const nearestMarkerByQuestId = new Map<
    number,
    { marker: MapMarker; distance: number; order: number }
  >();

  markerPoints.forEach(({ marker, x, y }, order) => {
    const questId = marker.questId;
    const quest = questId == null ? undefined : questsById.get(questId);
    const distance = Math.hypot(x - hoveredPoint.x, y - hoveredPoint.y);
    // stackBlur spreads each radial point through a square box. The marker
    // contributes precisely when that box intersects the original radial disk.
    const footprintDistance = Math.hypot(
      Math.max(0, Math.abs(x - hoveredPoint.x) - HEATMAP_BLUR_RADIUS),
      Math.max(0, Math.abs(y - hoveredPoint.y) - HEATMAP_BLUR_RADIUS),
    );
    if (!quest || footprintDistance > HEATMAP_RADIUS) {
      return;
    }

    const existing = nearestMarkerByQuestId.get(quest.id);
    if (!existing || distance < existing.distance) {
      nearestMarkerByQuestId.set(quest.id, { marker, distance, order });
    }
  });

  return [...nearestMarkerByQuestId.entries()]
    .sort(([, a], [, b]) => a.order - b.order)
    .map(([questId, { marker }]) => {
      const quest = questsById.get(questId)!;
      return {
        questId,
        title: quest.name || "Quest",
        progress: getQuestHeatmapProgress(quest, marker),
      };
    });
};
