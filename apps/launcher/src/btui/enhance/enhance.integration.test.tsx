import {
  act,
  fireEvent,
  render,
  screen,
  waitFor,
  within,
} from "@testing-library/react";
import { beforeEach, describe, expect, it, vi } from "vitest";

import { httpGet, httpPost } from "../../http/http";
import { getBTRealtimeEventName } from "../../services/cefRealtimeBridge";
import { eCraftingSkill } from "../../util";
import { MessageType } from "../../websockets/MessageType";
import Enhance from "./index";
import type { InventoryItem } from "../auctionhouse";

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

const equipped = vi.hoisted(() => ({ gear: {} }));
vi.mock("../hooks/useEquippedGear", () => ({
  useEquippedGear: () => ({ gear: equipped.gear, refetchGear: vi.fn() }),
}));

const mockedHttpGet = vi.mocked(httpGet);
const mockedHttpPost = vi.mocked(httpPost);

const materials = (barsNeeded: number, barsCount = 8) => ({
  barsNeeded,
  barsCount,
  name: "arcanium bars",
  levelIncrease: 3,
  qualityIncrease: 3,
});

const falchion = {
  objectId: "falchion",
  name: "Bloodied Falchion",
  model: 1,
  level: 42,
  quality: 94,
  slot: 10,
  baseEnhancementPreview: {
    skill: eCraftingSkill.WeaponCrafting,
    resultText: "+3 levels · +3% quality",
    preview: materials(0),
  },
  spellcraftEnhancementPreview: {
    skill: eCraftingSkill.SpellCrafting,
    error:
      "Only a crafter whose main craft is Spellcrafting can add this enhancement.",
  },
  alchemyEnhancementPreview: {
    skill: eCraftingSkill.Alchemy,
    error:
      "Only a crafter whose main craft is Alchemy can add this enhancement.",
  },
  awakening: { step: 0, steps: 3, points: 0, pointsNeeded: 120 },
};

const gauntlets = {
  objectId: "gauntlets",
  name: "Ironbound Gauntlets",
  model: 2,
  level: 36,
  quality: 99,
  slot: 22,
  baseEnhancement: {
    enhancementType: eCraftingSkill.ArmorCrafting,
    enhancedBy: "Archer",
  },
  spellcraftEnhancement: {
    enhancementType: eCraftingSkill.SpellCrafting,
    enhancedBy: "Oskar",
    result: "Traveler's Speed",
  },
  awakening: { step: 3, steps: 3, points: 90, pointsNeeded: 90 },
};

const playersResponse = (extra: object = {}) => ({
  success: true,
  primaryCraftSkill: eCraftingSkill.WeaponCrafting,
  pendingRequests: [],
  outgoingRequests: [],
  players: [
    { name: "Archer", items: [falchion, gauntlets] },
    {
      name: "Brynn",
      items: [
        { ...falchion, objectId: "brynn-axe", name: "Rimefang Hand Axe" },
      ],
    },
  ],
  ...extra,
});

const enhanceView = (inventoryItems: InventoryItem[] = [], active = true) => (
  <Enhance
    active={active}
    chosenCraftSkill={eCraftingSkill.WeaponCrafting}
    inventoryItems={inventoryItems}
    playerInfo={
      {
        name: "Archer",
        level: 50,
        craftSkillValue: eCraftingSkill.WeaponCrafting,
      } as never
    }
    refetchInventory={vi.fn()}
    updatePlayerInfo={vi.fn()}
    setChosenCraftSkill={vi.fn()}
  />
);

const renderEnhance = () => render(enhanceView());

const slotRow = (name: RegExp) => screen.getByRole("region", { name });

