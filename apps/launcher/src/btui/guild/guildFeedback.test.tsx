import {
  fireEvent,
  render,
  screen,
  waitFor,
  within,
} from "@testing-library/react";
import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { beforeEach, expect, it, vi } from "vitest";
import type { ComponentProps, ReactNode } from "react";
import GuildWindow from ".";
import GuildFinderWindow from "../guildfinder";
import { AuthStatus } from "../../hooks/usePlayerInfo";
import { guildFinderQueryKey, type GuildListing } from "../api/guildFinder";
import {
  getGuildWindowSnapshot,
  removeGuildMember,
  updateGuildRank,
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
vi.mock("../api/guild", async (importOriginal) => ({
  ...(await importOriginal<typeof import("../api/guild")>()),
  getGuildWindowSnapshot: vi.fn(),
  removeGuildMember: vi.fn(),
  updateGuildRank: vi.fn(),
}));
vi.mock("../api/guildFinder", async (importOriginal) => ({
  ...(await importOriginal<typeof import("../api/guildFinder")>()),
  getGuildFinderListings: vi.fn(),
}));

const allRights = {
  GcHear: true,
  GcSpeak: true,
  Invite: true,
  Promote: true,
  Remove: true,
  View: true,
};

const snapshot = (
  viewer: GuildWindowSnapshot["viewer"] = {},
): GuildWindowSnapshot => ({
  success: true,
  guild: {
    id: "guild",
    name: "Zeta",
    realm: 1,
    memberCount: 3,
    onlineCount: 1,
    guildHouseNumber: 41,
    duesOn: true,
    duesPercent: 2,
  },
  viewer: {
    characterId: "leader",
    characterName: "Aldric",
    rankLevel: 0,
    isLeader: true,
    canViewDetails: true,
    canRemoveMembers: true,
    canEditRanks: true,
    canManageEvents: true,
    ...viewer,
  },
  members: [
    {
      id: "leader",
      name: "Aldric",
      className: "Paladin",
      level: 50,
      online: true,
      rankLevel: 0,
      rankTitle: "Guildmaster",
      note: "Dan",
      zone: "Camelot City",
      lastOnlineMinutes: 0,
    },
    {
      id: "selene",
      name: "Selene",
      className: "Sorcerer",
      level: 50,
      online: true,
      rankLevel: 1,
      rankTitle: "Officer",
      note: "Jules",
      zone: "Emain Macha",
      lastOnlineMinutes: 0,
    },
    {
      id: "brom",
      name: "Brom",
      className: "Armsman",
      level: 49,
      online: false,
      rankLevel: 3,
      rankTitle: "Member",
      note: "Dan",
      lastOnlineMinutes: 180,
    },
  ],
  ranks: [
    { level: 0, title: "Guildmaster", permissions: [], rights: allRights },
    {
      level: 1,
      title: "Officer",
      permissions: [],
      rights: { ...allRights, Remove: false },
    },
    { level: 3, title: "Member", permissions: [], rights: { GcHear: true } },
  ],
  pinnedMessages: [],
  activity: [
    {
      id: "a",
      type: "level-up",
      actorName: "Brom",
      message: "reached level 49.",
      createdAt: new Date().toISOString(),
    },
  ],
  events: [],
});

function mount(
  children: ReactNode,
  guild = snapshot(),
  listings: GuildListing[] = [],
) {
  const queryClient = new QueryClient({
    defaultOptions: { queries: { retry: false } },
  });
  queryClient.setQueryData(["guild-window"], guild);
  queryClient.setQueryData(guildFinderQueryKey, listings);
  vi.mocked(getGuildWindowSnapshot).mockResolvedValue(guild);
  return render(
    <QueryClientProvider client={queryClient}>{children}</QueryClientProvider>,
  );
}

const rosterNames = () =>
  screen
    .getAllByRole("button")
    .map((button) => button.textContent ?? "")
    .filter((text) => /^(Aldric|Selene|Brom)/.test(text))
    .map((text) => text.match(/^(Aldric|Selene|Brom)/)![1]);

beforeEach(() => {
  vi.mocked(removeGuildMember).mockResolvedValue({ success: true });
  vi.mocked(updateGuildRank).mockResolvedValue({ success: true });
});

it("sorts the Guild Status view by note so one player's characters sit together", () => {
  mount(<GuildWindow authStatus={AuthStatus.Valid} />);
  fireEvent.click(screen.getByRole("button", { name: "Guild Status" }));
  fireEvent.click(screen.getByRole("button", { name: "Note" }));
  expect(rosterNames()).toEqual(["Aldric", "Brom", "Selene"]);
});

it("shows the zone only to ranks with the View right", () => {
  const { unmount } = mount(<GuildWindow authStatus={AuthStatus.Valid} />);
  expect(screen.getByRole("button", { name: "Zone" })).toBeInTheDocument();
  unmount();
  mount(
    <GuildWindow authStatus={AuthStatus.Valid} />,
    snapshot({
      rankLevel: 3,
      isLeader: false,
      canViewDetails: false,
      canRemoveMembers: false,
      canEditRanks: false,
      canManageEvents: false,
    }),
  );
  expect(
    screen.queryByRole("button", { name: "Zone" }),
  ).not.toBeInTheDocument();
  expect(screen.queryByText("Kick from Guild")).not.toBeInTheDocument();
});

it("kicks a member only after the confirm step", async () => {
  mount(<GuildWindow authStatus={AuthStatus.Valid} />);
  fireEvent.click(screen.getByRole("button", { name: /^Brom/ }));
  fireEvent.click(screen.getByRole("button", { name: "Kick from Guild" }));
  expect(removeGuildMember).not.toHaveBeenCalled();
  expect(screen.getByText("Remove Brom from the guild?")).toBeInTheDocument();
  fireEvent.click(screen.getByRole("button", { name: "Kick" }));
  await waitFor(() => expect(removeGuildMember).toHaveBeenCalledWith("brom"));
});

it("never offers to kick the guildmaster", () => {
  mount(
    <GuildWindow authStatus={AuthStatus.Valid} />,
    snapshot({ characterId: "selene", rankLevel: 1, isLeader: false }),
  );
  fireEvent.click(screen.getByRole("button", { name: /^Aldric/ }));
  expect(screen.queryByText("Kick from Guild")).not.toBeInTheDocument();
});

it("names the character in guild news", () => {
  mount(<GuildWindow authStatus={AuthStatus.Valid} />);
  fireEvent.click(screen.getByRole("button", { name: "Guild Info" }));
  const entry = screen.getByText("reached level 49.", { exact: false });
  expect(entry.textContent).toBe("Brom reached level 49.");
  expect(screen.getByText("Lot 41")).toBeInTheDocument();
  expect(screen.getByText("On, 2%")).toBeInTheDocument();
});

it("saves a rank's rights from the rank editor", async () => {
  mount(<GuildWindow authStatus={AuthStatus.Valid} />);
  fireEvent.click(screen.getByRole("button", { name: "Ranks" }));
  fireEvent.click(screen.getByRole("switch", { name: "Remove members" }));
  fireEvent.click(screen.getByRole("button", { name: "Save Changes" }));
  await waitFor(() =>
    expect(updateGuildRank).toHaveBeenCalledWith(
      1,
      "Officer",
      expect.objectContaining({ Remove: true, Invite: true }),
    ),
  );
});

it("keeps the Guildmaster rank locked", () => {
  mount(<GuildWindow authStatus={AuthStatus.Valid} />);
  fireEvent.click(screen.getByRole("button", { name: "Ranks" }));
  fireEvent.click(screen.getByRole("button", { name: /^0Guildmaster/ }));
  expect(screen.getByRole("switch", { name: "Remove members" })).toBeDisabled();
});

it("lists only the commands a plain member can use by default", () => {
  mount(
    <GuildWindow authStatus={AuthStatus.Valid} />,
    snapshot({ rankLevel: 3, isLeader: false }),
  );
  fireEvent.click(screen.getByRole("button", { name: "Commands" }));
  expect(screen.getByText("/gc who")).toBeInTheDocument();
  expect(screen.queryByText("/gc remove <player>")).not.toBeInTheDocument();
});

const listing = (id: string, realm: number): GuildListing => ({
  id,
  name: id,
  leaderName: "Leader",
  realm,
  memberCount: 10,
  access: "Open",
  bio: `${id} pitch`,
  tags: [],
});

it("shows only the player's own realm in the finder until asked", () => {
  const listings = [listing("Albion Guild", 1), listing("Midgard Guild", 2)];
  mount(
    <GuildFinderWindow
      authStatus={AuthStatus.Valid}
      playerInfo={
        { name: "Fiona", realm: 1, level: 45, className: "Cleric" } as never
      }
    />,
    snapshot(),
    listings,
  );
  const list = () =>
    screen.getByText(/guild recruiting|guilds recruiting/).closest("section")!;
  expect(within(list()).getByText("Albion Guild")).toBeInTheDocument();
  expect(within(list()).queryByText("Midgard Guild")).not.toBeInTheDocument();
  expect(screen.getByText("1 in other realms hidden")).toBeInTheDocument();
  fireEvent.click(screen.getByRole("button", { name: "All realms" }));
  expect(within(list()).getByText("Midgard Guild")).toBeInTheDocument();
});
