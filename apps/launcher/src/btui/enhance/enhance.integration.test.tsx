import { fireEvent, render, screen } from "@testing-library/react";
import { beforeEach, describe, expect, it, vi } from "vitest";

import { httpGet } from "../../http/http";
import { eCraftingSkill } from "../../util";
import Enhance from "./index";

vi.mock("../../http/http", () => ({
  httpGet: vi.fn(),
  httpPost: vi.fn(),
  isCefInGame: false,
  isTauri: false,
  isBTUIRuntime: false,
  isCompanionWindow: false,
  isLauncherCefMode: false,
  isInExecutable: () => false,
  setLauncherBtuiPresentation: vi.fn(),
}));

vi.mock("../hooks/useIconVersion", () => ({
  useIconVersion: () => ({
    iconVersion: "old",
    showPicker: false,
    setIconVersion: vi.fn(),
  }),
}));

vi.mock("../hooks/useEquippedGear", () => ({
  useEquippedGear: () => ({ gear: {}, refetchGear: vi.fn() }),
}));

const mockedHttpGet = vi.mocked(httpGet);

const materialPreview = (skill: eCraftingSkill) => ({
  skill,
  crafterName: "Test crafter",
  preview: {
    barsNeeded: 4,
    barsCount: 10,
    name: "heartwood wooden boards",
    levelIncrease: 3,
    qualityIncrease: 3,
  },
});

const renderEnhance = () =>
  render(
    <Enhance
      chosenCraftSkill={eCraftingSkill.SpellCrafting}
      inventoryItems={[]}
      playerInfo={
        {
          name: "Archer",
          level: 50,
          craftSkillValue: eCraftingSkill.SpellCrafting,
        } as never
      }
      refetchInventory={vi.fn()}
      updatePlayerInfo={vi.fn()}
      setChosenCraftSkill={vi.fn()}
    />,
  );

describe("Enhance server response integration", () => {
  beforeEach(() => {
    mockedHttpGet.mockReset();
  });

  it("shows only remaining material routes for an ordinary base-enhanced bow", async () => {
    mockedHttpGet.mockResolvedValue({
      success: true,
      pendingRequests: [],
      players: [
        {
          name: "Archer",
          items: [
            {
              objectId: "ordinary-bow",
              id_nb: "ordinary_bow",
              name: "Ordinary Fletched Bow",
              model: 471,
              level: 40,
              slot: 13,
              baseEnhancement: {
                enhancementType: eCraftingSkill.Fletching,
                enhancedBy: "Fletcher",
              },
              spellcraftEnhancementPreview: materialPreview(
                eCraftingSkill.SpellCrafting,
              ),
              alchemyEnhancementPreview: materialPreview(
                eCraftingSkill.Alchemy,
              ),
            },
          ],
        },
      ],
    });

    renderEnhance();

    fireEvent.click(
      await screen.findByRole("button", {
        name: /Ordinary Fletched Bow/i,
      }),
    );

    expect(
      screen.getByRole("button", { name: /Spellcraft enhancement/i }),
    ).toBeInTheDocument();
    expect(
      screen.getByRole("button", { name: /Alchemy enhancement/i }),
    ).toBeInTheDocument();
    expect(
      screen.queryByRole("button", { name: /Fletching enhancement/i }),
    ).not.toBeInTheDocument();
    expect(screen.queryByText(/DF ·/i)).not.toBeInTheDocument();
  });

  it("does not keep a fully enhanced item in the target list", async () => {
    mockedHttpGet.mockResolvedValue({
      success: true,
      pendingRequests: [],
      players: [
        {
          name: "Archer",
          items: [
            {
              objectId: "complete-bow",
              id_nb: "complete_bow",
              name: "Fully Enhanced Bow",
              baseEnhancement: {
                enhancementType: eCraftingSkill.Fletching,
                enhancedBy: "Fletcher",
              },
              spellcraftEnhancement: {
                enhancementType: eCraftingSkill.SpellCrafting,
                enhancedBy: "Spellcrafter",
              },
            },
          ],
        },
      ],
    });

    renderEnhance();

    expect(
      await screen.findByText(
        "No nearby targets have items ready for enhancement.",
      ),
    ).toBeInTheDocument();
    expect(screen.queryByText("Fully Enhanced Bow")).not.toBeInTheDocument();
  });
});
