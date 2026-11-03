import { ReactNode, useCallback, useEffect, useMemo, useState } from "react";
import { useQuery } from "@tanstack/react-query";
import { toast } from "react-toastify";
import { AuthStatus } from "../../hooks/usePlayerInfo";
import { getRealmName } from "../../util";
import { openWindow } from "../../websockets/handlers/OpenWindowHandler";
import { PlayerInfo } from "../api/player";
import {
  changeGuildMemberRank,
  createGuildEvent,
  deleteGuildEvent,
  getGuildWindowSnapshot,
  GuildActivityEntry,
  GuildEventInfo,
  GuildMemberSummary,
  GuildWindowSnapshot,
  inviteGuildMember,
  removeGuildMember,
  removeGuildPinnedMessage,
  respondToGuildEvent,
  updateGuildEvent,
  upsertGuildPinnedMessage,
} from "../api/guild";
import GuildEmblem from "../components/GuildEmblem";
import {
  BTEmptyState,
  BTSearchField,
  BTTabsN,
  BTTextButton,
} from "../design-system";
import DAoCCheckbox from "../components/DAoCCheckbox";
import {
  formatLastOnline,
  formatLastOnlineLong,
  formatNumber,
  getLastSeenMinutes,
  isMemberOnline,
  realmRankValue,
} from "./format";
import GuildCommands from "./commands";
import GuildRanks, { rightsOf } from "./ranks";
import GuildRecruitment from "./recruitment";
import { guildPanelClass, OnlineDot, SectionTitle, Stat } from "./ui";

interface Props {
  playerInfo?: PlayerInfo;
  authStatus: AuthStatus;
}

type GuildTab = "roster" | "info" | "ranks" | "recruitment" | "commands";
type RosterView = "player" | "guild";
type SortKey =
  | "name"
  | "level"
  | "class"
  | "realmRank"
  | "zone"
  | "rank"
  | "note"
  | "lastOnline";

// The Zone column is only there for ranks with the View right.
const PLAYER_COLUMNS_WITH_ZONE = "grid-cols-[16px_1.3fr_44px_1.1fr_78px_1.4fr]";
const PLAYER_COLUMNS = "grid-cols-[16px_1.5fr_48px_1.3fr_90px]";
const GUILD_COLUMNS = "grid-cols-[16px_1.1fr_1fr_1.7fr_96px]";

const getCurrentCharacter = (playerInfo?: PlayerInfo) => {
  const currentCharacter = playerInfo?.allCharactersInfo?.find(
    (character) => character.name === playerInfo.name,
  );
  return currentCharacter || playerInfo?.allCharactersInfo?.[0];
};

const formatRelativeTime = (dateTime: string) => {
  const date = new Date(dateTime);
  if (Number.isNaN(date.getTime())) {
    return "recently";
  }
  const minutes = Math.round((date.getTime() - Date.now()) / 60000);
  const abs = Math.abs(minutes);
  if (abs < 1) {
    return "now";
  }
  if (abs < 60) {
    return minutes > 0 ? `in ${abs}m` : `${abs}m ago`;
  }
  const hours = Math.round(abs / 60);
  if (hours < 24) {
    return minutes > 0 ? `in ${hours}h` : `${hours}h ago`;
  }
  const days = Math.round(hours / 24);
  return minutes > 0 ? `in ${days}d` : `${days}d ago`;
};

const formatEventTime = (dateTime: string) => {
  const date = new Date(dateTime);
  if (Number.isNaN(date.getTime())) {
    return dateTime;
  }
  return date.toLocaleString(undefined, {
    weekday: "short",
    hour: "2-digit",
    minute: "2-digit",
  });
};

const formatUpdatedAgo = (updatedAt: number, now: number) => {
  if (!updatedAt) {
    return "";
  }
  const seconds = Math.max(0, Math.round((now - updatedAt) / 1000));
  if (seconds < 5) {
    return "just now";
  }
  if (seconds < 60) {
    return `${seconds} s ago`;
  }
  return `${Math.round(seconds / 60)} min ago`;
};

