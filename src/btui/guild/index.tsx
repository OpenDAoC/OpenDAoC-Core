import { useMemo, useState } from "react";
import { useQuery } from "@tanstack/react-query";
import { FaCalendarDay, FaClock, FaFilter, FaStar } from "react-icons/fa";
import { AuthStatus } from "../../hooks/usePlayerInfo";
import { getRealmName } from "../../util";
import { PlayerInfo } from "../api/player";
import {
  createGuildEvent,
  getGuildWindowSnapshot,
  GuildActivityEntry,
  GuildEventInfo,
  GuildPinnedMessage,
  GuildWindowSnapshot,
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
    isLeader: true,
  },
  members: [
    {
      id: "char-preview-me",
      name: "Aldric",
      className: "Paladin",
      level: 50,
      realmRank: "RR4L2",
      online: true,
      note: "Event lead",
    },
    {
      id: "char-selene",
      name: "Selene",
      className: "Sorcerer",
      level: 50,
      realmRank: "RR5L1",
      online: true,
      note: "Mezz first, explain later",
    },
    {
      id: "char-brom",
      name: "Brom",
      className: "Armsman",
      level: 49,
      realmRank: "RR3L8",
      online: false,
    },
    {
      id: "char-fiona",
      name: "Fiona",
      className: "Cleric",
      level: 45,
      realmRank: "RR2L4",
      online: true,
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
    currentCharacter?.id || previewSnapshot.members[0]?.id,
  );
  const [pinDraft, setPinDraft] = useState("");
  const [showEventForm, setShowEventForm] = useState(false);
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
    enabled: false,
  });

  const snapshot = previewSnapshot;
  const usingPreviewData = true;
  const viewerCharacterId =
    snapshot.viewer?.characterId || currentCharacter?.id || "char-preview-me";
  const isLeader = Boolean(snapshot.viewer?.isLeader);
  const selectedMember =
    snapshot.members.find((member) => member.id === selectedMemberId) ||
    snapshot.members[0];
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
      setStatusMessage("Preview: your single pinned message would be updated.");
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
      setStatusMessage("Preview: your pinned message would be removed.");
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
      setStatusMessage("Preview: guild leaders would publish this event.");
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
      setStatusMessage(`Preview: attending ${event.title}.`);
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
      setStatusMessage(`Preview: maybe attending ${event.title}.`);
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
      <div className="h-full w-full grid grid-rows-[72px_minmax(0,1fr)_30px] gap-2">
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
            <div className="guild-stat">
              <span>
                {snapshot.guild?.memberCount || snapshot.members.length}
              </span>
              Members
            </div>
            <div className="guild-stat">
              <span>{sortedEvents.length}</span>
              Events
            </div>
          </div>
        </div>

        <div className="min-h-0 grid grid-cols-[235px_1fr_270px] gap-2">
          <div className="guild-panel min-h-0 flex flex-col">
            <SectionTitle title="Roster" detail="All members" centered />
            <div className="guild-roster-list">
              {sortedMembers.map((member) => (
                <button
                  key={member.id}
                  type="button"
                  onClick={() => setSelectedMemberId(member.id)}
                  className={`guild-roster-row ${
                    selectedMember?.id === member.id ? "is-selected" : ""
                  }`}
                >
                  <span className={member.online ? "is-online" : ""} />
                  <div className="min-w-0 text-left">
                    <div className="truncate text-white">{member.name}</div>
                    <div className="guild-small truncate">
                      Lvl {member.level} {member.className}
                    </div>
                  </div>
                  <div className="guild-small text-right">
                    {member.realmRank || "-"}
                  </div>
                </button>
              ))}
            </div>

            <div className="guild-selected-member">
              <div className="guild-selected-head">
                <div className="min-w-0">
                  <div className="guild-kicker">
                    {selectedMember?.className || "Member"}
                  </div>
                  <div className="mt-1 text-white truncate">
                    {selectedMember?.name || "No member"}
                  </div>
                </div>
                <span className={selectedMember?.online ? "is-online" : ""}>
                  {selectedMember?.online ? "Online" : "Offline"}
                </span>
              </div>
              <div className="guild-small mt-1">
                {selectedMember?.note || "No personal note yet."}
              </div>
            </div>
          </div>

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
                        className={activityFilter === filter ? "is-active" : ""}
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
                detail={spotlightEvent ? "Next rally" : "Upcoming and current"}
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
                    <button type="button" onClick={() => setEventStartsIn(60)}>
                      <FaClock /> 1h
                    </button>
                    <button type="button" onClick={() => setEventStartsIn(180)}>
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
                        {event.maybeCount ? ` | ${event.maybeCount} maybe` : ""}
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
                    <div className="guild-empty-state">No upcoming events.</div>
                  )}
                </div>
              )}
            </div>
          </div>
        </div>

        <div className="guild-footer">
          <span>{usingPreviewData ? "Preview Data" : "Live Guild Data"}</span>
          <span>
            {statusMessage ||
              "Pins, events, and activity refresh every 30 seconds."}
          </span>
        </div>
      </div>
    </div>
  );
}

export default GuildWindow;
