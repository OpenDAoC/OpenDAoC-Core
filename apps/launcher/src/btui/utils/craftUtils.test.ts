import { describe, expect, it } from "vitest";

import type { PlayerInfo } from "../api/player";
import { eCraftingSkill } from "../../util";
import {
  isCraftRecipeUnlocked,
  RECIPE_VISIBILITY_SKILL_BUFFER,
} from "./craftUtils";

const playerInfo = (spellcrafting: number) =>
  ({ craftSkills: { SpellCrafting: spellcrafting } }) as PlayerInfo;

describe("craft recipe unlocks", () => {
  it("uses the same 200-point boundary as the Craft window", () => {
    expect(RECIPE_VISIBILITY_SKILL_BUFFER).toBe(200);
    expect(
      isCraftRecipeUnlocked(playerInfo(840), eCraftingSkill.SpellCrafting, {
        skill: 1040,
      }),
    ).toBe(true);
    expect(
      isCraftRecipeUnlocked(playerInfo(840), eCraftingSkill.SpellCrafting, {
        skill: 1041,
      }),
    ).toBe(false);
  });

  it("treats missing player, skill, or recipe data as locked", () => {
    expect(
      isCraftRecipeUnlocked(undefined, eCraftingSkill.SpellCrafting, {
        skill: 1,
      }),
    ).toBe(false);
    expect(
      isCraftRecipeUnlocked(playerInfo(840), eCraftingSkill.NoCrafting, {
        skill: 1,
      }),
    ).toBe(false);
    expect(
      isCraftRecipeUnlocked(
        playerInfo(840),
        eCraftingSkill.SpellCrafting,
        null,
      ),
    ).toBe(false);
  });
});
