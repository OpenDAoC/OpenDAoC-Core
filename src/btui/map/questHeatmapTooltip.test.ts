import { describe, expect, it } from "vitest";

import type { MapMarker, Quest } from "../../models/Quest";
import {
  getQuestHeatmapTooltipEntries,
  getQuestHeatmapProgress,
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
    id: `marker-${questId}`,
    name: "Quest target",
    questId,
    questStepId,
  }) as MapMarker;

describe("quest heatmap tooltip", () => {
  it("lists each quest at a shared point once with its progress", () => {
    const firstMarker = marker(1);
    const duplicateFirstMarker = marker(1);
    const secondMarker = marker(2);
    const nearbyButSeparateMarker = marker(3);

    expect(
      getQuestHeatmapTooltipEntries(
        [
          { marker: firstMarker, x: 100, y: 100 },
          { marker: duplicateFirstMarker, x: 102, y: 99 },
          { marker: secondMarker, x: 101, y: 101 },
          { marker: nearbyButSeparateMarker, x: 109, y: 100 },
        ],
        firstMarker,
        [quest(1, "First quest", 2, 5), quest(2, "Second quest", 4, 8)],
      ),
    ).toEqual([
      { questId: 1, title: "First quest", progress: "2/5" },
      { questId: 2, title: "Second quest", progress: "4/8" },
    ]);
  });

  it("uses the marker step when a quest has several objectives", () => {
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

    expect(getQuestHeatmapProgress(multiStepQuest, marker(1, 11))).toBe("6/10");
  });
});
