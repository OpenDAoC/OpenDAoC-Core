import { describe, expect, it } from "vitest";

import { applyQuestProgressUpdate } from "./useGetQuests";
import { Quest, QuestProgressUpdate } from "../models/Quest";

const quest = {
  id: 1,
  name: "Test",
  currentStepId: 10,
  isComplete: false,
  markers: [],
  steps: [
    {
      id: 10,
      description: "Capture a keep",
      current: 0,
      max: 1,
      goalGroup: 2,
      isActive: true,
    },
    {
      id: 11,
      description: "Kill enemies",
      current: 3,
      max: 10,
      goalGroup: 2,
      isActive: true,
    },
  ],
} as unknown as Quest;

const update = (
  steps: QuestProgressUpdate["steps"],
  currentStepId = -1,
  description = "Updated quest description",
): QuestProgressUpdate => ({
  questId: 1,
  currentStepId,
  activeStepIds: currentStepId >= 0 ? [currentStepId] : [],
  isComplete: false,
  description,
  steps,
  markers: [],
});

describe("applyQuestProgressUpdate", () => {
  it("refreshes the quest-level description when the current step changes", () => {
    const staleQuest = {
      ...quest,
      description: "Cathbad waits in Howth.",
    } as unknown as Quest;

    const [updated] = applyQuestProgressUpdate(
      [staleQuest],
      update(
        [
          {
            stepId: 11,
            current: 0,
            max: 1,
            isActive: true,
            stepDisplayText: "Speak with Sholto in Innis Carthaig. (0/1)",
          },
        ],
        11,
        "Sholto in Innis Carthaig knows how Morven's heirs may be found.",
      ),
    )!;

    expect(updated.description).toBe(
      "Sholto in Innis Carthaig knows how Morven's heirs may be found.",
    );
    expect(updated.currentStepId).toBe(11);
  });

  it("takes completion of an alternative from the server, not its counter", () => {
    const [updated] = applyQuestProgressUpdate(
      [quest],
      update([
        {
          stepId: 10,
          current: 1,
          max: 1,
          isActive: false,
          isComplete: true,
          goalGroup: 2,
        },
        {
          stepId: 11,
          current: 3,
          max: 10,
          isActive: false,
          isComplete: true,
          goalGroup: 2,
        },
      ]),
    )!;

    expect(updated.steps.map((step) => step.isComplete)).toEqual([true, true]);
    expect(updated.steps[1].current).toBe(3);
  });

  it("keeps a grouped step incomplete when the server says so", () => {
    const [updated] = applyQuestProgressUpdate(
      [quest],
      update([
        { stepId: 11, current: 10, max: 10, isActive: true, goalGroup: 2 },
      ]),
    )!;

    expect(updated.steps[1].isComplete).toBe(false);
  });

  it("still falls back to the counter for ungrouped steps", () => {
    const ungrouped = {
      ...quest,
      steps: [{ id: 10, description: "Talk", current: 0, max: 1 }],
    } as unknown as Quest;

    const [updated] = applyQuestProgressUpdate(
      [ungrouped],
      update([{ stepId: 10, current: 1, max: 1, isActive: false }]),
    )!;

    expect(updated.steps[0].isComplete).toBe(true);
  });
});
