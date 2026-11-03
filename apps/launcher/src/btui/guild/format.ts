import { GuildMemberSummary } from "../api/guild";

export const isMemberOnline = (member: GuildMemberSummary) =>
  member.online ?? member.lastOnlineMinutes === 0;

/** Minutes since last seen; 0 when online, undefined when the server did not say. */
export const getLastSeenMinutes = (member: GuildMemberSummary) =>
  isMemberOnline(member) ? 0 : (member.lastOnlineMinutes ?? undefined);

/** Compact column label: "Online", "40 min", "3 hr", "2 days", "3 wk", "4 mo". */
export const formatLastOnline = (minutes?: number) => {
  if (minutes == null) {
    return "Offline";
  }
  if (minutes <= 0) {
    return "Online";
  }
  if (minutes < 60) {
    return `${minutes} min`;
  }
  if (minutes < 1440) {
    return `${Math.round(minutes / 60)} hr`;
  }
  const days = Math.round(minutes / 1440);
  if (days < 14) {
    return days === 1 ? "1 day" : `${days} days`;
  }
  if (days < 60) {
    return `${Math.round(days / 7)} wk`;
  }
  return `${Math.round(days / 30)} mo`;
};

/** Sentence form for the detail pane. */
export const formatLastOnlineLong = (minutes?: number) => {
  if (minutes == null) {
    return "Offline";
  }
  if (minutes <= 0) {
    return "Online now";
  }
  return `Last online ${formatLastOnline(minutes)
    .replace(" min", " minutes")
    .replace(" hr", " hours")
    .replace(" wk", " weeks")
    .replace(" mo", " months")} ago`;
};

/** "RR4L2" style strings sort by rank then level. */
export const realmRankValue = (realmRank?: string) => {
  const match = /(\d+)\s*L\s*(\d+)/i.exec(realmRank || "");
  return match ? Number(match[1]) * 10 + Number(match[2]) : 0;
};

export const formatNumber = (value?: number) =>
  value === undefined ? "-" : value.toLocaleString();
