import { httpGet, httpPost } from "../../http/http";
import type { ActiveDay } from "../guild/timezone";

export type GuildAccess = "Open" | "Private";

export interface GuildApplicant {
  id: string;
  characterName: string;
  level: number;
  className: string;
  note?: string;
  realmRank?: string;
  /** UTC hours of the day (0-23) the applicant usually plays. */
  activeHoursUtc?: number[];
  appliedAt?: string;
}

export interface GuildListing {
  id: string;
  name: string;
  leaderName: string;
  realm: number;
  memberCount: number;
  access: GuildAccess;
  emblem?: number;
  bio: string;
  /** Focus tags: RvR, PvE, Crafting, Social, Roleplay. */
  tags: string[];
  isOwnGuild?: boolean;
  hasApplied?: boolean;
  pendingApplicants?: GuildApplicant[];
  // Optional richer listing data; the finder degrades gracefully without it.
  onlineCount?: number;
  minLevel?: number;
  /** UTC hours of the day (0-23) the guild is active; shown in local time. */
  activeHoursUtc?: number[];
  activeDays?: ActiveDay[];
  lookingFor?: string[];
  keepClaim?: string;
}

export interface GuildFinderResponse {
  success: boolean;
  guilds: GuildListing[];
  realm?: number;
  error?: string;
}

export interface GuildListingForm {
  access: GuildAccess;
  bio: string;
  tags: string[];
}

export const GUILD_PITCH_MAX_LENGTH = 255;

export const GUILD_FOCUS_TAGS = [
  "RvR",
  "PvE",
  "Crafting",
  "Social",
  "Roleplay",
] as const;

export const guildFinderQueryKey = ["guild-finder-listings"];

export const getGuildFinderListings = async () => {
  const response: GuildFinderResponse = await httpGet("guild-finder/listings");
  if (!response?.success) {
    throw new Error(response?.error || "Unable to load guilds");
  }
  return response.guilds;
};

const post = async (endpoint: string, body: object) => {
  const response: any = await httpPost(endpoint, body);
  if (!response?.success) {
    throw new Error(response?.error || "Request failed");
  }
  return response;
};

export const joinOpenGuild = (guildId: string, characterId?: string) =>
  post("guild-finder/join", { guildId, characterId });

export const applyToGuild = (
  guildId: string,
  characterId?: string,
  note?: string,
) => post("guild-finder/apply", { guildId, characterId, note });

export const manageGuildApplication = (
  guildId: string,
  applicationId: string,
  accepted: boolean,
) =>
  post("guild-finder/manage-application", { guildId, applicationId, accepted });

export const registerGuildListing = (
  name: string,
  characterId: string | undefined,
  form: GuildListingForm,
) => post("guild-finder/register", { ...form, name, characterId });

export const removeGuildListing = (guildId: string) =>
  post("guild-finder/remove", { guildId });