const formatDateTimeLocal = (date: Date) => {
  const pad = (value: number) => value.toString().padStart(2, "0");
  return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}T${pad(date.getHours())}:${pad(date.getMinutes())}`;
};

const ACTIVITY_LABEL: Record<GuildActivityEntry["type"], string> = {
  "level-up": "Level up",
  "realm-rank": "Realm rank",
  "new-member": "Roster",
  event: "Event",
  achievement: "Achievement",
};

const ACTIVITY_COLOR: Record<GuildActivityEntry["type"], string> = {
  "level-up": "bg-[#93c5fd]",
  "realm-rank": "bg-[#f1d08a]",
  "new-member": "bg-green-400",
  event: "bg-[#d9b770]",
  achievement: "bg-[#f1d08a]",
};

const RANK_TEXT = [
  "text-[#f1d08a]",
  "text-[#d9b770]",
  "text-[#cfc6ba]",
  "text-[#b8b2aa]",
];

const rankTone = (level?: number) =>
  RANK_TEXT[Math.min(level ?? 3, RANK_TEXT.length - 1)] || "text-neutral-400";

const errorText = (error: unknown, fallback: string) =>
  error instanceof Error ? error.message : fallback;

function GuildWindow({ playerInfo, authStatus }: Props) {
  const currentCharacter = getCurrentCharacter(playerInfo);
  const [tab, setTab] = useState<GuildTab>("roster");
  const [rosterView, setRosterView] = useState<RosterView>("player");
  const [search, setSearch] = useState("");
  const [showOffline, setShowOffline] = useState(true);
  const [sortKey, setSortKey] = useState<SortKey>("rank");
  const [sortDir, setSortDir] = useState<1 | -1>(1);
  const [selectedMemberId, setSelectedMemberId] = useState("");
  const [pendingApplicants, setPendingApplicants] = useState(0);
  const [showInvite, setShowInvite] = useState(false);
  const [inviteDraft, setInviteDraft] = useState("");
  const [showEventForm, setShowEventForm] = useState(false);
  const [eventDraft, setEventDraft] = useState({
    title: "",
    startsAt: "",
    description: "",
  });
  const [pinDraft, setPinDraft] = useState("");
  const [confirmKickId, setConfirmKickId] = useState("");
  const [editingEventId, setEditingEventId] = useState("");
  const [deletingEventId, setDeletingEventId] = useState("");
  const [eventEdit, setEventEdit] = useState({
    title: "",
    startsAt: "",
    description: "",
  });
  const [now, setNow] = useState(() => Date.now());

  // Keeps the "updated N s ago" label on the refresh button current.
  useEffect(() => {
    const timer = window.setInterval(() => setNow(Date.now()), 5000);
    return () => window.clearInterval(timer);
  }, []);

  const guildQuery = useQuery({
    queryKey: ["guild-window"],
    queryFn: getGuildWindowSnapshot,
    refetchInterval: 30000,
    retry: false,
    staleTime: 15000,
    enabled: authStatus === AuthStatus.Valid,
  });

  const snapshot: GuildWindowSnapshot | undefined =
    guildQuery.data?.success || guildQuery.data?.guild
      ? guildQuery.data
      : undefined;
  const guild = snapshot?.guild;
  const members = useMemo(() => snapshot?.members ?? [], [snapshot?.members]);
  const ranks = useMemo(
    () => [...(snapshot?.ranks ?? [])].sort((a, b) => a.level - b.level),
    [snapshot?.ranks],
  );

  const viewerCharacterId =
    snapshot?.viewer?.characterId || currentCharacter?.id || "";
  const viewerName = snapshot?.viewer?.characterName || playerInfo?.name || "";
  const isLeader = Boolean(snapshot?.viewer?.isLeader);
  const canManageRanks = Boolean(snapshot?.viewer?.canManageRanks);
  const canInviteMembers = Boolean(snapshot?.viewer?.canInviteMembers);
  const canViewDetails = Boolean(snapshot?.viewer?.canViewDetails ?? isLeader);
  const canRemoveMembers = Boolean(snapshot?.viewer?.canRemoveMembers);
  const canEditRanks = Boolean(snapshot?.viewer?.canEditRanks ?? isLeader);
  const canManageEvents = Boolean(
    snapshot?.viewer?.canManageEvents ?? isLeader,
  );
  const viewerRankLevel = snapshot?.viewer?.rankLevel ?? 10;
  const playerColumns = canViewDetails
    ? PLAYER_COLUMNS_WITH_ZONE
    : PLAYER_COLUMNS;
  const viewerRankTitle =
    ranks.find((rank) => rank.level === viewerRankLevel)?.title || "";

  const rows = useMemo(() => {
    const query = search.trim().toLowerCase();
    const value = (member: GuildMemberSummary): string | number => {
      switch (sortKey) {
        case "name":
          return member.name.toLowerCase();
        case "level":
          return member.level;
        case "class":
          return member.className.toLowerCase();
        case "realmRank":
          return realmRankValue(member.realmRank);
        case "zone":
          return (member.zone || "").toLowerCase();
        case "rank":
          return member.rankLevel ?? 99;
        case "note":
          // Blank notes sort after every written one.
          return member.note ? member.note.toLowerCase() : "\uffff";
        default:
          return getLastSeenMinutes(member) ?? Number.MAX_SAFE_INTEGER;
      }
    };
    return members
      .filter(
        (member) =>
          (showOffline || isMemberOnline(member)) &&
          (!query ||
            [
              member.name,
              member.className,
              member.zone || "",
              member.note || "",
            ]
              .join(" ")
              .toLowerCase()
              .includes(query)),
      )
      .sort((a, b) => {
        const av = value(a);
        const bv = value(b);
        const compare =
          typeof av === "string"
            ? av.localeCompare(bv as string)
            : av - (bv as number);
        if (compare !== 0) {
          return compare * sortDir;
        }
        return (
          Number(isMemberOnline(b)) - Number(isMemberOnline(a)) ||
          a.name.localeCompare(b.name)
        );
      });
  }, [members, search, showOffline, sortDir, sortKey]);

  const selectedMember =
    members.find((member) => member.id === selectedMemberId) ||
    rows[0] ||
    members[0];

  const sortBy = (key: SortKey) => {
    if (key === sortKey) {
      setSortDir((dir) => (dir === 1 ? -1 : 1));
      return;
    }
    setSortKey(key);
    setSortDir(key === "level" || key === "realmRank" ? -1 : 1);
  };

  const assignableRanks = useMemo(() => {
    if (
      !selectedMember ||
      !canManageRanks ||
      selectedMember.id === viewerCharacterId ||
      selectedMember.rankLevel === 0
    ) {
      return [];
    }
    return ranks.filter((rank) => isLeader || rank.level >= viewerRankLevel);
  }, [
    canManageRanks,
    isLeader,
    ranks,
    selectedMember,
    viewerCharacterId,
    viewerRankLevel,
  ]);
  const memberRankLevel = selectedMember?.rankLevel ?? 99;
  const promoteTarget = [...assignableRanks]
    .reverse()
    .find((rank) => rank.level < memberRankLevel && rank.level > 0);
  const demoteTarget = assignableRanks.find(
    (rank) => rank.level > memberRankLevel,
  );

  const sortedEvents = useMemo(
    () =>
      [...(snapshot?.events ?? [])]
        .filter((event) => {
          const startsAt = new Date(event.startsAt).getTime();
          return (
            Number.isNaN(startsAt) || startsAt + 2 * 60 * 60 * 1000 > Date.now()
          );
        })
        .sort(
          (a, b) =>
            new Date(a.startsAt).getTime() - new Date(b.startsAt).getTime(),
        ),
    [snapshot?.events],
  );
  const myPin = snapshot?.pinnedMessages.find(
    (pin) => pin.characterId === viewerCharacterId,
  );
  const onlineCount =
    guild?.onlineCount ?? members.filter(isMemberOnline).length;
  const pendingBadge = pendingApplicants > 0 && (isLeader || canInviteMembers);

  const run = useCallback(
    async (action: () => Promise<any>, success: string, fallback: string) => {
      try {
        const response = await action();
        if (response && response.success === false) {
          throw new Error(response.error || fallback);
        }
        toast.success(success);
        await guildQuery.refetch();
        return true;
      } catch (error) {
        toast.error(errorText(error, fallback));
        return false;
      }
    },
    [guildQuery],
  );

  const changeRank = (rankLevel: number) => {
    if (!selectedMember) {
      return;
    }
    void run(
      () => changeGuildMemberRank(selectedMember.id, rankLevel),
      `Updated ${selectedMember.name}'s guild rank.`,
      "Could not change guild rank.",
    );
  };

  const viewerRights = rightsOf(
    ranks.find((rank) => rank.level === viewerRankLevel),
  );
  const canKickSelected = Boolean(
    selectedMember &&
      canRemoveMembers &&
      selectedMember.id !== viewerCharacterId &&
      selectedMember.rankLevel !== 0 &&
      (isLeader || (selectedMember.rankLevel ?? 0) > viewerRankLevel),
  );

  const kickSelected = async () => {
    if (!selectedMember) {
      return;
    }
    const name = selectedMember.name;
    const ok = await run(
      () => removeGuildMember(selectedMember.id),
      `${name} was removed from the guild.`,
      `Could not remove ${name}.`,
    );
    setConfirmKickId("");
    if (ok) {
      setSelectedMemberId("");
    }
  };

  const startEventEdit = (event: GuildEventInfo) => {
    const startsAt = new Date(event.startsAt);
    setDeletingEventId("");
    setEditingEventId(event.id);
    setEventEdit({
      title: event.title,
      startsAt: Number.isNaN(startsAt.getTime())
        ? ""
        : formatDateTimeLocal(startsAt),
      description: event.description || "",
    });
  };

  const saveEventEdit = async (eventId: string) => {
    if (!eventEdit.title.trim() || !eventEdit.startsAt) {
      toast.error("Event title and time are required.");
      return;
    }
    const ok = await run(
      () =>
        updateGuildEvent({
          eventId,
          title: eventEdit.title.trim(),
          startsAt: new Date(eventEdit.startsAt).toISOString(),
          description: eventEdit.description.trim(),
        }),
      "Event updated.",
      "Could not update the event.",
    );
    if (ok) {
      setEditingEventId("");
    }
  };

  const deleteEvent = async (event: GuildEventInfo) => {
    await run(
      () => deleteGuildEvent(event.id),
      `${event.title} deleted.`,
      "Could not delete the event.",
    );
    setDeletingEventId("");
  };

  const submitInvite = async () => {
    const playerName = inviteDraft.trim();
    if (!playerName) {
      toast.error("Enter a player name to invite.");
      return;
    }
    try {
      const response: any = await inviteGuildMember(playerName);
      if (!response?.success) {
        throw new Error(response?.error || "Invite failed");
      }
      setInviteDraft("");
      setShowInvite(false);
      toast.success(
        `Guild invite sent to ${response.playerName || playerName}.`,
      );
    } catch (error) {
      toast.error(errorText(error, "Could not send guild invite."));
    }
  };

  const submitEvent = async () => {
    if (!eventDraft.title.trim() || !eventDraft.startsAt) {
      toast.error("Event title and time are required.");
      return;
    }
    const ok = await run(
      () =>
        createGuildEvent({
          title: eventDraft.title.trim(),
          startsAt: new Date(eventDraft.startsAt).toISOString(),
          description: eventDraft.description.trim(),
        }),
      "Guild event added.",
      "Could not publish event.",
    );
    if (ok) {
      setEventDraft({ title: "", startsAt: "", description: "" });
      setShowEventForm(false);
    }
  };

  const setEventStartsIn = (minutes: number) => {
    const date = new Date(Date.now() + minutes * 60000);
    date.setSeconds(0, 0);
    setEventDraft((current) => ({
      ...current,
      startsAt: formatDateTimeLocal(date),
    }));
  };

  const submitPin = async () => {
    const message = pinDraft.trim();
    if (!message) {
      toast.error("Write a message before pinning.");
      return;
    }
    const ok = await run(
      () => upsertGuildPinnedMessage(message),
      "Pinned message updated.",
      "Could not update pin.",
    );
    if (ok) {
      setPinDraft("");
    }
  };

  if (!guild) {
    const message =
      authStatus !== AuthStatus.Valid
        ? "Log in to view your guild."
        : guildQuery.isLoading
          ? "Loading guild data..."
          : guildQuery.data?.error || "You are not in a guild.";
    return (
      <div className="flex h-full w-full flex-col items-center justify-center gap-4">
        <BTEmptyState>{message}</BTEmptyState>
        <BTTextButton
          colorScheme="yellow"
          onClick={() => void openWindow({ WindowName: "GuildFinder" })}
        >
          Open Guild Finder
        </BTTextButton>
      </div>
    );
  }

  const renderRow = (member: GuildMemberSummary) => {
    const online = isMemberOnline(member);
    const selected = member.id === selectedMember?.id;
    const lastSeen = getLastSeenMinutes(member);
    const muted = online ? "text-[#cfc6ba]" : "text-neutral-500";
    return (
      <button
        key={member.id}
        type="button"
        onClick={() => setSelectedMemberId(member.id)}
        className={`grid h-[32px] w-full items-center gap-[10px] border-b border-neutral-700/35 px-[10px] text-left text-sm hover:bg-white/5 ${
          rosterView === "player" ? playerColumns : GUILD_COLUMNS
        } ${selected ? "bg-[#d9b770]/10 shadow-[inset_0_0_0_1px_rgba(217,183,112,0.55)]" : ""}`}
      >
        <OnlineDot online={online} />
        <span
          className={`ysabeauBold truncate ${online ? "text-[#f2efe8]" : "text-neutral-400"}`}
        >
          {member.name}
        </span>
        {rosterView === "player" ? (
          <>
            <span className={muted}>{member.level}</span>
            <span className={`truncate ${muted}`}>{member.className}</span>
            <span className={muted}>{member.realmRank || "-"}</span>
            {canViewDetails && (
              <span
                className={`truncate ${online ? muted : "text-neutral-600"}`}
              >
                {online ? member.zone || "-" : "Offline"}
              </span>
            )}
          </>
        ) : (
          <>
            <span
              className={`truncate ${online ? rankTone(member.rankLevel) : "text-neutral-500"}`}
            >
              {member.rankTitle || "-"}
            </span>
            <span className={`truncate ${muted}`}>{member.note || ""}</span>
            <span
              className={
                online
                  ? "text-green-400"
                  : lastSeen !== undefined && lastSeen > 20160
                    ? "text-[#d9a099]"
                    : "text-neutral-500"
              }
            >
              {formatLastOnline(lastSeen)}
            </span>
          </>
        )}
      </button>
    );
  };

  const header = (label: string, key?: SortKey) =>
    key ? (
      <button
        type="button"
        onClick={() => sortBy(key)}
        className="flex items-center gap-1 whitespace-nowrap text-left text-[13px] text-neutral-400 hover:text-white"
      >
        {label}
        {sortKey === key && (
          <span aria-hidden="true">{sortDir === 1 ? "▲" : "▼"}</span>
        )}
      </button>
    ) : (
      <span className="text-[13px] text-neutral-400">{label}</span>
    );

  return (
    <div className="flex h-full w-full flex-col gap-[10px] px-[10px] pb-[6px] pt-[10px] text-left">
      <header className="flex shrink-0 items-center gap-[14px] px-3 pt-1">
        <GuildEmblem
          emblem={guild.emblem}
          fallbackLabel={guild.name}
          className="h-[54px] w-[36px]"
        />
        <div className="flex min-w-0 flex-1 flex-col gap-[3px] text-left">
          <div className="ysabeauBold outlineText truncate text-2xl leading-[1.1] text-white">
            {guild.name}
          </div>
          <div className="flex items-center gap-[14px] text-sm text-neutral-400">
            <span>{getRealmName(guild.realm)}</span>
            <span className="flex items-center gap-[6px]">
              <OnlineDot online />
              {onlineCount} of {guild.memberCount} online
            </span>
            {guild.allianceName && <span>Alliance: {guild.allianceName}</span>}
            {guild.keepClaim && <span>Keep: {guild.keepClaim}</span>}
          </div>
        </div>
        <div className="flex items-center gap-[18px]">
          {guild.bountyPoints !== undefined && (
            <HeaderStat label="Bounty Points" tone="text-[#f1d08a]">
              {formatNumber(guild.bountyPoints)}
            </HeaderStat>
          )}
          {guild.meritPoints !== undefined && (
            <HeaderStat label="Merit Points">
              {formatNumber(guild.meritPoints)}
            </HeaderStat>
          )}
          {guild.treasury && (
            <HeaderStat label="Treasury">{guild.treasury}</HeaderStat>
          )}
        </div>
      </header>

      <div className="flex shrink-0 items-center gap-3 px-3">
        <BTTabsN
          bare
          className="craft-top-tabs"
          value={tab}
          onValueChange={(value) => setTab(value as GuildTab)}
          tabs={[
            { value: "roster", label: "Roster" },
            { value: "info", label: "Guild Info" },
            { value: "ranks", label: "Ranks" },
            {
              value: "recruitment",
              label: "Recruitment",
              badgeReview: pendingBadge,
            },
            { value: "commands", label: "Commands" },
          ]}
          trailingAction={
            <BTTextButton
              height={26}
              onClick={() => void openWindow({ WindowName: "GuildFinder" })}
            >
              Guild Finder
            </BTTextButton>
          }
        />
        {guild.motd && (
          <div className="ml-auto flex min-w-0 max-w-[430px] items-center gap-2 text-sm">
            <span className="ysabeauBold shrink-0 text-[#d9b770]">MOTD</span>
            <span className="truncate text-[#cfc6ba]">{guild.motd}</span>
          </div>
        )}
      </div>

      {tab === "roster" && (
        <div className="flex min-h-0 flex-1 gap-3 px-3">
          <section className="flex min-w-0 flex-1 flex-col gap-2">
            <div className="flex items-center gap-[10px]">
              <BTSearchField
                containerClassName="min-w-[120px] max-w-[200px] flex-1"
                placeholder="Search members"
                aria-label="Search members"
                value={search}
                onChange={(event) => setSearch(event.target.value)}
              />
              <div className="flex" role="group" aria-label="Columns">
                {(
                  [
                    ["player", "Player Status"],
                    ["guild", "Guild Status"],
                  ] as Array<[RosterView, string]>
                ).map(([view, label]) => (
                  <button
                    key={view}
                    type="button"
                    aria-pressed={rosterView === view}
                    onClick={() => setRosterView(view)}
                    className={`-ml-px h-[38px] shrink-0 whitespace-nowrap border px-[14px] text-sm first:ml-0 ${
                      rosterView === view
                        ? "relative border-[#d9b770]/60 bg-[#d9b770]/10 text-[#f1d08a]"
                        : "border-neutral-600/65 bg-black/35 text-neutral-400 hover:text-white"
                    }`}
                  >
                    {label}
                  </button>
                ))}
              </div>
              <div className="shrink-0">
                <DAoCCheckbox checked={showOffline} onToggled={setShowOffline}>
                  <div className="whitespace-nowrap">Show offline</div>
                </DAoCCheckbox>
              </div>
              <span className="ml-auto whitespace-nowrap text-[13px] text-neutral-500">
                {rows.length} of {members.length} ·{" "}
                {guildQuery.isFetching
                  ? "Refreshing..."
                  : formatUpdatedAgo(guildQuery.dataUpdatedAt, now)}
              </span>
              <BTTextButton
                height={26}
                disabled={guildQuery.isFetching}
                tooltip="Refresh the roster now"
                onClick={() => void guildQuery.refetch()}
              >
                Refresh
              </BTTextButton>
            </div>
            <div className={`${guildPanelClass} flex min-h-0 flex-1 flex-col`}>
              <div
                className={`bt-border-b grid h-[32px] shrink-0 items-center gap-[10px] px-[10px] ${
                  rosterView === "player" ? playerColumns : GUILD_COLUMNS
                }`}
              >
                <span />
                {header("Name", "name")}
                {rosterView === "player" ? (
                  <>
                    {header("Lvl", "level")}
                    {header("Class", "class")}
                    {header("Realm Rank", "realmRank")}
                    {canViewDetails && header("Zone", "zone")}
                  </>
                ) : (
                  <>
                    {header("Rank", "rank")}
                    {header("Note", "note")}
                    {header("Last Online", "lastOnline")}
                  </>
                )}
              </div>
              <div className="min-h-0 flex-1 overflow-y-auto">
                {rows.map(renderRow)}
                {rows.length === 0 && (
                  <div className="p-8 text-center text-sm text-neutral-400">
                    No members match.
                  </div>
                )}
              </div>
            </div>
          </section>

          {selectedMember && (
            <aside
              className={`${guildPanelClass} flex w-[296px] shrink-0 flex-col`}
            >
              <div className="bt-border-b flex flex-col gap-1 px-4 pb-3 pt-4 text-left">
                <div className="flex items-center gap-2">
                  <OnlineDot online={isMemberOnline(selectedMember)} />
                  <span className="ysabeauBold outlineText truncate text-xl text-white">
                    {selectedMember.name}
                  </span>
                </div>
                <div className="text-sm text-[#cfc6ba]">
                  Level {selectedMember.level} {selectedMember.className}
                </div>
                <div
                  className={`text-sm ${isMemberOnline(selectedMember) ? "text-green-400" : "text-neutral-400"}`}
                >
                  {isMemberOnline(selectedMember)
                    ? `Online${selectedMember.zone ? ` · ${selectedMember.zone}` : ""}`
                    : formatLastOnlineLong(getLastSeenMinutes(selectedMember))}
                </div>
              </div>
              <div className="flex min-h-0 flex-1 flex-col gap-[14px] overflow-y-auto px-4 py-3 text-left">
                <div className="flex flex-col gap-2">
                  <Stat
                    label="Guild Rank"
                    tone={`ysabeauBold text-[15px] ${rankTone(selectedMember.rankLevel)}`}
                  >
                    {selectedMember.rankTitle || "-"}
                  </Stat>
                  <div className="grid grid-cols-2 gap-[6px]">
                    <BTTextButton
                      fullWidth
                      height={26}
                      disabled={!demoteTarget}
                      tooltip={
                        demoteTarget && `Demote to ${demoteTarget.title}`
                      }
                      onClick={() =>
                        demoteTarget && changeRank(demoteTarget.level)
                      }
                    >
                      Demote
                    </BTTextButton>
                    <BTTextButton
                      fullWidth
                      height={26}
                      disabled={!promoteTarget}
                      tooltip={
                        promoteTarget && `Promote to ${promoteTarget.title}`
                      }
                      onClick={() =>
                        promoteTarget && changeRank(promoteTarget.level)
                      }
                    >
                      Promote
                    </BTTextButton>
                  </div>
                </div>
                <div className="grid grid-cols-2 gap-x-3 gap-y-[10px]">
                  <Stat label="Realm Rank">
                    {selectedMember.realmRank || "-"}
                  </Stat>
                  {canViewDetails && isMemberOnline(selectedMember) && (
                    <Stat label="Zone">{selectedMember.zone || "-"}</Stat>
                  )}
                </div>
                <NoteBlock title="Note" text={selectedMember.note} />
              </div>
              {canKickSelected && (
                <div className="bt-border-b flex flex-col gap-2 border-b-0 border-t border-neutral-700/55 px-4 py-3">
                  {confirmKickId === selectedMember.id ? (
                    <div className="flex flex-col gap-2 border border-[#e3a9a2]/50 bg-[#e3a9a2]/5 p-[10px]">
                      <span className="text-sm leading-[1.4] text-[#f0c4be]">
                        Remove {selectedMember.name} from the guild?
                      </span>
                      <div className="flex justify-end gap-2">
                        <BTTextButton
                          height={26}
                          onClick={() => setConfirmKickId("")}
                        >
                          Cancel
                        </BTTextButton>
                        <BTTextButton
                          height={26}
                          variant="danger"
                          onClick={() => void kickSelected()}
                        >
                          Kick
                        </BTTextButton>
                      </div>
                    </div>
                  ) : (
                    <BTTextButton
                      fullWidth
                      variant="danger"
                      onClick={() => setConfirmKickId(selectedMember.id)}
                    >
                      Kick from Guild
                    </BTTextButton>
                  )}
                </div>
              )}
            </aside>
          )}
        </div>
      )}

      {tab === "info" && (
        <div className="grid min-h-0 flex-1 grid-cols-[1.1fr_1.2fr_0.95fr] gap-3 px-3 text-left">
          <section className="flex min-h-0 flex-col gap-3">
            <div className={`${guildPanelClass} flex flex-col gap-2 p-4`}>
              <SectionTitle>Message of the Day</SectionTitle>
              <p className="m-0 text-[15px] leading-[1.45] text-[#f2efe8]">
                {guild.motd || "No message set."}
              </p>
              {guild.motdSetBy && (
                <span className="text-[13px] text-neutral-500">
                  Set by {guild.motdSetBy}
                  {guild.motdSetAt
                    ? ` · ${formatRelativeTime(guild.motdSetAt)}`
                    : ""}
                </span>
              )}
            </div>
            <div
              className={`${guildPanelClass} flex min-h-0 flex-1 flex-col gap-2 p-4`}
            >
              <SectionTitle>Guild Information</SectionTitle>
              <div className="min-h-0 flex-1 overflow-y-auto whitespace-pre-line text-sm leading-[1.55] text-[#cfc6ba]">
                {guild.info || "The guild leader has not written anything yet."}
              </div>
            </div>
            <div className={`${guildPanelClass} flex flex-col gap-2 p-4`}>
              <SectionTitle>Pinned Messages</SectionTitle>
              <div className="flex max-h-[96px] flex-col gap-1 overflow-y-auto">
                {(snapshot?.pinnedMessages ?? []).map((pin) => (
                  <div key={pin.id} className="text-sm text-neutral-100">
                    <span className="ysabeauBold text-[#d9b770]">
                      {pin.characterName}:
                    </span>{" "}
                    {pin.message}
                  </div>
                ))}
                {!snapshot?.pinnedMessages.length && (
                  <span className="text-sm text-neutral-500">
                    Nothing pinned.
                  </span>
                )}
              </div>
              <div className="flex gap-2">
                <input
                  className="bt-field min-w-0 flex-1"
                  aria-label="Pinned message"
                  maxLength={140}
                  placeholder="Pin a short message"
                  value={pinDraft}
                  onChange={(event) => setPinDraft(event.target.value)}
                />
                <BTTextButton onClick={() => void submitPin()}>
                  Pin
                </BTTextButton>
                {myPin && (
                  <BTTextButton
                    variant="danger"
                    onClick={() =>
                      void run(
                        removeGuildPinnedMessage,
                        "Pinned message removed.",
                        "Could not remove pin.",
                      )
                    }
                  >
                    Remove
                  </BTTextButton>
                )}
              </div>
            </div>
          </section>

          <section className={`${guildPanelClass} flex min-h-0 flex-col`}>
            <div className="px-4 pb-2 pt-4">
              <SectionTitle>Guild News</SectionTitle>
            </div>
            <div className="min-h-0 flex-1 overflow-y-auto px-4 pb-3">
              {(snapshot?.activity ?? []).map((entry) => (
                <div
                  key={entry.id}
                  className="flex items-start gap-[10px] border-b border-neutral-700/35 py-[9px]"
                >
                  <span
                    className={`mt-[6px] h-[7px] w-[7px] shrink-0 ${ACTIVITY_COLOR[entry.type] || "bg-neutral-400"}`}
                  />
                  <div className="flex flex-col gap-[2px]">
                    <span className="text-sm leading-[1.4] text-neutral-100">
                      {entry.actorName && (
                        <span className="ysabeauBold text-[#f2efe8]">
                          {entry.actorName}{" "}
                        </span>
                      )}
                      {entry.message}
                    </span>
                    <span className="text-[13px] text-neutral-500">
                      {ACTIVITY_LABEL[entry.type] || "Guild"} ·{" "}
                      {formatRelativeTime(entry.createdAt)}
                    </span>
                  </div>
                </div>
              ))}
              {!snapshot?.activity.length && (
                <div className="p-6 text-center text-sm text-neutral-500">
                  No recent guild news.
                </div>
              )}
            </div>
          </section>

          <section className="flex min-h-0 flex-col gap-3">
            <div
              className={`${guildPanelClass} flex min-h-0 flex-1 flex-col gap-[10px] p-4`}
            >
              <div className="flex items-center justify-between">
                <SectionTitle>Upcoming Events</SectionTitle>
                {canManageEvents && (
                  <BTTextButton
                    height={26}
                    onClick={() => setShowEventForm((open) => !open)}
                  >
                    {showEventForm ? "Cancel" : "New"}
                  </BTTextButton>
                )}
              </div>
              {showEventForm && (
                <div className="bt-border flex flex-col gap-2 bg-black/30 p-[10px]">
                  <input
                    className="bt-field"
                    aria-label="Event title"
                    placeholder="Event title"
                    value={eventDraft.title}
                    onChange={(event) =>
                      setEventDraft({
                        ...eventDraft,
                        title: event.target.value,
                      })
                    }
                  />
                  <input
                    className="bt-field"
                    aria-label="Event time"
                    type="datetime-local"
                    value={eventDraft.startsAt}
                    onChange={(event) =>
                      setEventDraft({
                        ...eventDraft,
                        startsAt: event.target.value,
                      })
                    }
                  />
                  <div className="flex gap-[6px]">
                    {[30, 60, 180].map((minutes) => (
                      <BTTextButton
                        key={minutes}
                        height={26}
                        onClick={() => setEventStartsIn(minutes)}
                      >
                        {minutes < 60 ? `${minutes}m` : `${minutes / 60}h`}
                      </BTTextButton>
                    ))}
                    <div className="flex-1" />
                    <BTTextButton
                      height={26}
                      colorScheme="yellow"
                      onClick={() => void submitEvent()}
                    >
                      Publish
                    </BTTextButton>
                  </div>
                  <textarea
                    className="bt-field resize-none"
                    aria-label="Event description"
                    placeholder="Meeting place and event details"
                    rows={3}
                    maxLength={160}
                    value={eventDraft.description}
                    onChange={(event) =>
                      setEventDraft({
                        ...eventDraft,
                        description: event.target.value,
                      })
                    }
                  />
                </div>
              )}
              <div className="flex min-h-0 flex-1 flex-col gap-2 overflow-y-auto">
                {sortedEvents.map((event: GuildEventInfo) =>
                  editingEventId === event.id ? (
                    <div
                      key={event.id}
                      className="bt-border flex flex-col gap-2 bg-black/30 p-[10px]"
                    >
                      <input
                        className="bt-field"
                        aria-label="Event title"
                        value={eventEdit.title}
                        onChange={(e) =>
                          setEventEdit({ ...eventEdit, title: e.target.value })
                        }
                      />
                      <input
                        className="bt-field"
                        aria-label="Event time"
                        type="datetime-local"
                        value={eventEdit.startsAt}
                        onChange={(e) =>
                          setEventEdit({
                            ...eventEdit,
                            startsAt: e.target.value,
                          })
                        }
                      />
                      <textarea
                        className="bt-field resize-none"
                        aria-label="Event description"
                        rows={2}
                        maxLength={160}
                        value={eventEdit.description}
                        onChange={(e) =>
                          setEventEdit({
                            ...eventEdit,
                            description: e.target.value,
                          })
                        }
                      />
                      <div className="flex justify-end gap-[6px]">
                        <BTTextButton
                          height={26}
                          onClick={() => setEditingEventId("")}
                        >
                          Cancel
                        </BTTextButton>
                        <BTTextButton
                          height={26}
                          colorScheme="yellow"
                          onClick={() => void saveEventEdit(event.id)}
                        >
                          Save
                        </BTTextButton>
                      </div>
                    </div>
                  ) : (
                    <div
                      key={event.id}
                      className="bt-border flex flex-col gap-[6px] bg-black/30 p-[10px]"
                    >
                      <div className="flex justify-between gap-2">
                        <span className="ysabeauBold text-[15px] text-[#f2efe8]">
                          {event.title}
                        </span>
                        <span className="whitespace-nowrap text-[13px] text-[#d9b770]">
                          {formatEventTime(event.startsAt)}
                        </span>
                      </div>
                      {event.description && (
                        <p className="m-0 whitespace-pre-wrap break-words text-sm text-neutral-300">
                          {event.description}
                        </p>
                      )}
                      <span className="text-[13px] text-neutral-400">
                        {event.attendingCount ?? 0} going ·{" "}
                        {event.maybeCount ?? 0} maybe
                      </span>
                      <div className="flex gap-[6px]">
                        <BTTextButton
                          height={26}
                          colorScheme={event.isAttending ? "yellow" : "default"}
                          onClick={() =>
                            void run(
                              () => respondToGuildEvent(event.id, "attending"),
                              `Marked attending for ${event.title}.`,
                              "Could not update RSVP.",
                            )
                          }
                        >
                          {event.isAttending ? "Going" : "Sign Up"}
                        </BTTextButton>
                        <BTTextButton
                          height={26}
                          onClick={() =>
                            void run(
                              () => respondToGuildEvent(event.id, "maybe"),
                              `Marked maybe for ${event.title}.`,
                              "Could not update RSVP.",
                            )
                          }
                        >
                          Maybe
                        </BTTextButton>
                        {canManageEvents && (
                          <>
                            <div className="flex-1" />
                            <BTTextButton
                              height={26}
                              onClick={() => startEventEdit(event)}
                            >
                              Edit
                            </BTTextButton>
                            <BTTextButton
                              height={26}
                              variant="danger"
                              onClick={() => setDeletingEventId(event.id)}
                            >
                              Delete
                            </BTTextButton>
                          </>
                        )}
                      </div>
                      {deletingEventId === event.id && (
                        <div className="flex items-center gap-2 border border-[#e3a9a2]/50 bg-[#e3a9a2]/5 p-2">
                          <span className="flex-1 text-sm text-[#f0c4be]">
                            Delete this event?
                          </span>
                          <BTTextButton
                            height={26}
                            onClick={() => setDeletingEventId("")}
                          >
                            Keep
                          </BTTextButton>
                          <BTTextButton
                            height={26}
                            variant="danger"
                            onClick={() => void deleteEvent(event)}
                          >
                            Delete
                          </BTTextButton>
                        </div>
                      )}
                    </div>
                  ),
                )}
                {sortedEvents.length === 0 && (
                  <span className="text-sm text-neutral-500">
                    No upcoming events.
                  </span>
                )}
              </div>
            </div>
            <div
              className={`${guildPanelClass} grid grid-cols-2 gap-x-3 gap-y-[10px] p-4`}
            >
              <div className="col-span-2">
                <SectionTitle>Guild Details</SectionTitle>
              </div>
              <Stat label="Members">{guild.memberCount}</Stat>
              <Stat label="Ranks">{ranks.length || "-"}</Stat>
              <Stat label="Keep Claim">{guild.keepClaim || "None"}</Stat>
              <Stat label="Alliance">{guild.allianceName || "None"}</Stat>
              {guild.guildHouseNumber !== undefined && (
                <Stat label="Guild House">
                  {guild.guildHouseNumber > 0
                    ? `Lot ${guild.guildHouseNumber}`
                    : "None"}
                </Stat>
              )}
              {guild.duesOn !== undefined && (
                <Stat label="Dues">
                  {guild.duesOn ? `On, ${guild.duesPercent ?? 0}%` : "Off"}
                </Stat>
              )}
            </div>
          </section>
        </div>
      )}

      {tab === "ranks" && (
        <GuildRanks
          ranks={ranks}
          members={members}
          canEdit={canEditRanks}
          onSaved={() => guildQuery.refetch()}
        />
      )}

      {tab === "commands" && (
        <GuildCommands isLeader={isLeader} rights={viewerRights} />
      )}

      {tab === "recruitment" && (
        <GuildRecruitment
          key={`${guild.id}:${viewerCharacterId}`}
          guildId={guild.id}
          guildName={guild.name}
          isLeader={isLeader}
          characterId={viewerCharacterId}
          onPendingChange={setPendingApplicants}
        />
      )}

      <footer className="flex h-[36px] shrink-0 items-center gap-[10px] px-3">
        <span className="text-sm text-neutral-400">
          Signed in as <span className="text-neutral-100">{viewerName}</span>
          {viewerRankTitle ? ` · ${viewerRankTitle}` : ""}
        </span>
        {showInvite && (
          <div className="ml-4 flex items-center gap-2">
            <input
              className="bt-field w-[190px]"
              aria-label="Player to invite"
              placeholder="Player name"
              autoFocus
              value={inviteDraft}
              onChange={(event) => setInviteDraft(event.target.value)}
              onKeyDown={(event) => {
                if (event.key === "Enter") {
                  void submitInvite();
                }
              }}
            />
            <BTTextButton onClick={() => void submitInvite()}>
              Send
            </BTTextButton>
          </div>
        )}
        <div className="flex-1" />
        {(isLeader || canInviteMembers) && (
          <BTTextButton
            colorScheme="yellow"
            onClick={() => setShowInvite((open) => !open)}
          >
            Invite Member
          </BTTextButton>
        )}
      </footer>
    </div>
  );
}

function HeaderStat({
  label,
  tone = "text-neutral-100",
  children,
}: {
  label: string;
  tone?: string;
  children: ReactNode;
}) {
  return (
    <div className="flex flex-col items-end gap-[2px]">
      <span className="text-[13px] text-neutral-400">{label}</span>
      <span className={`ysabeauBold text-base ${tone}`}>{children}</span>
    </div>
  );
}

function NoteBlock({ title, text }: { title: string; text?: string }) {
  return (
    <div className="flex flex-col gap-[5px]">
      <SectionTitle>{title}</SectionTitle>
      <div
        className={`bt-border min-h-[20px] bg-black/30 px-[9px] py-[7px] text-sm ${text ? "text-neutral-100" : "text-neutral-500"}`}
      >
        {text || `No ${title.toLowerCase()}`}
      </div>
    </div>
  );
}

export default GuildWindow;
