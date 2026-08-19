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
  description?: string;
  progress: string;
}

// The visible heatmap and its contributor masks use this same radial stamp.
// There is deliberately no post-process blur: blurring the alpha channel made
// the centre of an isolated objective almost transparent and made geometric
// hover association diverge from the raster that was actually displayed.
export const HEATMAP_RADIUS = 25;
export const HEATMAP_INTENSITY = 0.5;
// Alpha 1 is technically drawn but is not a useful visible red-zone edge.
// The composited display uses this threshold for its visible red-zone edge.
export const HEATMAP_ALPHA_THRESHOLD = 8;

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

/**
 * Associates a visible composite pixel with every quest that supplied a
 * non-zero per-quest sample. The display threshold is deliberately evaluated
 * once here rather than independently against every contributor: several weak
 * fringes can form a visible composite, and a weak fringe beside a strong one
 * still belongs to the red zone the player is hovering.
 *
 * This is the sole opening/listing rule. A non-empty result opens the tooltip,
 * and the same ids are used to construct its entries.
 */
export const getVisibleHeatmapContributorQuestIds = (
  displayAlpha: number,
  alphaByQuestId: ReadonlyMap<number, number>,
): Set<number> => {
  if (displayAlpha <= HEATMAP_ALPHA_THRESHOLD) {
    return new Set();
  }

  return new Set(
    [...alphaByQuestId].flatMap(([questId, alpha]) =>
      alpha > 0 ? [questId] : [],
    ),
  );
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
 * Returns every quest whose per-quest heatmap mask contributes at the hovered
 * backing-store pixel. Multiple markers for a quest collapse to its nearest
 * contributor, with source order breaking equal-distance ties deterministically.
 */
export const getQuestHeatmapTooltipEntries = (
  markerPoints: HeatmapMarkerPoint[],
  hoveredPoint: HeatmapPoint,
  quests: Quest[],
  contributingQuestIds: ReadonlySet<number>,
): QuestHeatmapTooltipEntry[] => {
  const questsById = new Map(quests.map((quest) => [quest.id, quest]));
  const nearestMarkerByQuestId = new Map<
    number,
    { marker: MapMarker; distance: number; order: number }
  >();

  markerPoints.forEach(({ marker, x, y }, order) => {
    const questId = marker.questId;
    const quest = questId == null ? undefined : questsById.get(questId);
    if (!quest || !contributingQuestIds.has(quest.id)) {
      return;
    }

    const distance = Math.hypot(x - hoveredPoint.x, y - hoveredPoint.y);
    const existing = nearestMarkerByQuestId.get(quest.id);
    if (
      !existing ||
      distance < existing.distance ||
      (distance === existing.distance && order < existing.order)
    ) {
      nearestMarkerByQuestId.set(quest.id, { marker, distance, order });
    }
  });

  return [...nearestMarkerByQuestId.entries()]
    .sort(([, a], [, b]) => a.order - b.order)
    .map(([questId, { marker }]) => {
      const quest = questsById.get(questId)!;
      const step = getProgressStep(quest, marker);
      const description =
        typeof step?.description === "string" ? step.description.trim() : "";
      return {
        questId,
        title: quest.name || "Quest",
        ...(description ? { description } : {}),
        progress: getQuestHeatmapProgress(quest, marker),
      };
    });
};
