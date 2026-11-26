import { fireEvent, render, screen } from "@testing-library/react";
import { describe, expect, it, vi } from "vitest";
import ExplorationSummary, {
  overallExploration,
  realmPalette,
} from "./ExplorationSummary";
import type { MapFogState } from "./mapFog";

const fog = (revealed: number[], rewarded = false): MapFogState => ({
  zoneId: 103,
  enabled: true,
  regions: [1, 2, 3, 4].map((id) => ({
    id,
    name: "T" + id,
    kind: "wild",
    x: 0,
    y: 0,
    rings: [],
  })),
  revealed: new Set(revealed),
  completionRewarded: rewarded,
  territories: new Map(),
  bonus: {
    experience: 31200,
    experiencePercent: 12,
    money: 3348,
    moneyText: "33 silver, 48 copper",
  },
});

const props = {
  zoneName: "Gotar",
  places: { current: 3, max: 6 },
  nameds: { current: 0, max: 4 },
  namedsHighlighted: false,
  onToggleNameds: () => {},
  hiddenQuests: 0,
  loaded: true,
};

describe("exploration summary", () => {
  it("leads with territories and their reward", () => {
    const { container } = render(
      <ExplorationSummary {...props} fog={fog([1])} />,
    );
    expect(screen.getByText("Territories")).toBeTruthy();
    expect(screen.getByText("1 / 4")).toBeTruthy();
    expect(screen.getByText("Reward for charting the zone")).toBeTruthy();
    expect(screen.getByText("XP")).toBeTruthy();
    // Territories 25%, places 50%, nameds 0%.
    expect(screen.getByText("25% explored")).toBeTruthy();
    expect(container.textContent).not.toContain("Hidden quests");
  });

  it("says the reward was received once paid", () => {
    render(<ExplorationSummary {...props} fog={fog([1, 2, 3, 4], true)} />);
    expect(screen.getByText("Completion reward received.")).toBeTruthy();
    expect(screen.queryByText("XP")).toBeNull();
  });

  it("toggles the named highlight and lists hidden quests when there are some", () => {
    const onToggleNameds = vi.fn();
    render(
      <ExplorationSummary
        {...props}
        fog={null}
        hiddenQuests={2}
        onToggleNameds={onToggleNameds}
      />,
    );
    expect(screen.queryByText("Territories")).toBeNull();
    fireEvent.click(screen.getByText("Nameds"));
    expect(onToggleNameds).toHaveBeenCalled();
    expect(screen.getByText("2 to find")).toBeTruthy();
  });

  it("averages only the lines a zone has", () => {
    expect(overallExploration(null, { current: 1, max: 2 }, null)).toBe(50);
    expect(overallExploration(fog([1, 2]), { current: 0, max: 0 }, null)).toBe(
      50,
    );
  });

  it("colours the territories card by realm", () => {
    expect(realmPalette(1).bright).toBe("rgb(205,70,70)");
    expect(realmPalette(2).bright).toBe("rgb(70,150,210)");
    expect(realmPalette(3).bright).toBe("rgb(80,175,100)");
    // No realm (shared zones without a fallback): Midgard blue.
    expect(realmPalette(0)).toBe(realmPalette(2));
    const { container } = render(
      <ExplorationSummary {...props} realm={3} fog={fog([1])} />,
    );
    expect(
      container.querySelector("[data-map-charted]")!.getAttribute("data-realm"),
    ).toBe("3");
  });
});
