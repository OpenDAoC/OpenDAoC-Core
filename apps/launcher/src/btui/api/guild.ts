import { httpGet, httpPost } from "../../http/http";

export type GuildActivityType =
  "level-up" | "realm-rank" | "new-member" | "event" | "achievement";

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
  /** Minutes since the member was last online. Absent or 0 when online. */
  lastOnlineMinutes?: number;
  zone?: string;
  race?: string;
  officerNote?: string;
  joinedAt?: string;
  bountyContributed?: number;
}

export interface GuildRankInfo {
  level: number;
  title: string;
  permissions: string[];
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
  };
  viewer?: {
    characterId?: string;
    characterName?: string;
    rankLevel?: number;
    isLeader?: boolean;
    canManageRanks?: boolean;
    canInviteMembers?: boolean;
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
