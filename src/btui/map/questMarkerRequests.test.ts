import { describe, expect, it } from "vitest";

import { applyQuestProgressUpdate } from "../../hooks/useGetQuests";
import type { Quest } from "../../models/Quest";
import { QuestMarkerRequestTracker } from "./useQuestLogic";

const baseQuest = (): Quest =>
  ({
    id: 7,
    name: "Quest",
    currentStepId: 10,
    markers: [{ id: "old-marker" }],
    steps: [
      {
        id: 10,
        description: "Find the objective",
        current: 0,
        max: 1,
        isActive: true,
      },
    ],
  }) as Quest;

describe("quest marker authority", () => {
  it("keeps an empty live marker replacement authoritative", () => {
    const updated = applyQuestProgressUpdate([baseQuest()], {
      questId: 7,
      currentStepId: 11,
      activeStepIds: [],
      isComplete: false,
      steps: [],
      markers: [],
    });

    expect(updated?.[0].markers).toEqual([]);
    expect(updated?.[0].markersAreAuthoritative).toBe(true);
  });

  it("invalidates obsolete marker requests when a newer source arrives", () => {
    const tracker = new QuestMarkerRequestTracker();
    const firstRequest = tracker.advance(7, "cached-step-10", false);
    expect(firstRequest.shouldFetch).toBe(true);
    expect(
      tracker.isCurrentFetch(7, firstRequest.generation, firstRequest.version),
    ).toBe(true);

    // An empty live replacement is still a new, authoritative source.
    tracker.advance(7, "live-step-11-empty-markers", true);
    expect(
      tracker.isCurrentFetch(7, firstRequest.generation, firstRequest.version),
    ).toBe(false);

    const secondRequest = tracker.advance(7, "cached-step-12", false);
    expect(secondRequest.shouldFetch).toBe(true);
    expect(
      tracker.isCurrentFetch(7, firstRequest.generation, firstRequest.version),
    ).toBe(false);
    expect(
      tracker.isCurrentFetch(
        7,
        secondRequest.generation,
        secondRequest.version,
      ),
    ).toBe(true);
  });

  it("rejects a delayed marker response after switching characters with the same quest id", () => {
    const tracker = new QuestMarkerRequestTracker();
    tracker.setScope("first-character");
    const oldCharacterRequest = tracker.advance(7, "cached-step-10", false);
    expect(oldCharacterRequest.shouldFetch).toBe(true);

    // The new character can have the same quest id and even the same progress
    // signature; scope invalidation, not the signature, rejects the old reply.
    tracker.setScope("second-character");
    const newCharacterRequest = tracker.advance(7, "cached-step-10", false);

    expect(
      tracker.isCurrentFetch(
        7,
        oldCharacterRequest.generation,
        oldCharacterRequest.version,
      ),
    ).toBe(false);
    expect(newCharacterRequest.shouldFetch).toBe(true);
    expect(
      tracker.isCurrentFetch(
        7,
        newCharacterRequest.generation,
        newCharacterRequest.version,
      ),
    ).toBe(true);
  });

  it("retries a current failed request with a new version and ignores its late success", () => {
    const tracker = new QuestMarkerRequestTracker();
    tracker.setScope("character");
    const failedRequest = tracker.advance(7, "cached-step-10", false);

    expect(
      tracker.failFetch(7, failedRequest.generation, failedRequest.version),
    ).toBe(true);
    expect(
      tracker.isCurrentFetch(
        7,
        failedRequest.generation,
        failedRequest.version,
      ),
    ).toBe(false);

    const retry = tracker.advance(7, "cached-step-10", false);
    expect(retry.shouldFetch).toBe(true);
    expect(retry.version).not.toBe(failedRequest.version);
    expect(
      tracker.isCurrentFetch(
        7,
        failedRequest.generation,
        failedRequest.version,
      ),
    ).toBe(false);
    expect(tracker.isCurrentFetch(7, retry.generation, retry.version)).toBe(
      true,
    );

    // A stale error cannot reset the retry that superseded it.
    expect(
      tracker.failFetch(7, failedRequest.generation, failedRequest.version),
    ).toBe(false);
  });
});
