import { describe, expect, it } from "vitest";

import { Quest, QuestStep } from "../models/Quest";
import {
  getQuestStepGroup,
  getQuestStepProgress,
  groupQuestSteps,
  isQuestReadyToFinish,
  isQuestStepComplete,
} from "./questState";

const step = (partial: Partial<QuestStep> & { id: number }): QuestStep => ({
  description: `Step ${partial.id}`,
  current: 0,
  max: 1,
  ...partial,
});

const quest = (steps: QuestStep[], partial: Partial<Quest> = {}): Quest =>
  ({
    id: 1,
    name: "Test",
    steps,
    currentStepId: steps[0]?.id ?? -1,
    isComplete: false,
    markers: [],
    ...partial,
  }) as Quest;

describe("quest goal groups", () => {
  it("keeps ungrouped steps as one objective each", () => {
    const groups = groupQuestSteps([
      step({ id: 1, goalGroup: 0 }),
      step({ id: 2 }),
    ]);

    expect(groups).toHaveLength(2);
    expect(groups.every((group) => group.steps.length === 1)).toBe(true);
  });

  it("folds consecutive steps sharing a non-zero group into one objective", () => {
    const groups = groupQuestSteps([
      step({ id: 1 }),
      step({ id: 2, goalGroup: 3 }),
      step({ id: 3, goalGroup: 3, max: 10 }),
      step({ id: 4, goalGroup: 4 }),
    ]);

    expect(groups.map((group) => group.steps.map((s) => s.id))).toEqual([
      [1],
      [2, 3],
      [4],
    ]);
  });

  it("treats a group as complete when any member reports complete", () => {
    const [group] = groupQuestSteps([
      step({ id: 1, goalGroup: 2, isComplete: true }),
      step({ id: 2, goalGroup: 2, current: 3, max: 10, isComplete: true }),
    ]);

    expect(group.isComplete).toBe(true);
  });

  it("never derives completion of a grouped step from its counter", () => {
    expect(
      isQuestStepComplete(step({ id: 1, goalGroup: 2, current: 5, max: 5 })),
    ).toBe(false);
    expect(isQuestStepComplete(step({ id: 1, current: 5, max: 5 }))).toBe(true);
  });

  it("keeps an unaccepted zero-of-one catalog step incomplete", () => {
    expect(
      isQuestStepComplete(
        step({ id: 9999, current: 0, max: 1, isComplete: false }),
      ),
    ).toBe(false);
  });

  it("finds the group a step belongs to", () => {
    const target = quest([
      step({ id: 1 }),
      step({ id: 2, goalGroup: 7 }),
      step({ id: 3, goalGroup: 7 }),
    ]);

    expect(getQuestStepGroup(target, 3)?.steps.map((s) => s.id)).toEqual([
      2, 3,
    ]);
  });

  it("counts a group as a single objective in the step hint", () => {
    const target = quest(
      [
        step({ id: 1, isComplete: true }),
        step({ id: 2, goalGroup: 5, isActive: true }),
        step({ id: 3, goalGroup: 5, isActive: true }),
        step({ id: 4 }),
      ],
      { currentStepId: 2 },
    );

    expect(getQuestStepProgress(target)).toEqual({ current: 2, total: 3 });
  });

  it("is ready to finish once every group is resolved", () => {
    const target = quest(
      [
        step({ id: 1, isComplete: true }),
        step({ id: 2, goalGroup: 5, isComplete: true }),
        step({ id: 3, goalGroup: 5, current: 2, max: 10, isComplete: true }),
      ],
      { playerHas: true, finishType: 1 },
    );

    expect(isQuestReadyToFinish(target)).toBe(true);
  });
});
