import { describe, expect, it } from "vitest";

import type { MapMarker, Quest } from "../../models/Quest";
import {
  getHeatmapCanvasPoint,
  getQuestHeatmapTooltipEntries,
  getQuestHeatmapProgress,
  getVisibleHeatmapContributorQuestIds,
  HEATMAP_ALPHA_THRESHOLD,
  HEATMAP_INTENSITY,
} from "./questHeatmapTooltip";

const quest = (id: number, name: string, current = 0, max = 1): Quest =>
  ({
    id,
    name,
    currentStepId: id * 10,
    steps: [
      {
        id: id * 10,
        description: "Defeat enemies",
        current,
        max,
        isActive: true,
      },
    ],
  }) as Quest;

const marker = (questId: number, questStepId = questId * 10): MapMarker =>
  ({
    id: `marker-${questId}-${questStepId}`,
    name: "Quest target",
    questId,
    questStepId,
  }) as MapMarker;

describe("quest heatmap tooltip", () => {
  it("includes every quest sampled into a visible composite and no hidden composite", () => {
    const firstMarker = marker(1);
    const duplicateFirstMarker = marker(1);
    const secondMarker = marker(2);
    const zeroAlphaMarker = marker(3);
    const quests = [
      quest(1, "First quest", 2, 5),
      quest(2, "Second quest", 4, 8),
      quest(3, "No visible contribution", 1, 2),
    ];
    // A 50% centre alpha preserves the previous clearly visible red zone;
    // contributor masks sample this same raster instead of a larger estimate.
    expect(HEATMAP_INTENSITY).toBe(0.5);
    expect(HEATMAP_ALPHA_THRESHOLD).toBe(8);
    const contributorIds = getVisibleHeatmapContributorQuestIds(
      128,
      new Map([
        [1, 128],
        [2, HEATMAP_ALPHA_THRESHOLD + 1],
        [3, 0],
      ]),
    );

    expect(
      getQuestHeatmapTooltipEntries(
        [
          { marker: firstMarker, x: 100, y: 100 },
          { marker: duplicateFirstMarker, x: 102, y: 99 },
          { marker: secondMarker, x: 101, y: 101 },
          { marker: zeroAlphaMarker, x: 100, y: 100 },
        ],
        { x: 100, y: 100 },
        quests,
        contributorIds,
      ),
    ).toEqual([
      {
        questId: 1,
        title: "First quest",
        description: "Defeat enemies",
        progress: "2/5",
      },
      {
        questId: 2,
        title: "Second quest",
        description: "Defeat enemies",
        progress: "4/8",
      },
    ]);

    const progressedQuests = [
      {
        ...quests[0],
        steps: [{ ...quests[0].steps[0], current: 3 }],
      },
      quests[1],
      quests[2],
    ];
    expect(
      getQuestHeatmapTooltipEntries(
        [{ marker: firstMarker, x: 100, y: 100 }],
        { x: 100, y: 100 },
        progressedQuests,
        new Set([1]),
      ),
    ).toEqual([
      {
        questId: 1,
        title: "First quest",
        description: "Defeat enemies",
        progress: "3/5",
      },
    ]);
  });

  it("includes weak overlapping contributors whenever their composite is visible", () => {
    // Two alpha-5 fringes composite above the alpha-8 visible edge. Neither
    // source may be independently thresholded out of the tooltip.
    expect(
      getVisibleHeatmapContributorQuestIds(
        HEATMAP_ALPHA_THRESHOLD + 2,
        new Map([
          [1, 5],
          [2, 5],
        ]),
      ),
    ).toEqual(new Set([1, 2]));

    // A weak fringe beside a strong stamp is still associated with the visible
    // red zone, while the exact same samples stay hidden below the display edge.
    expect(
      getVisibleHeatmapContributorQuestIds(
        128,
        new Map([
          [1, 3],
          [2, 128],
        ]),
      ),
    ).toEqual(new Set([1, 2]));
    expect(
      getVisibleHeatmapContributorQuestIds(
        HEATMAP_ALPHA_THRESHOLD,
        new Map([
          [1, 128],
          [2, 128],
        ]),
      ),
    ).toEqual(new Set());
  });

  it("deduplicates a quest and uses its nearest contributing marker step", () => {
    const multiStepQuest = {
      ...quest(1, "Multi-step quest", 1, 3),
      currentStepId: 10,
      steps: [
        {
          id: 10,
          description: "First objective",
          current: 1,
          max: 3,
          isActive: true,
        },
        {
          id: 11,
          description: "Second objective",
          current: 6,
          max: 10,
        },
      ],
    } as Quest;

    expect(
      getQuestHeatmapTooltipEntries(
        [
          { marker: marker(1, 10), x: 140, y: 100 },
          { marker: marker(1, 11), x: 105, y: 100 },
        ],
        { x: 100, y: 100 },
        [multiStepQuest],
        new Set([1]),
      ),
    ).toEqual([
      {
        questId: 1,
        title: "Multi-step quest",
        description: "Second objective",
        progress: "6/10",
      },
    ]);
    expect(getQuestHeatmapProgress(multiStepQuest, marker(1, 11))).toBe("6/10");
  });

  it("refreshes the description when a same-title quest advances steps", () => {
    const firstStepQuest = {
      ...quest(4, "Same title", 0, 1),
      currentStepId: 40,
      steps: [
        {
          id: 40,
          description: "Find the hidden key",
          current: 0,
          max: 1,
          isActive: true,
        },
        {
          id: 41,
          description: "Unlock the ancient door",
          current: 0,
          max: 1,
        },
      ],
    } as Quest;
    const currentStepMarker = { ...marker(4), questStepId: undefined };
    const markerPoints = [{ marker: currentStepMarker, x: 100, y: 100 }];

    expect(
      getQuestHeatmapTooltipEntries(
        markerPoints,
        { x: 100, y: 100 },
        [firstStepQuest],
        new Set([4]),
      ),
    ).toEqual([
      {
        questId: 4,
        title: "Same title",
        description: "Find the hidden key",
        progress: "0/1",
      },
    ]);

    const secondStepQuest = {
      ...firstStepQuest,
      currentStepId: 41,
      steps: firstStepQuest.steps.map((step) => ({
        ...step,
        isActive: step.id === 41,
      })),
    };
    expect(
      getQuestHeatmapTooltipEntries(
        markerPoints,
        { x: 100, y: 100 },
        [secondStepQuest],
        new Set([4]),
      ),
    ).toEqual([
      {
        questId: 4,
        title: "Same title",
        description: "Unlock the ancient door",
        progress: "0/1",
      },
    ]);
  });

  it("omits absent or blank step descriptions", () => {
    const questWithoutDescription = {
      ...quest(5, "No description"),
      steps: [
        {
          id: 50,
          description: "  ",
          current: 0,
          max: 1,
          isActive: true,
        },
      ],
    } as Quest;

    expect(
      getQuestHeatmapTooltipEntries(
        [{ marker: marker(5), x: 100, y: 100 }],
        { x: 100, y: 100 },
        [questWithoutDescription],
        new Set([5]),
      ),
    ).toEqual([{ questId: 5, title: "No description", progress: "0/1" }]);
  });

  it("normalizes viewport coordinates to the canvas backing store", () => {
    expect(
      getHeatmapCanvasPoint(
        160,
        95,
        { left: 10, top: 20, width: 300, height: 150 },
        600,
        300,
      ),
    ).toEqual({ x: 300, y: 150 });
    expect(
      getHeatmapCanvasPoint(
        9,
        95,
        { left: 10, top: 20, width: 300, height: 150 },
        600,
        300,
      ),
    ).toBeNull();
  });
});
