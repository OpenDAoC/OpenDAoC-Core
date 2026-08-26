import { describe, expect, it } from "vitest";

import {
  getEnhancementModeForOption,
  getEnhancementChoiceDetails,
  getEnhancementChoiceSummary,
  getEnhancementRouteCostText,
  getSealCostText,
  type EnhancePreviewResponse,
} from "./index";

describe("getSealCostText", () => {
  it.each([
    ["EmeraldSeal", "emerald seals"],
    ["SapphireSeal", "sapphire seals"],
    ["DiamondSeal", "diamond seals"],
  ])("shows the matching tier cost for %s", (sealCostId, expectedName) => {
    const option: EnhancePreviewResponse = {
      sealCostId,
      sealCostCount: 5,
    };

    expect(getSealCostText(option)).toBe(`5 ${expectedName}`);
  });

  it("prefers the server-provided display name", () => {
    const option: EnhancePreviewResponse = {
      sealCostId: "EmeraldSeal",
      sealCostName: "fiery-compatible emerald seals",
      sealCostCount: 5,
    };

    expect(getSealCostText(option)).toBe("5 fiery-compatible emerald seals");
  });
});

describe("automatic enhancement route", () => {
  it("routes recovered DF previews to seals", () => {
    const option: EnhancePreviewResponse = {
      darknessFallsSealEnhancement: true,
      sealCostId: "EmeraldSeal",
      sealCostCount: 5,
      preview: { barsNeeded: 99 } as EnhancePreviewResponse["preview"],
    };

    expect(getEnhancementModeForOption(option)).toBe("seals");
    expect(getEnhancementRouteCostText(option)).toBe("DF · 5 emerald seals");
  });

  it("routes ordinary previews to materials", () => {
    const option: EnhancePreviewResponse = {
      preview: {
        barsNeeded: 4,
        name: "arcanite metal bars",
      } as EnhancePreviewResponse["preview"],
    };

    expect(getEnhancementModeForOption(option)).toBe("materials");
    expect(getEnhancementRouteCostText(option)).toBe(
      "Materials · 4 arcanite metal bars",
    );
  });
});

describe("Recovered DF progression copy", () => {
  const recoveredOption: EnhancePreviewResponse = {
    darknessFallsSealEnhancement: true,
    sealCostId: "EmeraldSeal",
    sealCostCount: 5,
    skill: 1,
    preview: {
      levelIncrease: 3,
      qualityIncrease: 3,
    } as EnhancePreviewResponse["preview"],
  };

  it("describes activation instead of an immediate item upgrade", () => {
    expect(getEnhancementChoiceSummary(recoveredOption)).toContain(
      "Activates item leveling",
    );
    expect(getEnhancementChoiceSummary(recoveredOption)).not.toContain(
      "+3 item levels",
    );
    expect(getEnhancementChoiceDetails(recoveredOption)).toEqual([
      "Crafter rewarded whenever the item gains a level",
      "5 emerald seals",
    ]);
  });
});
