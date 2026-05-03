import { useMemo, useState } from "react";
import { useQuery } from "@tanstack/react-query";
import {
  FaCalendarDay,
  FaClock,
  FaFilter,
  FaStar,
  FaUserShield,
} from "react-icons/fa";
import { AuthStatus } from "../../hooks/usePlayerInfo";
import { getRealmName } from "../../util";
import { PlayerInfo } from "../api/player";
import {
  changeGuildMemberRank,
  createGuildEvent,
  getGuildWindowSnapshot,
  GuildActivityEntry,
  GuildEventInfo,
  GuildPinnedMessage,
  GuildWindowSnapshot,
  inviteGuildMember,
  removeGuildPinnedMessage,
  respondToGuildEvent,
  upsertGuildPinnedMessage,
} from "../api/guild";
import GuildEmblem from "../components/GuildEmblem";

interface Props {
  playerInfo?: PlayerInfo;
  authStatus: AuthStatus;
}

const minutesFromNow = (minutes: number) =>
  new Date(Date.now() + minutes * 60000).toISOString();

const previewSnapshot: GuildWindowSnapshot = {
  success: true,
  guild: {
    id: "preview-guild",
    name: "The Iron Circle",
    realm: 1,
    emblem: 98411,
    memberCount: 42,
    onlineCount: 11,
    motd: "Dragon prep at 19:45. Bring respec stones for guild raffle.",
    treasury: "12p 480g",
    keepClaim: "Benowyc Outpost",
    allianceName: "Crownwatch Accord",
  },
  viewer: {
    characterId: "char-preview-me",
    characterName: "Aldric",
    rankLevel: 0,
    isLeader: true,
    canManageRanks: true,
    canInviteMembers: true,
  },
  ranks: [
    {
      level: 0,
      title: "Guildmaster",
      permissions: ["Promote", "Remove", "Invite", "Claim", "Withdraw"],
    },
    {
      level: 1,
      title: "Officer",
      permissions: ["Promote", "Invite", "Officer Chat", "Claim"],
    },
    {
      level: 3,
      title: "Veteran",
      permissions: ["Invite", "Guild Chat"],
    },
    {
      level: 9,
      title: "Recruit",
      permissions: ["Guild Chat"],
    },
  ],
  members: [
    {
      id: "char-preview-me",
      name: "Aldric",
      className: "Paladin",
      level: 50,
      realmRank: "RR4L2",
      online: true,
      note: "Event lead",
      rankLevel: 0,
      rankTitle: "Guildmaster",
      permissions: ["Promote", "Remove", "Invite", "Claim", "Withdraw"],
      canChangeRank: false,
    },
    {
      id: "char-selene",
      name: "Selene",
      className: "Sorcerer",
      level: 50,
      realmRank: "RR5L1",
      online: true,
      note: "Mezz first, explain later",
      rankLevel: 1,
      rankTitle: "Officer",
      permissions: ["Promote", "Invite", "Officer Chat", "Claim"],
      canChangeRank: true,
    },
    {
      id: "char-brom",
      name: "Brom",
      className: "Armsman",
      level: 49,
      realmRank: "RR3L8",
      online: false,
      rankLevel: 3,
      rankTitle: "Veteran",
      permissions: ["Invite", "Guild Chat"],
      canChangeRank: true,
    },
    {
      id: "char-fiona",
      name: "Fiona",
      className: "Cleric",
      level: 45,
      realmRank: "RR2L4",
      online: true,
      rankLevel: 9,
      rankTitle: "Recruit",
      permissions: ["Guild Chat"],
      canChangeRank: true,
    },
  ],
  pinnedMessages: [
    {
      id: "pin-1",
      characterId: "char-preview-me",
      characterName: "Aldric",
      message: "Need alchemists to restock endo and power pots before raid.",
      createdAt: minutesFromNow(-35),
    },
    {
      id: "pin-2",
      characterId: "char-selene",
      characterName: "Selene",
      message: "I can port latecomers from Camelot until 20:05.",
      createdAt: minutesFromNow(-18),
    },
  ],
  activity: [
    {
      id: "activity-1",
      type: "realm-rank",
      actorName: "Selene",
      message: "earned Realm Rank 5L1 in Emain Macha.",
      createdAt: minutesFromNow(-12),
    },
    {
      id: "activity-2",
      type: "level-up",
      actorName: "Fiona",
      message: "reached level 45.",
      createdAt: minutesFromNow(-54),
    },
    {
      id: "activity-3",
      type: "new-member",
      actorName: "Cassian",
      message: "joined the guild.",
      createdAt: minutesFromNow(-170),
    },
    {
      id: "activity-4",
      type: "achievement",
      actorName: "The Iron Circle",
      message: "claimed Benowyc Outpost for the realm.",
      createdAt: minutesFromNow(-240),
    },
  ],
  events: [
    {
      id: "event-1",
      title: "Dragon Raid",
      description: "Meet at Camelot bind. Split loot after final pull.",
      startsAt: minutesFromNow(75),
      createdBy: "Aldric",
      attendingCount: 18,
      maybeCount: 3,
      isAttending: true,
    },
    {
      id: "event-2",
      title: "New 50 Template Night",
      description: "Guild crafters help fresh 50s fill jewelry and SC gaps.",
      startsAt: minutesFromNow(60 * 28),
      createdBy: "Selene",
      attendingCount: 8,
      maybeCount: 5,
    },
  ],
};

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
    month: "short",
    day: "numeric",
  });
};

