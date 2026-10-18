import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { beforeEach, expect, it, vi } from "vitest";
import type { ComponentProps, ReactNode } from "react";
import TimeTrialsWindow from ".";
import { AuthStatus } from "../../hooks/usePlayerInfo";
import {
  getTimeTrialLeaderboard,
  getTimeTrialWindow,
  returnToTimeTrial,
  startTimeTrial,
  type TimeTrialSummary,
  type TimeTrialWindowSnapshot,
} from "../api/timeTrials";
import { formatClosesIn, formatSeconds, getMedal } from "./format";

vi.mock("../design-system", () => ({
  BTTooltip: ({ children }: { children: ReactNode }) => <>{children}</>,
  BTTextButton: ({ children, disabled, onClick }: ComponentProps<"button">) => (
    <button disabled={disabled} onClick={onClick}>
      {children}
    </button>
  ),
  BTEmptyState: ({ children }: { children: ReactNode }) => (
    <div>{children}</div>
  ),
  BTTabsN: ({
    tabs,
    onValueChange,
  }: {
    tabs: { value: string; label: string }[];
    onValueChange: (value: string) => void;
  }) => (
    <div>
      {tabs.map((tab) => (
        <button key={tab.value} onClick={() => onValueChange(tab.value)}>
          {tab.label}
        </button>
      ))}
    </div>
  ),
}));

vi.mock("../api/timeTrials", async (importOriginal) => ({
  ...(await importOriginal<typeof import("../api/timeTrials")>()),
  getTimeTrialWindow: vi.fn(),
  getTimeTrialLeaderboard: vi.fn(),
  startTimeTrial: vi.fn(),
  returnToTimeTrial: vi.fn(),
}));

const nisse: TimeTrialSummary = {
  definitionId: "midgard_nisses_lair_clear",
  displayName: "Clear nisse's Lair",
  startsAtUtc: null,
  endsAtUtc: null,
  objectiveType: "kill_all_mobs",
  description: "Defeat every objective monster as quickly as possible.",
  minPlayers: 1,
  maxPlayers: 5,
  minLevel: 1,
  mobLevel: 0,
  mobLevelBonus: 42,
  timeLimitSeconds: 0,
  gold: 900,
  silver: 1200,
  bronze: 1800,
  meleeCleaveRadius: 300,
  missingMobPenaltySeconds: 300,
  deathExplosionDamage: 0,
  deathExplosionRadius: 300,
  waveCount: 0,
  waveInitialMobs: 0,
  waveFinalMobs: 0,
  wavePreparationSeconds: 0,
  waveBreakSeconds: 0,
  waveLevelIncrease: 0,
  hasWaveBosses: false,
  mechanics: [
    {
      label: "Melee cleave 300",
      description: "Your melee hits also strike nearby objective monsters.",
    },
  ],
};

const snapshot = (
  overrides: Partial<TimeTrialWindowSnapshot> = {},
): TimeTrialWindowSnapshot => ({
  success: true,
  viewer: { name: "Halvard", isLeader: true, inTrial: false },
  group: [
    {
      name: "Halvard",
      level: 50,
      className: "Warrior",
      isLeader: true,
      ready: true,
    },
    {
      name: "Sigrun",
      level: 50,
      className: "Healer",
      isLeader: false,
      ready: true,
    },
  ],
  trials: [nisse],
  ...overrides,
});

const mount = () =>
  render(
    <QueryClientProvider
      client={
        new QueryClient({ defaultOptions: { queries: { retry: false } } })
      }
    >
      <TimeTrialsWindow authStatus={AuthStatus.Valid} />
    </QueryClientProvider>,
  );

beforeEach(() => {
  vi.mocked(getTimeTrialWindow).mockReset();
  vi.mocked(startTimeTrial).mockReset();
  vi.mocked(getTimeTrialLeaderboard).mockResolvedValue({
    success: true,
    definitionId: nisse.definitionId,
    entries: [
      {
        rank: 1,
        runId: "run-1",
        leaderName: "Thyra",
        groupSize: 2,
        killedMobs: 212,
        wavesCompleted: 0,
        durationMilliseconds: 842118,
        duration: "14:02.118",
        participantNames: ["Kolbein", "Thyra"],
        forfeitedMobs: 0,
        penaltyMilliseconds: 0,
      },
    ],
  });
});

it("lets a ready leader enter the selected trial", async () => {
  vi.mocked(getTimeTrialWindow).mockResolvedValue(snapshot());
  vi.mocked(startTimeTrial).mockResolvedValue({
    success: true,
    message: "Started.",
  });
  mount();

  const enter = await screen.findByRole("button", { name: /Enter trial/ });
  expect(screen.getByText("2 of 2 ready")).toBeTruthy();
  expect(await screen.findByText("14:02.118")).toBeTruthy();
  expect(
    screen.getByRole("button", {
      name: "Melee cleave 300: Your melee hits also strike nearby objective monsters.",
    }),
  ).toBeTruthy();
  fireEvent.click(enter);
  await waitFor(() =>
    expect(startTimeTrial).toHaveBeenCalledWith(nisse.definitionId),
  );
});

