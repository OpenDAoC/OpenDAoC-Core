import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { beforeEach, expect, it, vi } from "vitest";
import type { ComponentProps, ReactNode } from "react";
import GuildWindow from ".";
import GuildRecruitment from "./recruitment";
import GuildFinderWindow from "../guildfinder";
import { AuthStatus } from "../../hooks/usePlayerInfo";
import {
  getGuildFinderListings,
  guildFinderQueryKey,
  manageGuildApplication,
  registerGuildListing,
  removeGuildListing,
  type GuildListing,
} from "../api/guildFinder";
import {
  createGuildEvent,
  getGuildWindowSnapshot,
  type GuildWindowSnapshot,
} from "../api/guild";

vi.mock("../design-system", () => ({
  BTTextButton: ({ children, disabled, onClick }: ComponentProps<"button">) => (
    <button disabled={disabled} onClick={onClick}>
      {children}
    </button>
  ),
  BTEmptyState: ({ children }: { children: ReactNode }) => (
    <div>{children}</div>
  ),
  BTSearchField: ({
    containerClassName: _,
    ...props
  }: ComponentProps<"input"> & { containerClassName?: string }) => (
    <input {...props} />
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
vi.mock("../../websockets/handlers/OpenWindowHandler", () => ({
  openWindow: vi.fn(),
}));
vi.mock("../api/guildFinder", async (importOriginal) => ({
  ...(await importOriginal<typeof import("../api/guildFinder")>()),
  getGuildFinderListings: vi.fn(),
  registerGuildListing: vi.fn(),
  removeGuildListing: vi.fn(),
  manageGuildApplication: vi.fn(),
}));
vi.mock("../api/guild", async (importOriginal) => ({
  ...(await importOriginal<typeof import("../api/guild")>()),
  getGuildWindowSnapshot: vi.fn(),
  createGuildEvent: vi.fn(),
}));

const applicant = {
  id: "application",
  characterName: "Applicant",
  level: 50,
  className: "Cleric",
};
const listing = (
  id: string,
  overrides: Partial<GuildListing> = {},
): GuildListing => ({
  id,
  name: id,
  leaderName: "Leader",
  realm: 1,
  memberCount: 10,
  isOwnGuild: true,
  bio: `${id} pitch`,
  tags: ["RvR"],
  access: "Private",
  pendingApplicants: [applicant],
  ...overrides,
});
const snapshot = (
  viewer: GuildWindowSnapshot["viewer"] = {},
): GuildWindowSnapshot => ({
  success: true,
  guild: {
    id: "current-guild",
    name: "Zeta",
    realm: 1,
    memberCount: 2,
    onlineCount: 1,
  },
  viewer: { characterId: "current-character", isLeader: true, ...viewer },
  members: [],
  pinnedMessages: [],
  activity: [],
  events: [
    {
      id: "event",
      title: "Raid",
      description: "Meet at the north gate.",
      startsAt: "2099-01-01T18:00:00Z",
      createdBy: "Leader",
    },
  ],
});

function mount(
  children: ReactNode,
  listings: GuildListing[] = [listing("alt-guild"), listing("current-guild")],
  guild = snapshot(),
) {
  const queryClient = new QueryClient({
    defaultOptions: { queries: { retry: false } },
  });
  queryClient.setQueryData(guildFinderQueryKey, listings);
  queryClient.setQueryData(["guild-window"], guild);
  vi.mocked(getGuildFinderListings).mockResolvedValue(listings);
  vi.mocked(getGuildWindowSnapshot).mockResolvedValue(guild);
  return render(
    <QueryClientProvider client={queryClient}>{children}</QueryClientProvider>,
  );
}

function recruitment(
  overrides: Partial<ComponentProps<typeof GuildRecruitment>> = {},
) {
  return (
    <GuildRecruitment
      guildId="current-guild"
      guildName="Zeta"
      isLeader
      characterId="current-character"
      {...overrides}
    />
  );
}

beforeEach(() => {
  vi.mocked(registerGuildListing).mockResolvedValue({ success: true });
  vi.mocked(removeGuildListing).mockResolvedValue({ success: true });
  vi.mocked(manageGuildApplication).mockResolvedValue({ success: true });
  vi.mocked(createGuildEvent).mockResolvedValue({ success: true });
});

it("loads and unlists the current guild when an alt's listing comes first", async () => {
  mount(recruitment());
  expect(screen.getByLabelText("Pitch")).toHaveValue("current-guild pitch");
  fireEvent.click(screen.getByRole("button", { name: "Unlist" }));
  await waitFor(() =>
    expect(removeGuildListing).toHaveBeenCalledWith("current-guild"),
  );
});

it("does not substitute an alt's listing when the current guild is unlisted", () => {
  mount(recruitment(), [listing("alt-guild")]);
  expect(screen.getByLabelText("Pitch")).toHaveValue("");
  expect(
    screen.queryByRole("button", { name: "Unlist" }),
  ).not.toBeInTheDocument();
  expect(screen.queryByText("Applicant")).not.toBeInTheDocument();
});

it("submits only editable preferences that the server persists", async () => {
  mount(recruitment());
  expect(screen.queryByLabelText("Minimum Level")).not.toBeInTheDocument();
  expect(
    screen.queryByRole("group", { name: "Active hours" }),
  ).not.toBeInTheDocument();
  expect(screen.queryByText("Looking For")).not.toBeInTheDocument();
  expect(
    screen.queryByRole("button", { name: "Weekdays" }),
  ).not.toBeInTheDocument();
  fireEvent.change(screen.getByLabelText("Pitch"), {
    target: { value: "Updated pitch" },
  });
  fireEvent.click(screen.getByRole("button", { name: "Save Listing" }));
  await waitFor(() =>
    expect(registerGuildListing).toHaveBeenCalledWith(
      "Zeta",
      "current-character",
      {
        access: "Private",
        bio: "Updated pitch",
        tags: ["RvR"],
      },
    ),
  );
});

it("enforces the database pitch limit and accepts exactly 255 characters", async () => {
  mount(recruitment());
  const pitch = screen.getByLabelText("Pitch");
  expect(pitch).toHaveAttribute("maxlength", "255");
  fireEvent.change(pitch, { target: { value: "x".repeat(256) } });
  fireEvent.click(screen.getByRole("button", { name: "Save Listing" }));
  expect(registerGuildListing).not.toHaveBeenCalled();
  fireEvent.change(pitch, { target: { value: "x".repeat(255) } });
  fireEvent.click(screen.getByRole("button", { name: "Save Listing" }));
  await waitFor(() =>
    expect(registerGuildListing).toHaveBeenCalledWith(
      "Zeta",
      "current-character",
      expect.objectContaining({ bio: "x".repeat(255) }),
    ),
  );
});

it("does not treat ordinary invite permission as listing management permission", () => {
  mount(
    <GuildWindow authStatus={AuthStatus.Valid} />,
    [listing("current-guild", { isOwnGuild: false, pendingApplicants: [] })],
    snapshot({ isLeader: false, canInviteMembers: true }),
  );
  fireEvent.click(screen.getByRole("button", { name: "Recruitment" }));
  expect(screen.getByLabelText("Pitch")).toBeDisabled();
  expect(screen.getByRole("button", { name: "Save Listing" })).toBeDisabled();
  expect(screen.getByRole("button", { name: "Unlist" })).toBeDisabled();
  expect(
    screen.getByText(
      "Only the listing owner's account can review applications.",
    ),
  ).toBeInTheDocument();
  expect(screen.queryByText("All caught up")).not.toBeInTheDocument();
});

it("lets a guild leader edit without granting another account's applicant access", () => {
  mount(recruitment(), [
    listing("current-guild", { isOwnGuild: false, pendingApplicants: [] }),
  ]);
  expect(screen.getByRole("button", { name: "Save Listing" })).toBeEnabled();
  expect(screen.getByRole("button", { name: "Unlist" })).toBeDisabled();
});

it("allows the listing owner's account to review applicants on a nonleader character", async () => {
  mount(recruitment({ isLeader: false }));
  expect(screen.getByRole("button", { name: "Save Listing" })).toBeDisabled();
  expect(screen.getByRole("button", { name: "Unlist" })).toBeEnabled();
  fireEvent.click(screen.getByRole("button", { name: "Accept" }));
  await waitFor(() =>
    expect(manageGuildApplication).toHaveBeenCalledWith(
      "current-guild",
      "application",
      true,
    ),
  );
});

it("displays existing event details and submits newly authored descriptions", async () => {
  mount(<GuildWindow authStatus={AuthStatus.Valid} />);
  fireEvent.click(screen.getByRole("button", { name: "Guild Info" }));
  expect(screen.getByText("Meet at the north gate.")).toBeInTheDocument();
  fireEvent.click(screen.getByRole("button", { name: "New" }));
  fireEvent.change(screen.getByLabelText("Event title"), {
    target: { value: "Dragon raid" },
  });
  fireEvent.change(screen.getByLabelText("Event time"), {
    target: { value: "2099-01-02T18:00" },
  });
  fireEvent.change(screen.getByLabelText("Event description"), {
    target: { value: "Meet at the keep.\nBring potions." },
  });
  fireEvent.click(screen.getByRole("button", { name: "Publish" }));
  await waitFor(() =>
    expect(createGuildEvent).toHaveBeenCalledWith({
      title: "Dragon raid",
      startsAt: new Date("2099-01-02T18:00").toISOString(),
      description: "Meet at the keep.\nBring potions.",
    }),
  );
});

it("hides finder filters whose data is absent from server listings", () => {
  mount(<GuildFinderWindow authStatus={AuthStatus.Valid} />);
  expect(
    screen.queryByRole("button", { name: "Evening" }),
  ).not.toBeInTheDocument();
  expect(
    screen.queryByRole("button", { name: "Weekdays" }),
  ).not.toBeInTheDocument();
  expect(
    screen.queryByRole("button", { name: "Looking for my class" }),
  ).not.toBeInTheDocument();
  expect(
    screen.queryByRole("button", { name: "I meet the level requirement" }),
  ).not.toBeInTheDocument();
});

it("shows optional finder filters when the server supplies their fields", () => {
  mount(<GuildFinderWindow authStatus={AuthStatus.Valid} />, [
    listing("current-guild", {
      activeHoursUtc: [18],
      activeDays: ["Weekdays"],
      lookingFor: ["Any class"],
      minLevel: 10,
    }),
  ]);
  expect(screen.getByRole("button", { name: "Evening" })).toBeInTheDocument();
  expect(screen.getByRole("button", { name: "Weekdays" })).toBeInTheDocument();
  expect(
    screen.getByRole("button", { name: "Looking for my class" }),
  ).toBeInTheDocument();
  expect(
    screen.getByRole("button", { name: "I meet the level requirement" }),
  ).toBeInTheDocument();
});