const isCurrentEvent = (event: GuildEventInfo) => {
  const start = new Date(event.startsAt).getTime();
  if (Number.isNaN(start)) {
    return false;
  }
  const now = Date.now();
  return start <= now && start + 2 * 60 * 60 * 1000 > now;
};

const getActivityMark = (entry: GuildActivityEntry) => {
  switch (entry.type) {
    case "level-up":
      return "LV";
    case "realm-rank":
      return "RR";
    case "new-member":
      return "+";
    case "event":
      return "EV";
    default:
      return "*";
  }
};

const getActivityFilterLabel = (type: GuildActivityEntry["type"]) =>
  ({
    "level-up": "Level ups",
    "realm-rank": "Realm ranks",
    "new-member": "New members",
    event: "Events",
    achievement: "Achievements",
  })[type] || "Guild milestones";

const formatDateTimeLocal = (date: Date) => {
  const pad = (value: number) => value.toString().padStart(2, "0");
  return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}T${pad(date.getHours())}:${pad(date.getMinutes())}`;
};

const pinPrompts = [
  "Looking for a group tonight.",
  "Can craft or SC for guildmates.",
  "Available for keep defense.",
  "Need help with an epic step.",
];

function SectionTitle({
  title,
  detail,
  action,
  centered,
}: {
  title: string;
  detail?: string;
  action?: React.ReactNode;
  centered?: boolean;
}) {
  return (
    <div className={`guild-section-title ${centered ? "is-centered" : ""}`}>
      <div>
        <div className="guild-heading">{title}</div>
        {detail && <div className="guild-kicker">{detail}</div>}
      </div>
      {action}
    </div>
  );
}

function GuildWindow({ playerInfo, authStatus }: Props) {
  const currentCharacter = getCurrentCharacter(playerInfo);
  const [selectedMemberId, setSelectedMemberId] = useState(
    currentCharacter?.id || "",
  );
  const [pinDraft, setPinDraft] = useState("");
  const [inviteDraft, setInviteDraft] = useState("");
  const [showEventForm, setShowEventForm] = useState(false);
  const [showInviteMenu, setShowInviteMenu] = useState(false);
  const [showRankTools, setShowRankTools] = useState(false);
  const [showMemberDetails, setShowMemberDetails] = useState(false);
  const [activeGuildTab, setActiveGuildTab] = useState<"guild" | "members">(
    "guild",
  );
  const [activityFilter, setActivityFilter] = useState<
    GuildActivityEntry["type"] | "all"
  >("all");
  const [eventDraft, setEventDraft] = useState({
    title: "",
    startsAt: "",
    description: "",
  });
  const [statusMessage, setStatusMessage] = useState("");

  const guildQuery = useQuery({
    queryKey: ["guild-window"],
    queryFn: getGuildWindowSnapshot,
    refetchInterval: 30000,
    retry: false,
    staleTime: 15000,
    enabled: authStatus === AuthStatus.Valid,
  });

  const emptySnapshot: GuildWindowSnapshot = {
    success: false,
    members: [],
    ranks: [],
    pinnedMessages: [],
    activity: [],
    events: [],
    error:
      authStatus !== AuthStatus.Valid
        ? "Log in to view your guild."
        : guildQuery.isLoading
          ? "Loading guild data..."
          : guildQuery.data?.error || "No guild data available.",
  };
  const snapshot =
    guildQuery.data?.success || guildQuery.data?.guild
      ? guildQuery.data
      : emptySnapshot;
  const guildStatusLabel = guildQuery.isFetching
    ? "Refreshing Guild Data"
    : "Live Guild Data";
  const viewerCharacterId =
    snapshot.viewer?.characterId || currentCharacter?.id || "";
  const isLeader = Boolean(snapshot.viewer?.isLeader);
  const canManageRanks = Boolean(snapshot.viewer?.canManageRanks);
  const canInviteMembers = Boolean(snapshot.viewer?.canInviteMembers);
  const selectedMember =
    snapshot.members.find((member) => member.id === selectedMemberId) ||
    snapshot.members[0];
  const selectedMemberRank = (snapshot.ranks || []).find(
    (rank) => rank.level === selectedMember?.rankLevel,
  );
  const assignableRanks = useMemo(() => {
    if (
      !selectedMember ||
      !canManageRanks ||
      selectedMember.id === viewerCharacterId ||
      selectedMember.rankLevel === 0
    ) {
      return [];
    }

    return (snapshot.ranks || []).filter(
      (rank) => isLeader || rank.level >= (snapshot.viewer?.rankLevel ?? 10),
    );
  }, [
    canManageRanks,
    isLeader,
    selectedMember,
    snapshot.ranks,
    snapshot.viewer?.rankLevel,
    viewerCharacterId,
  ]);
  const myPin = snapshot.pinnedMessages.find(
    (pin) => pin.characterId === viewerCharacterId,
  );

  const sortedEvents = useMemo(
    () =>
      [...snapshot.events]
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
    [snapshot.events],
  );

  const onlineMembers = snapshot.members.filter((member) => member.online);
  const currentEvent = sortedEvents.find(isCurrentEvent);
  const nextEvent = sortedEvents[0];
  const spotlightEvent = currentEvent || nextEvent;
  const sortedMembers = useMemo(
    () =>
      [...snapshot.members].sort(
        (a, b) =>
          Number(b.online) - Number(a.online) || a.name.localeCompare(b.name),
      ),
    [snapshot.members],
  );

  const filteredActivity = useMemo(
    () =>
      activityFilter === "all"
        ? snapshot.activity
        : snapshot.activity.filter((entry) => entry.type === activityFilter),
    [activityFilter, snapshot.activity],
  );

  const handlePinSubmit = async () => {
    const message = pinDraft.trim();
    if (!message) {
      setStatusMessage("Write a message before pinning.");
      return;
    }

    try {
      const response: any = await upsertGuildPinnedMessage(message);
      if (!response?.success) {
        throw new Error(response?.error || "Pin failed");
      }
      setPinDraft("");
      setStatusMessage("Pinned message updated.");
      await guildQuery.refetch();
    } catch (error) {
      setStatusMessage(
        error instanceof Error ? error.message : "Could not update pin.",
      );
      setPinDraft("");
    }
  };

  const handleRemovePin = async () => {
    try {
      const response: any = await removeGuildPinnedMessage();
      if (!response?.success) {
        throw new Error(response?.error || "Remove failed");
      }
      setStatusMessage("Pinned message removed.");
      await guildQuery.refetch();
    } catch (error) {
      setStatusMessage(
        error instanceof Error ? error.message : "Could not remove pin.",
      );
    }
  };

  const handleCreateEvent = async () => {
    if (!eventDraft.title.trim() || !eventDraft.startsAt) {
      setStatusMessage("Event title and time are required.");
      return;
    }

    try {
      const response: any = await createGuildEvent({
        title: eventDraft.title.trim(),
        startsAt: new Date(eventDraft.startsAt).toISOString(),
        description: eventDraft.description.trim(),
      });
      if (!response?.success) {
        throw new Error(response?.error || "Event failed");
      }
      setEventDraft({ title: "", startsAt: "", description: "" });
      setShowEventForm(false);
      setStatusMessage("Guild event added.");
      await guildQuery.refetch();
    } catch (error) {
      setStatusMessage(
        error instanceof Error ? error.message : "Could not publish event.",
      );
      setShowEventForm(false);
    }
  };

  const handleEventResponse = async (event: GuildEventInfo) => {
    try {
      const response: any = await respondToGuildEvent(event.id, "attending");
      if (!response?.success) {
        throw new Error(response?.error || "RSVP failed");
      }
      setStatusMessage(`Marked attending for ${event.title}.`);
      await guildQuery.refetch();
    } catch (error) {
      setStatusMessage(
        error instanceof Error ? error.message : "Could not update RSVP.",
      );
    }
  };

  const handleEventMaybe = async (event: GuildEventInfo) => {
    try {
      const response: any = await respondToGuildEvent(event.id, "maybe");
      if (!response?.success) {
        throw new Error(response?.error || "RSVP failed");
      }
      setStatusMessage(`Marked maybe for ${event.title}.`);
      await guildQuery.refetch();
    } catch (error) {
      setStatusMessage(
        error instanceof Error ? error.message : "Could not update RSVP.",
      );
    }
  };

  const handleRankChange = async (rankLevel: number) => {
    if (!selectedMember) {
      return;
    }

    try {
      const response: any = await changeGuildMemberRank(
        selectedMember.id,
        rankLevel,
      );
      if (!response?.success) {
        throw new Error(response?.error || "Rank change failed");
      }
      setStatusMessage(`Updated ${selectedMember.name}'s guild rank.`);
      await guildQuery.refetch();
    } catch (error) {
      setStatusMessage(
        error instanceof Error ? error.message : "Could not change guild rank.",
      );
    }
  };

  const handleInviteSubmit = async () => {
    const playerName = inviteDraft.trim();
    if (!playerName) {
      setStatusMessage("Enter a player name to invite.");
      return;
    }

    try {
      const response: any = await inviteGuildMember(playerName);
      if (!response?.success) {
        throw new Error(response?.error || "Invite failed");
      }
      setInviteDraft("");
      setShowInviteMenu(false);
      setStatusMessage(
        `Guild invite sent to ${response.playerName || playerName}.`,
      );
    } catch (error) {
      setStatusMessage(
        error instanceof Error ? error.message : "Could not send guild invite.",
      );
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

  return (
    <div className="guild-window-shell h-full w-full overflow-hidden pl-[10px] pr-[33px] pt-[35px] pb-[14px]">
      <div className="h-full w-full grid grid-rows-[72px_28px_minmax(0,1fr)_30px] gap-2">
        <div className="guild-topbar">
          <div className="flex items-center gap-3 min-w-0">
            <GuildEmblem
              emblem={snapshot.guild?.emblem}
              fallbackLabel={snapshot.guild?.name || "Guild"}
              className="w-[42px] h-[63px]"
            />
            <div className="min-w-0 text-left">
              <div className="guild-title truncate">
                {snapshot.guild?.name || "Guild"}
              </div>
              <div className="guild-kicker">
                {getRealmName(snapshot.guild?.realm || 0)} guild hall
              </div>
              <div className="guild-motd truncate">
                {snapshot.guild?.motd || "No message of the day set."}
              </div>
            </div>
          </div>

          <div className="guild-stat-strip">
            <div className="guild-stat">
              <span>{snapshot.guild?.onlineCount || onlineMembers.length}</span>
              Online
            </div>
            <button
              type="button"
              className={`guild-stat ${activeGuildTab === "members" ? "is-active" : ""}`}
              onClick={() => setActiveGuildTab("members")}
              title="Open members"
            >
              <span>
                {snapshot.guild?.memberCount || snapshot.members.length}
              </span>
              Members
            </button>
            <div className="guild-stat">
              <span>{sortedEvents.length}</span>
              Events
            </div>
          </div>
        </div>

        <div className="guild-window-tabs">
          <button
            type="button"
            onClick={() => setActiveGuildTab("guild")}
            className={activeGuildTab === "guild" ? "is-active" : ""}
          >
            Guild Hall
          </button>
          <button
            type="button"
            onClick={() => setActiveGuildTab("members")}
            className={activeGuildTab === "members" ? "is-active" : ""}
          >
            Members
          </button>
        </div>

        {activeGuildTab === "guild" ? (
          <div className="min-h-0 grid grid-cols-[minmax(0,1fr)_270px] gap-2">
            <div className="min-h-0 grid grid-rows-[190px_minmax(0,1fr)] gap-2">
              <div className="guild-panel min-h-0 flex flex-col">
                <SectionTitle
                  title="Pinned Messages"
                  detail={`${snapshot.pinnedMessages.length} guild notes`}
                  action={
                    myPin ? (
                      <button
                        type="button"
                        onClick={handleRemovePin}
                        className="guild-mini-button"
                      >
                        Clear Mine
                      </button>
                    ) : null
                  }
                />
                <div className="guild-pin-list">
                  {snapshot.pinnedMessages.map((pin: GuildPinnedMessage) => (
                    <div
                      key={pin.id}
                      className={`guild-pin-row ${pin.characterId === viewerCharacterId ? "is-mine" : ""}`}
                    >
                      <div className="guild-pin-author">
                        {pin.characterId === viewerCharacterId && <FaStar />}
                        {pin.characterName}
                      </div>
                      <div className="guild-pin-message">{pin.message}</div>
                      <div className="guild-small">
                        {formatRelativeTime(pin.createdAt)}
                      </div>
                    </div>
                  ))}
                  {snapshot.pinnedMessages.length === 0 && (
                    <div className="guild-empty-state">
                      No messages pinned yet.
                    </div>
                  )}
                </div>
                <div className="guild-pin-editor">
                  <input
                    value={pinDraft}
                    onChange={(event) => setPinDraft(event.target.value)}
                    maxLength={120}
                    placeholder={
                      myPin
                        ? "Replace your pinned message..."
                        : "Pin a guild note..."
                    }
                    disabled={authStatus !== AuthStatus.Valid}
                  />
                  <button
                    type="button"
                    onClick={handlePinSubmit}
                    disabled={authStatus !== AuthStatus.Valid}
                  >
                    Pin
                  </button>
                </div>
                <div className="guild-pin-meter">
                  <span>{pinDraft.length}/120</span>
                  <div>
                    <i
                      style={{
                        width: `${Math.min(100, (pinDraft.length / 120) * 100)}%`,
                      }}
                    />
                  </div>
                </div>
                <div className="guild-prompt-row">
                  {pinPrompts.slice(0, 3).map((prompt) => (
                    <button
                      key={prompt}
                      type="button"
                      onClick={() => setPinDraft(prompt)}
                    >
                      {prompt}
                    </button>
                  ))}
                </div>
              </div>

              <div className="guild-panel min-h-0 flex flex-col">
                <SectionTitle
                  title="Activity Feed"
                  detail={
                    activityFilter === "all"
                      ? "Guild milestones"
                      : getActivityFilterLabel(activityFilter)
                  }
                  action={
                    <div className="guild-filter-strip" title="Filter activity">
                      <FaFilter />
                      {(
                        [
                          "all",
                          "level-up",
                          "realm-rank",
                          "new-member",
                          "event",
                        ] as const
                      ).map((filter) => (
                        <button
                          key={filter}
                          type="button"
                          onClick={() => setActivityFilter(filter)}
                          className={
                            activityFilter === filter ? "is-active" : ""
                          }
                        >
                          {filter === "all"
                            ? "All"
                            : getActivityMark({
                                type: filter,
                              } as GuildActivityEntry)}
                        </button>
                      ))}
                    </div>
                  }
                />
                <div className="guild-feed-list">
                  {filteredActivity.map((entry) => (
                    <div key={entry.id} className="guild-feed-row">
                      <div className="guild-feed-mark">
                        {getActivityMark(entry)}
                      </div>
                      <div className="min-w-0">
                        <div className="text-white">
                          <span className="guild-feed-actor">
                            {entry.actorName}
                          </span>{" "}
                          {entry.message}
                        </div>
                        <div className="guild-small">
                          {formatRelativeTime(entry.createdAt)}
                        </div>
                      </div>
                    </div>
                  ))}
                  {filteredActivity.length === 0 && (
                    <div className="guild-empty-state">
                      No guild activity yet.
                    </div>
                  )}
                </div>
              </div>
            </div>

            <div className="min-h-0">
              <div className="guild-panel min-h-0 flex flex-col">
                <SectionTitle
                  title="Events"
                  detail={
                    spotlightEvent ? "Next rally" : "Upcoming and current"
                  }
                  centered
                  action={
                    isLeader ? (
                      <button
                        type="button"
                        onClick={() => setShowEventForm((current) => !current)}
                        className="guild-mini-button"
                      >
                        {showEventForm ? "List" : "Add"}
                      </button>
                    ) : null
                  }
                />

                {!showEventForm && spotlightEvent && (
                  <div
                    className={`guild-event-spotlight ${isCurrentEvent(spotlightEvent) ? "is-live" : ""}`}
                  >
                    <div className="guild-spotlight-icon">
                      <FaCalendarDay />
                    </div>
                    <div className="min-w-0">
                      <div className="guild-event-title truncate">
                        {spotlightEvent.title}
                      </div>
                      <div className="guild-small truncate">
                        {isCurrentEvent(spotlightEvent)
                          ? "Happening now"
                          : formatRelativeTime(spotlightEvent.startsAt)}
                        {" | "}
                        {formatEventTime(spotlightEvent.startsAt)}
                      </div>
                    </div>
                  </div>
                )}

                {showEventForm ? (
                  <div className="guild-event-form">
                    <input
                      value={eventDraft.title}
                      onChange={(event) =>
                        setEventDraft((current) => ({
                          ...current,
                          title: event.target.value,
                        }))
                      }
                      maxLength={44}
                      placeholder="Event title"
                    />
                    <input
                      value={eventDraft.startsAt}
                      onChange={(event) =>
                        setEventDraft((current) => ({
                          ...current,
                          startsAt: event.target.value,
                        }))
                      }
                      type="datetime-local"
                    />
                    <div className="guild-time-presets">
                      <button
                        type="button"
                        onClick={() => setEventStartsIn(60)}
                      >
                        <FaClock /> 1h
                      </button>
                      <button
                        type="button"
                        onClick={() => setEventStartsIn(180)}
                      >
                        <FaClock /> 3h
                      </button>
                      <button
                        type="button"
                        onClick={() => setEventStartsIn(24 * 60)}
                      >
                        <FaClock /> 1d
                      </button>
                    </div>
                    <textarea
                      value={eventDraft.description}
                      onChange={(event) =>
                        setEventDraft((current) => ({
                          ...current,
                          description: event.target.value,
                        }))
                      }
                      maxLength={160}
                      placeholder="Description"
                    />
                    <button type="button" onClick={handleCreateEvent}>
                      Publish Event
                    </button>
                  </div>
                ) : (
                  <div className="guild-event-list">
                    {sortedEvents.map((event) => (
                      <div key={event.id} className="guild-event-row">
                        <div className="flex items-start justify-between gap-2">
                          <div className="min-w-0">
                            <div className="guild-event-title truncate">
                              {event.title}
                            </div>
                            <div className="guild-small">
                              {isCurrentEvent(event)
                                ? "Happening now"
                                : formatRelativeTime(event.startsAt)}
                              {" | "}
                              {formatEventTime(event.startsAt)}
                            </div>
                          </div>
                          <button
                            type="button"
                            onClick={() => handleEventResponse(event)}
                            className={`guild-rsvp ${event.isAttending ? "is-active" : ""}`}
                          >
                            {event.isAttending ? "Going" : "RSVP"}
                          </button>
                        </div>
                        <div className="guild-event-description">
                          {event.description}
                        </div>
                        <div className="guild-small">
                          {event.attendingCount || 0} going
                          {event.maybeCount
                            ? ` | ${event.maybeCount} maybe`
                            : ""}
                        </div>
                        <div className="guild-attendance-bar">
                          <i
                            style={{
                              width: `${Math.min(100, ((event.attendingCount || 0) / Math.max(1, onlineMembers.length || 8)) * 100)}%`,
                            }}
                          />
                        </div>
                        <div className="guild-event-actions">
                          <button
                            type="button"
                            onClick={() => handleEventResponse(event)}
                            className={event.isAttending ? "is-active" : ""}
                          >
                            Going
                          </button>
                          <button
                            type="button"
                            onClick={() => handleEventMaybe(event)}
                          >
                            Maybe
                          </button>
                        </div>
                      </div>
                    ))}
                    {sortedEvents.length === 0 && (
                      <div className="guild-empty-state">
                        No upcoming events.
                      </div>
                    )}
                  </div>
                )}
              </div>
            </div>
          </div>
        ) : (
          <div className="min-h-0 grid grid-cols-[286px_minmax(0,1fr)] gap-2">
            <div className="guild-panel min-h-0 flex flex-col">
              <SectionTitle
                title="Members"
                detail={`${sortedMembers.length} guildmates`}
                centered
              />
              <div className="guild-rank-roster is-large">
                {sortedMembers.map((member) => (
                  <button
                    key={member.id}
                    type="button"
                    onClick={() => setSelectedMemberId(member.id)}
                    className={
                      selectedMember?.id === member.id ? "is-selected" : ""
                    }
                  >
                    <i className={member.online ? "is-online" : ""} />
                    <span>
                      <strong>{member.name}</strong>
                      <small>
                        Lvl {member.level} {member.className}
                      </small>
                    </span>
                    <em>R{member.rankLevel ?? "-"}</em>
                  </button>
                ))}
              </div>
            </div>

            <div className="min-h-0">
              <div className="guild-panel min-h-0 flex flex-col">
                <SectionTitle
                  title="Member Command"
                  detail="Rank and permissions"
                  action={
                    <div className="guild-compact-actions">
                      <button
                        type="button"
                        onClick={() => setShowInviteMenu((current) => !current)}
                        className={showInviteMenu ? "is-active" : ""}
                        disabled={!canInviteMembers}
                      >
                        Invite
                      </button>
                      <button
                        type="button"
                        onClick={() => setShowRankTools((current) => !current)}
                        className={showRankTools ? "is-active" : ""}
                        disabled={!canManageRanks}
                      >
                        Rank
                      </button>
                      <button
                        type="button"
                        onClick={() =>
                          setShowMemberDetails((current) => !current)
                        }
                        className={showMemberDetails ? "is-active" : ""}
                      >
                        Details
                      </button>
                    </div>
                  }
                />

                <div className="guild-member-rank-view is-compact">
                  {showInviteMenu && (
                    <div className="guild-invite-row is-menu">
                      <div className="guild-invite-copy">
                        <div>Invite player</div>
                        <span>Character must be online.</span>
                      </div>
                      <input
                        value={inviteDraft}
                        onChange={(event) => setInviteDraft(event.target.value)}
                        maxLength={32}
                        placeholder="Player name"
                        disabled={!canInviteMembers}
                      />
                      <button
                        type="button"
                        onClick={handleInviteSubmit}
                        disabled={!canInviteMembers}
                      >
                        Send
                      </button>
                    </div>
                  )}

                  <div className="guild-member-rank-card is-command">
                    <div className="guild-rank-emblem">
                      <FaUserShield />
                    </div>
                    <div className="min-w-0">
                      <div className="guild-rank-name truncate">
                        {selectedMember?.name || "No member selected"}
                      </div>
                      <div className="guild-small truncate">
                        Lvl {selectedMember?.level ?? "-"}{" "}
                        {selectedMember?.className || "Member"} -{" "}
                        {selectedMember?.realmRank || "RR-"}
                      </div>
                    </div>
                    <div className="guild-rank-badge">
                      <span>Rank {selectedMember?.rankLevel ?? "-"}</span>
                      <strong>
                        {selectedMember?.rankTitle ||
                          selectedMemberRank?.title ||
                          "Unknown"}
                      </strong>
                    </div>
                  </div>

                  {showRankTools && (
                    <div className="guild-rank-control">
                      <label>Assign Rank</label>
                      <select
                        value={selectedMember?.rankLevel ?? ""}
                        disabled={
                          !selectedMember || assignableRanks.length === 0
                        }
                        onChange={(event) =>
                          handleRankChange(Number(event.target.value))
                        }
                      >
                        {(snapshot.ranks || []).map((rank) => (
                          <option
                            key={rank.level}
                            value={rank.level}
                            disabled={
                              !assignableRanks.some(
                                (allowed) => allowed.level === rank.level,
                              )
                            }
                          >
                            {rank.level} - {rank.title}
                          </option>
                        ))}
                      </select>
                    </div>
                  )}

                  <div className="guild-member-note">
                    <span>{selectedMember?.online ? "Online" : "Offline"}</span>
                    <p>{selectedMember?.note || "No personal note yet."}</p>
                  </div>

                  {showMemberDetails && (
                    <div className="guild-rank-permission-list">
                      {(selectedMember?.permissions?.length
                        ? selectedMember.permissions
                        : selectedMemberRank?.permissions || []
                      ).map((permission) => (
                        <span key={permission}>{permission}</span>
                      ))}
                      {!(
                        selectedMember?.permissions?.length ||
                        selectedMemberRank?.permissions?.length
                      ) && (
                        <div className="guild-empty-state">
                          No rank permissions listed.
                        </div>
                      )}
                    </div>
                  )}

                  {showRankTools && (
                    <div className="guild-rank-ladder is-compact">
                      {(snapshot.ranks || []).map((rank) => (
                        <button
                          key={rank.level}
                          type="button"
                          onClick={() => {
                            const memberAtRank = sortedMembers.find(
                              (member) => member.rankLevel === rank.level,
                            );
                            if (memberAtRank) {
                              setSelectedMemberId(memberAtRank.id);
                            }
                          }}
                          className={
                            selectedMember?.rankLevel === rank.level
                              ? "is-selected"
                              : ""
                          }
                        >
                          <strong>{rank.level}</strong>
                          <span>{rank.title}</span>
                        </button>
                      ))}
                      {(snapshot.ranks || []).length === 0 && (
                        <div className="guild-empty-state">
                          No guild ranks loaded.
                        </div>
                      )}
                    </div>
                  )}
                </div>
              </div>
            </div>
          </div>
        )}

        <div className="guild-footer">
          <span>{guildStatusLabel}</span>
          <span>
            {statusMessage ||
              snapshot.error ||
              "Pins, events, and activity refresh every 30 seconds."}
          </span>
        </div>
      </div>
    </div>
  );
}

export default GuildWindow;
