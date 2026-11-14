import { describe, expect, it } from "vitest";

import type { Quest } from "../../models/Quest";
import { shouldAutoRevealQuest } from "./QuestDetailView";

describe("QuestDetailView exploration reveal", () => {
  it("auto reveals available Epic quests", () => {
    expect(
      shouldAutoRevealQuest({
        category: "Epic",
        playerHas: false,
        isFinished: false,
      } as Quest),
    ).toBe(true);
  });

  it("auto reveals available storyline quests listed under their zone", () => {
    expect(
      shouldAutoRevealQuest({
        category: "Journal",
        storyline: "Realm Follies",
        playerHas: false,
        isFinished: false,
      } as Quest),
    ).toBe(true);
  });

  it("still conceals ordinary unexplored available quests", () => {
    expect(
      shouldAutoRevealQuest({
        category: "East Svealand",
        playerHas: false,
        isFinished: false,
      } as Quest),
    ).toBe(false);
  });
});