it("blocks entry for non-leaders and unready members", async () => {
  vi.mocked(getTimeTrialWindow).mockResolvedValue(
    snapshot({
      viewer: { name: "Sigrun", isLeader: false, inTrial: false },
      group: [
        {
          name: "Halvard",
          level: 50,
          className: "Warrior",
          isLeader: true,
          ready: false,
          reason: "In combat",
        },
        {
          name: "Sigrun",
          level: 50,
          className: "Healer",
          isLeader: false,
          ready: true,
        },
      ],
    }),
  );
  mount();

  const enter = await screen.findByRole("button", { name: /Enter trial/ });
  expect((enter as HTMLButtonElement).disabled).toBe(true);
  expect(screen.getByText("In combat")).toBeTruthy();
  expect(
    screen.getByText("Only your group leader can take the group in."),
  ).toBeTruthy();
});

it("applies the trial's minimum level to otherwise ready members", async () => {
  vi.mocked(getTimeTrialWindow).mockResolvedValue(
    snapshot({
      trials: [{ ...nisse, minLevel: 45 }],
      group: [
        {
          name: "Halvard",
          level: 40,
          className: "Warrior",
          isLeader: true,
          ready: true,
        },
      ],
    }),
  );
  mount();

  expect(await screen.findByText("Needs level 45")).toBeTruthy();
  expect(
    (screen.getByRole("button", { name: /Enter trial/ }) as HTMLButtonElement)
      .disabled,
  ).toBe(true);
});

it("shows the leaderboard with medals", async () => {
  vi.mocked(getTimeTrialWindow).mockResolvedValue(snapshot());
  mount();

  fireEvent.click(await screen.findByRole("button", { name: "Leaderboard" }));
  expect(await screen.findByText("Thyra")).toBeTruthy();
  expect(screen.getByText("Kolbein")).toBeTruthy();
  expect(screen.getByText("Gold")).toBeTruthy();
});

it("formats medals, times and the closing countdown", () => {
  const entry = {
    durationMilliseconds: 1_000_000,
    killedMobs: 0,
    wavesCompleted: 0,
  };
  expect(getMedal(nisse, entry)).toBe("Silver");
  expect(getMedal({ ...nisse, gold: 0 }, entry)).toBe("None");
  expect(
    getMedal(
      {
        ...nisse,
        objectiveType: "wave_survival",
        gold: 10,
        silver: 7,
        bronze: 4,
      },
      { ...entry, wavesCompleted: 7 },
    ),
  ).toBe("Silver");
  expect(formatSeconds(300)).toBe("5:00");
  expect(formatSeconds(3725)).toBe("1:02:05");
  expect(
    formatClosesIn("2026-10-19T00:00:00Z", Date.parse("2026-10-14T12:30:00Z")),
  ).toBe("4d 11h");
});

it("shows when a scheduled trial closes", async () => {
  vi.mocked(getTimeTrialWindow).mockResolvedValue(
    snapshot({
      trials: [
        {
          ...nisse,
          endsAtUtc: new Date(
            Date.now() + 26 * 3600_000 + 60_000,
          ).toISOString(),
        },
      ],
    }),
  );
  mount();

  expect(await screen.findByText("Closes in 1d 2h")).toBeTruthy();
});

it("offers a linkdead participant the way back in", async () => {
  vi.mocked(getTimeTrialWindow).mockResolvedValue(
    snapshot({
      returnable: { displayName: "Clear nisse's Lair", canReturn: true },
    }),
  );
  vi.mocked(returnToTimeTrial).mockResolvedValue({
    success: true,
    message: "Returning you to your Time Trial.",
  });
  mount();

  expect(await screen.findByText(/still running/)).toBeTruthy();
  fireEvent.click(screen.getByRole("button", { name: "Return" }));
  await waitFor(() => expect(returnToTimeTrial).toHaveBeenCalled());
});

it("explains why a participant cannot return yet", async () => {
  vi.mocked(getTimeTrialWindow).mockResolvedValue(
    snapshot({
      returnable: {
        displayName: "Clear nisse's Lair",
        canReturn: false,
        reason: "You must be alive and out of combat to return.",
      },
    }),
  );
  mount();

  const back = await screen.findByRole("button", { name: "Return" });
  expect((back as HTMLButtonElement).disabled).toBe(true);
  expect(screen.getByText(/out of combat to return/)).toBeTruthy();
});

it("points a waiting group member to the Time Trials Portal", async () => {
  vi.mocked(getTimeTrialWindow).mockResolvedValue(
    snapshot({
      viewer: { name: "Halvard", isLeader: true, inTrial: true },
      returnable: {
        displayName: "Clear nisse's Lair",
        canReturn: false,
        awaitingPortal: true,
        reason: "Run into the Time Trials Portal to enter your Time Trial.",
      },
    }),
  );
  mount();

  expect(await screen.findByText(/Your Time Trial is ready/)).toBeTruthy();
  expect(screen.getByText(/Time Trials Portal/)).toBeTruthy();
  expect(screen.queryByRole("button", { name: "Return" })).toBeNull();
});