describe("Enhance window", () => {
  beforeEach(() => {
    mockedHttpGet.mockReset();
    mockedHttpPost.mockReset();
    mockedHttpGet.mockResolvedValue(playersResponse());
    mockedHttpPost.mockResolvedValue({ success: true });
  });

  it("reloads gear after inventory changes without reopening the window", async () => {
    const view = renderEnhance();
    await screen.findByRole("region", { name: /^Weaponcrafting:/ });
    const response = playersResponse();
    response.players[0].items.push({
      ...falchion,
      objectId: "new-item",
      name: "New Sword",
    });
    mockedHttpGet.mockResolvedValue(response);
    view.rerender(enhanceView([{ objectId: "new-item" } as InventoryItem]));
    expect(
      await screen.findByRole("button", { name: /New Sword/ }),
    ).toBeVisible();
    expect(mockedHttpGet).toHaveBeenCalledTimes(2);
  });

  it("loads the latest gear when an inactive Enhance tab is selected", async () => {
    const view = render(enhanceView([], false));
    await act(async () => {
      await new Promise((resolve) => setTimeout(resolve, 200));
    });
    expect(mockedHttpGet).not.toHaveBeenCalled();
    view.rerender(enhanceView([], true));
    await screen.findByRole("region", { name: /^Weaponcrafting:/ });
    expect(mockedHttpGet).toHaveBeenCalledTimes(1);
  });

  it("does not overwrite newer gear with a slower earlier response", async () => {
    const resolvers: ((
      response: ReturnType<typeof playersResponse>,
    ) => void)[] = [];
    mockedHttpGet.mockImplementation(
      () => new Promise((resolve) => resolvers.push(resolve)),
    );
    const view = renderEnhance();
    await waitFor(() => expect(resolvers).toHaveLength(1));
    view.rerender(enhanceView([{ objectId: "new-item" } as InventoryItem]));
    await waitFor(() => expect(resolvers).toHaveLength(2));
    const latest = playersResponse();
    latest.players[0].items[0].name = "Updated Sword";
    await act(async () => resolvers[1](latest));
    await screen.findByRole("button", { name: /Updated Sword/ });
    await act(async () => resolvers[0](playersResponse()));
    expect(screen.getByRole("button", { name: /Updated Sword/ })).toBeVisible();
    expect(
      screen.queryByRole("button", { name: /Bloodied Falchion/ }),
    ).not.toBeInTheDocument();
  });

  it("manually reloads nearby gear while preserving the selected player and item", async () => {
    renderEnhance();
    fireEvent.click(await screen.findByRole("radio", { name: /Brynn/ }));
    await screen.findByText("Rimefang Hand Axe", { selector: "div.truncate" });

    let finishRefresh!: (response: ReturnType<typeof playersResponse>) => void;
    mockedHttpGet.mockImplementationOnce(
      () =>
        new Promise((resolve) => {
          finishRefresh = resolve;
        }),
    );
    fireEvent.click(screen.getByRole("button", { name: "Refresh" }));
    expect(screen.getByRole("button", { name: "Refreshing…" })).toBeDisabled();

    const response = playersResponse();
    response.players[1].items[0].quality = 96;
    response.players.push({ name: "Kara", items: [falchion] });
    await act(async () => finishRefresh(response));

    expect(
      screen.getByRole("button", { name: "Whose gear" }),
    ).toHaveTextContent("Brynn");
    expect(
      screen.getByText("Rimefang Hand Axe", { selector: "div.truncate" }),
    ).toBeInTheDocument();
    expect(screen.getByText(/Quality 96% → 99%/)).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Refresh" })).toBeEnabled();
  });

  it("allows a manual retry after a failed reload", async () => {
    renderEnhance();
    await screen.findByRole("region", { name: /^Weaponcrafting:/ });
    mockedHttpGet.mockRejectedValueOnce(new Error("Network unavailable"));
    fireEvent.click(screen.getByRole("button", { name: "Refresh" }));
    await screen.findByText(
      "Could not load your gear. Please try Refresh again.",
    );
    await waitFor(() =>
      expect(screen.getByRole("button", { name: "Refresh" })).toBeEnabled(),
    );
    fireEvent.click(screen.getByRole("button", { name: "Refresh" }));
    await screen.findByRole("region", { name: /^Weaponcrafting:/ });
  });

  it("shows your craft's enhancement and who can add the others", async () => {
    renderEnhance();

    const base = await screen.findByRole("region", {
      name: /^Weaponcrafting:/,
    });
    expect(
      within(base).getByText("+3 levels · +3% quality"),
    ).toBeInTheDocument();
    expect(
      within(base).getByText("Level 42 → 45 · Quality 94% → 97%"),
    ).toBeInTheDocument();
    expect(
      within(base).getByRole("button", { name: "Enhance" }),
    ).toBeInTheDocument();

    const spellcraft = slotRow(/^Spellcrafting:/);
    expect(
      within(spellcraft).getByText(
        "A crafter who specializes in Spellcrafting can add this.",
      ),
    ).toBeInTheDocument();
    expect(within(spellcraft).queryByRole("button")).not.toBeInTheDocument();
    expect(
      within(slotRow(/^Alchemy:/)).getByText(
        "A crafter who specializes in Alchemy can add this.",
      ),
    ).toBeInTheDocument();
  });

  it("lets an Alchemist add Alchemy on top of a base craft enhancement", async () => {
    mockedHttpGet.mockResolvedValue(
      playersResponse({
        primaryCraftSkill: eCraftingSkill.Alchemy,
        players: [
          {
            name: "Archer",
            items: [
              {
                ...falchion,
                baseEnhancementPreview: undefined,
                baseEnhancement: {
                  enhancementType: eCraftingSkill.WeaponCrafting,
                  enhancedBy: "Kara",
                },
                alchemyEnhancementPreview: {
                  skill: eCraftingSkill.Alchemy,
                  resultText: "Cold Blast proc · 60",
                  preview: materials(0),
                },
                awakening: { step: 2, steps: 3, points: 80, pointsNeeded: 120 },
              },
            ],
          },
        ],
      }),
    );
    renderEnhance();

    const alchemy = await screen.findByRole("region", { name: /^Alchemy:/ });
    expect(
      within(alchemy).getByText("Cold Blast proc · 60"),
    ).toBeInTheDocument();
    fireEvent.click(within(alchemy).getByRole("button", { name: "Enhance" }));

    expect(mockedHttpPost).toHaveBeenCalledWith("enhance/complete", {
      player: "Archer",
      itemId: "falchion",
      craftSkillValue: eCraftingSkill.Alchemy,
    });
  });

  it("enhances your own item with your main craft", async () => {
    renderEnhance();

    fireEvent.click(await screen.findByRole("button", { name: "Enhance" }));

    expect(mockedHttpPost).toHaveBeenCalledWith("enhance/complete", {
      player: "Archer",
      itemId: "falchion",
      craftSkillValue: eCraftingSkill.WeaponCrafting,
    });
  });

  it("asks another player before enhancing their item", async () => {
    mockedHttpPost.mockResolvedValue({
      success: true,
      pendingApproval: true,
      message: "Brynn must approve this enhancement in /enhance.",
    });
    renderEnhance();

    fireEvent.click(await screen.findByRole("radio", { name: /Brynn/ }));
    fireEvent.click(
      within(slotRow(/^Weaponcrafting:/)).getByRole("button", {
        name: "Ask Brynn",
      }),
    );

    expect(
      await screen.findByText(
        "Brynn must approve this enhancement in /enhance.",
      ),
    ).toBeInTheDocument();
  });

  it("shows a fully enhanced item with all stages complete", async () => {
    renderEnhance();

    fireEvent.click(
      await screen.findByRole("button", { name: /Ironbound Gauntlets/ }),
    );

    expect(
      within(slotRow(/^Armorcrafting:/)).getByText("by Archer"),
    ).toBeInTheDocument();
    expect(
      within(slotRow(/^Spellcrafting:/)).getByText("by Oskar"),
    ).toBeInTheDocument();
    expect(
      screen.getByRole("img", { name: "3 of 3 stages complete" }),
    ).toBeInTheDocument();
  });

  it("prompts the owner when a pushed request arrives, and accepts it", async () => {
    renderEnhance();
    await screen.findByRole("region", { name: /^Weaponcrafting:/ });

    act(() => {
      window.dispatchEvent(
        new CustomEvent(
          getBTRealtimeEventName(MessageType.EnhanceRequestUpdate),
          {
            detail: {
              Type: MessageType.EnhanceRequestUpdate,
              Data: {
                pendingRequests: [
                  {
                    requestId: "req-1",
                    enhancerName: "Kara",
                    itemId: "falchion",
                    itemName: "Bloodied Falchion",
                    itemSlot: 10,
                    craftSkillValue: eCraftingSkill.WeaponCrafting,
                    secondsRemaining: 30,
                    resultText: "+3 levels · +3% quality",
                  },
                ],
                outgoingRequests: [],
              },
            },
          },
        ),
      );
    });

    const prompt = await screen.findByRole("alertdialog", {
      name: "Enhancement request from Kara",
    });
    expect(
      within(prompt).getByText(/\+3 levels · \+3% quality/),
    ).toBeInTheDocument();

    fireEvent.click(within(prompt).getByRole("button", { name: "Accept" }));

    expect(mockedHttpPost).toHaveBeenCalledWith("enhance/request/accept", {
      requestId: "req-1",
    });
  });
});
