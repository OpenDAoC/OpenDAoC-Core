import { httpGet, httpPost } from "../../http/http";

export type GuildActivityType =
  | "level-up"
  | "realm-rank"
  | "new-member"
  | "event"
  | "achievement";

export interface GuildMemberSummary {
  id: string;
  name: string;
  className: string;
  level: number;
  realmRank?: string;
  online?: boolean;
  note?: string;
  rankLevel?: number;
  rankTitle?: string;
  permissions?: string[];
  canChangeRank?: boolean;
  /** Minutes since the member was last online: 0 while online, null when unknown. */
  lastOnlineMinutes?: number | null;
  /** Current zone. Only sent to viewers with the View right, and only while online. */
  zone?: string | null;
}

export interface GuildRankInfo {
  level: number;
  title: string;
  permissions: string[];
  /** Every rank right by its server key (GcHear, Invite, View, ...). */
  rights?: Record<string, boolean>;
}

export interface GuildPinnedMessage {
  id: string;
  characterId: string;
  characterName: string;
  message: string;
  createdAt: string;
}

export interface GuildActivityEntry {
  id: string;
  type: GuildActivityType;
  actorName: string;
  message: string;
  createdAt: string;
}

export interface GuildEventInfo {
  id: string;
  title: string;
  description: string;
  startsAt: string;
  createdBy: string;
  attendingCount?: number;
  maybeCount?: number;
  isAttending?: boolean;
}

export interface GuildWindowSnapshot {
  success: boolean;
  guild?: {
    id: string;
    name: string;
    realm: number;
    emblem?: number;
    memberCount: number;
    onlineCount: number;
    motd?: string;
    treasury?: string;
    keepClaim?: string;
    allianceName?: string;
    bountyPoints?: number;
    meritPoints?: number;
    info?: string;
    motdSetBy?: string;
    motdSetAt?: string;
    duesOn?: boolean;
    duesPercent?: number;
    /** 0 when the guild has no house. */
    guildHouseNumber?: number;
  };
  viewer?: {
    characterId?: string;
    characterName?: string;
    rankLevel?: number;
    isLeader?: boolean;
    canManageRanks?: boolean;
    canInviteMembers?: boolean;
    /** The View right: zone and other member details in the roster. */
    canViewDetails?: boolean;
    canRemoveMembers?: boolean;
    canEditRanks?: boolean;
    canManageEvents?: boolean;
  };
  members: GuildMemberSummary[];
  ranks?: GuildRankInfo[];
  pinnedMessages: GuildPinnedMessage[];
  activity: GuildActivityEntry[];
  events: GuildEventInfo[];
  error?: string;
}

export interface CreateGuildEventRequest {
  title: string;
  description: string;
  startsAt: string;
}

export const getGuildWindowSnapshot = async (): Promise<GuildWindowSnapshot> =>
  httpGet("guild/window");

export const upsertGuildPinnedMessage = async (message: string) =>
  httpPost("guild/pins", { message });

export const removeGuildPinnedMessage = async () =>
  httpPost("guild/pins/remove", {});

export const createGuildEvent = async (event: CreateGuildEventRequest) =>
  httpPost("guild/events", event);

export const respondToGuildEvent = async (
  eventId: string,
  response: "attending" | "maybe" | "declined",
) => httpPost("guild/events/respond", { eventId, response });

export const changeGuildMemberRank = async (
  characterId: string,
  rankLevel: number,
) => httpPost("guild/members/rank", { characterId, rankLevel });

export const inviteGuildMember = async (playerName: string) =>
  httpPost("guild/members/invite", { playerName });

export const removeGuildMember = async (characterId: string) =>
  httpPost("guild/members/remove", { characterId });

export interface UpdateGuildEventRequest extends CreateGuildEventRequest {
  eventId: string;
}

export const updateGuildEvent = async (event: UpdateGuildEventRequest) =>
  httpPost("guild/events/update", event);

export const deleteGuildEvent = async (eventId: string) =>
  httpPost("guild/events/delete", { eventId });

export const updateGuildRank = async (
  rankLevel: number,
  title: string,
  rights: Record<string, boolean>,
) => httpPost("guild/ranks/update", { rankLevel, title, rights });
