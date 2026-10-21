import { describe, expect, it } from "vitest";

import { eCraftingSkill } from "../../util";
import {
  getEnhancementRouteCostText,
  getEnhanceAllItems,
  getBaseSlot,
  getItemStatus,
  getSealCostText,
  getSlots,
  getSpecialSlot,
  isSealItem,
  type EnhancePreviewResponse,
  type ItemToEnhance,
} from "./model";

const item = (overrides: Partial<ItemToEnhance> = {}): ItemToEnhance => ({
  name: "Bloodied Falchion",
  model: 1,
  objectId: "item-1",
  level: 42,
  quality: 94,
  slot: 10,
  ...overrides,
});

const baseRoute: EnhancePreviewResponse = {
  skill: eCraftingSkill.WeaponCrafting,
  resultText: "+3 levels · +3% quality",
  preview: { barsNeeded: 0, levelIncrease: 3, qualityIncrease: 3 },
};

const notMyCraft = (
  skill: eCraftingSkill,
  craft: string,
): EnhancePreviewResponse => ({
  skill,
  error: `Only a crafter whose main craft is ${craft} can add this enhancement.`,
});

describe("getSealCostText", () => {
  it.each([
    ["EmeraldSeal", "emerald seals"],
    ["SapphireSeal", "sapphire seals"],
    ["DiamondSeal", "diamond seals"],
  ])("shows the matching tier cost for %s", (sealCostId, expectedName) => {
    expect(getSealCostText({ sealCostId, sealCostCount: 5 })).toBe(
      `5 ${expectedName}`,
    );
  });

  it("prefers the server-provided display name", () => {
    expect(
      getSealCostText({
        sealCostId: "EmeraldSeal",
        sealCostName: "fiery-compatible emerald seals",
        sealCostCount: 5,
      }),
    ).toBe("5 fiery-compatible emerald seals");
  });
});

describe("cost text", () => {
  it("routes recovered DF previews to seals", () => {
    expect(
      getEnhancementRouteCostText({
        darknessFallsSealEnhancement: true,
        sealCostId: "EmeraldSeal",
        sealCostCount: 5,
        preview: { barsNeeded: 99 },
      }),
    ).toBe("Seals · 5 emerald seals");
  });

  it("calls every enhancement free", () => {
    expect(getEnhancementRouteCostText(baseRoute)).toBe("Free · main craft");
  });
});

describe("base craft enhancement", () => {
  it("shows the exact level and quality change when it is your craft", () => {
    const slot = getBaseSlot(item({ baseEnhancementPreview: baseRoute }));

    expect(slot.state).toBe("ready");
    expect(slot.result).toBe("+3 levels · +3% quality");
    expect(slot.detail).toBe("Level 42 → 45 · Quality 94% → 97%");
  });

  it("says who can add it when it is not your craft", () => {
    const slot = getBaseSlot(
      item({
        baseEnhancementPreview: notMyCraft(
          eCraftingSkill.ArmorCrafting,
          "Armorcrafting",
        ),
      }),
    );

    expect(slot.state).toBe("other");
    expect(slot.detail).toBe(
      "A crafter who specializes in Armorcrafting can add this.",
    );
  });

  it("reports who enhanced an item", () => {
    const slot = getBaseSlot(
      item({
        baseEnhancement: {
          enhancedBy: "Kara",
          enhancementType: eCraftingSkill.WeaponCrafting,
        },
      }),
    );

    expect(slot.state).toBe("done");
    expect(slot.enhancedBy).toBe("Kara");
  });

  it("explains items with no base craft", () => {
    expect(getBaseSlot(item()).state).toBe("none");
  });
});

describe("Spellcraft and Alchemy", () => {
  it("shows exactly what your craft adds", () => {
    const slot = getSpecialSlot(
      item({
        spellcraftEnhancementPreview: {
          skill: eCraftingSkill.SpellCrafting,
          resultText: "Damage Add · up to +30 to your weakest main stat",
          preview: {},
        },
      }),
      "spellcraft",
    );

    expect(slot.state).toBe("ready");
    expect(slot.result).toBe(
      "Damage Add · up to +30 to your weakest main stat",
    );
  });

  it("leaves another crafter's enhancement open for them", () => {
    expect(
      getSpecialSlot(
        item({
          alchemyEnhancementPreview: notMyCraft(
            eCraftingSkill.Alchemy,
            "Alchemy",
          ),
        }),
        "alchemy",
      ).state,
    ).toBe("other");
  });

  it("can hold all three at once", () => {
    const full = item({
      baseEnhancement: { enhancementType: eCraftingSkill.WeaponCrafting },
      spellcraftEnhancement: {
        enhancementType: eCraftingSkill.SpellCrafting,
        result: "Damage Add",
      },
      alchemyEnhancement: {
        enhancementType: eCraftingSkill.Alchemy,
        result: "Cold Blast proc · 60",
      },
    });

    expect(getSlots(full).map((slot) => slot.state)).toEqual([
      "done",
      "done",
      "done",
    ]);
  });
});

describe("item status", () => {
  it("lists what you can add", () => {
    expect(
      getItemStatus(item({ baseEnhancementPreview: baseRoute }), false),
    ).toEqual({
      status: "ready",
      label: "Ready to enhance",
    });
  });

  it("marks items waiting on another player's approval", () => {
    expect(getItemStatus(item(), true).status).toBe("waiting");
  });

  it("shows stage progress for enhanced items", () => {
    const enhanced = item({
      baseEnhancement: { enhancementType: eCraftingSkill.WeaponCrafting },
      awakening: { step: 1, steps: 3, points: 12, pointsNeeded: 30 },
    });

    expect(getItemStatus(enhanced, false).label).toBe("Stage 1/3");
  });

  it("recognises seal items", () => {
    expect(
      isSealItem(
        item({
          baseEnhancementPreview: {
            darknessFallsSealEnhancement: true,
            preview: {},
          },
        }),
      ),
    ).toBe(true);
  });
});

describe("Enhance all", () => {
  it("only counts items you can enhance with your craft", () => {
    const items = [
      item({ objectId: "a", baseEnhancementPreview: baseRoute }),
      item({
        objectId: "b",
        baseEnhancementPreview: notMyCraft(
          eCraftingSkill.ArmorCrafting,
          "Armorcrafting",
        ),
      }),
      item({
        objectId: "c",
        baseEnhancement: { enhancementType: eCraftingSkill.WeaponCrafting },
      }),
    ];

    expect(
      getEnhanceAllItems(items).map((entry: ItemToEnhance) => entry.objectId),
    ).toEqual(["a"]);
  });
});
