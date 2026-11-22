import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import { beforeEach, expect, it, vi } from "vitest";
import type { ComponentProps, ReactNode } from "react";
import CharacterCustomiser from ".";
import {
  getPlayerBaseStatsInfo,
  updatePlayerBaseStats,
  type PlayerBaseStatsInfo,
} from "../api/player";

vi.mock("../components/BTUIWindow", () => ({
  default: ({ children }: { children: ReactNode }) => <div>{children}</div>,
}));
vi.mock("../design-system", () => ({
  BTPanel: ({ children }: { children: ReactNode }) => <div>{children}</div>,
  BTTooltip: ({ children }: { children: ReactNode }) => children,
  BTTextButton: ({ children, disabled, onClick }: ComponentProps<"button">) => (
    <button disabled={disabled} onClick={onClick}>
      {children}
    </button>
  ),
}));
vi.mock("../components/DAoCGold", () => ({ default: () => null }));
vi.mock("../components/ConfirmDialog", () => ({
  default: ({ onConfirm }: { onConfirm: () => void }) => (
    <button onClick={onConfirm}>Confirm purchase</button>
  ),
}));
vi.mock("../components/PlayerInfoProvider", () => ({
  usePlayerInfo: () => ({ playerInfo: { name: "Tester" } }),
}));
vi.mock("../api/player", async (importOriginal) => ({
  ...(await importOriginal<typeof import("../api/player")>()),
  getPlayerBaseStatsInfo: vi.fn(),
  updatePlayerBaseStats: vi.fn(),
}));

const norseman = {
  strength: 70,
  constitution: 70,
  dexterity: 50,
  quickness: 50,
  intelligence: 60,
  piety: 60,
  empathy: 60,
  charisma: 60,
};

const info = (extra: Partial<PlayerBaseStatsInfo> = {}) =>
  ({
    success: true,
    unlocked: true,
    cost: 100,
    costText: "1 silver",
    currentMoney: 10000,
    canAfford: true,
    inCapitalCity: true,
    maxSpendablePoints: 30,
    statLowerFloor: 60,
    maxLoweredPoints: 10,
    startingStats: norseman,
    baseStats: { ...norseman, strength: 80, constitution: 80, dexterity: 60 },
    ...extra,
  }) as PlayerBaseStatsInfo;

const click = (label: string, times = 1) => {
  for (let i = 0; i < times; i++) fireEvent.click(screen.getByLabelText(label));
};

beforeEach(() => {
  vi.mocked(getPlayerBaseStatsInfo).mockReset();
  vi.mocked(updatePlayerBaseStats).mockReset();
  vi.mocked(updatePlayerBaseStats).mockResolvedValue({
    success: true,
  } as never);
});

it("lowers starting stats above 60, at most 10 points, and spends what it frees", async () => {
  vi.mocked(getPlayerBaseStatsInfo).mockResolvedValue(info());
  render(<CharacterCustomiser />);
  await screen.findByText("0 Points Remaining");
  expect(screen.getByLabelText("Re-allocate 10")).toBeTruthy();

  click("Decrease Strength", 15);
  expect(screen.getByText("15 Points Remaining")).toBeTruthy();
  expect(screen.getByLabelText("Re-allocate 5")).toBeTruthy();

  // Constitution gives back its 10, then only 5 more: 10 lowered in all.
  click("Decrease Constitution", 16);
  expect(screen.getByText("30 Points Remaining")).toBeTruthy();
  expect(screen.getByLabelText("Re-allocate 0")).toBeTruthy();
  expect(
    (screen.getByLabelText("Decrease Constitution") as HTMLButtonElement)
      .disabled,
  ).toBe(true);
  // A stat at 60 cannot go lower.
  expect(
    (screen.getByLabelText("Decrease Intelligence") as HTMLButtonElement)
      .disabled,
  ).toBe(true);

  // Raising a lowered stat takes back one point.
  click("Increase Strength");
  expect(screen.getByText("29 Points Remaining")).toBeTruthy();

  click("Increase Quickness", 10);
  click("Increase Intelligence", 10);
  click("Increase Piety", 9);
  expect(screen.getByText("0 Points Remaining")).toBeTruthy();

  fireEvent.click(screen.getByText("Apply (1 silver)"));
  fireEvent.click(screen.getByText("Confirm purchase"));
  await waitFor(() => expect(updatePlayerBaseStats).toHaveBeenCalled());
  expect(updatePlayerBaseStats).toHaveBeenCalledWith({
    strength: 66,
    constitution: 65,
    dexterity: 60,
    quickness: 60,
    intelligence: 70,
    piety: 69,
    empathy: 60,
    charisma: 60,
  });
});

it("opens on a lowered distribution the character already has", async () => {
  vi.mocked(getPlayerBaseStatsInfo).mockResolvedValue(
    info({
      baseStats: {
        ...norseman,
        strength: 60,
        dexterity: 60,
        quickness: 60,
        piety: 70,
        intelligence: 70,
      },
    }),
  );
  render(<CharacterCustomiser />);
  await screen.findByText("0 Points Remaining");
  expect(screen.getAllByText("60").length).toBeGreaterThan(0);
  expect(
    (screen.getByLabelText("Decrease Strength") as HTMLButtonElement).disabled,
  ).toBe(true);
});

it("does not lower stats for a server that sends no lowering limits", async () => {
  vi.mocked(getPlayerBaseStatsInfo).mockResolvedValue(
    info({ maxLoweredPoints: undefined, statLowerFloor: undefined }),
  );
  render(<CharacterCustomiser />);
  await screen.findByText("0 Points Remaining");
  click("Decrease Strength", 12);
  expect(screen.getByText("10 Points Remaining")).toBeTruthy();
  expect(screen.queryByLabelText(/Re-allocate/)).toBeNull();
});

it("shows Re-allocate at 0 for a race with nothing over 60", async () => {
  const briton = {
    strength: 60,
    constitution: 60,
    dexterity: 60,
    quickness: 60,
    intelligence: 60,
    piety: 60,
    empathy: 60,
    charisma: 60,
  };
  vi.mocked(getPlayerBaseStatsInfo).mockResolvedValue(
    info({
      startingStats: briton,
      baseStats: { ...briton, strength: 70, piety: 70, dexterity: 70 },
    }),
  );
  render(<CharacterCustomiser />);
  await screen.findByText("0 Points Remaining");
  expect(screen.getByLabelText("Re-allocate 0")).toBeTruthy();
  expect(
    (screen.getByLabelText("Decrease Strength") as HTMLButtonElement).disabled,
  ).toBe(false);
  // Strength gives back only the 10 put in; it cannot go under 60.
  for (let i = 0; i < 11; i++)
    fireEvent.click(screen.getByLabelText("Decrease Strength"));
  expect(screen.getByText("10 Points Remaining")).toBeTruthy();
});
