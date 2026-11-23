import type { PlayerInfo } from "../api/player";
import tipData from "../../data/tip_data.json";

// Pure tip selection, kept apart from the window so it can be unit tested.

export interface Tip {
  Title: string;
  Description: string;
  // Classes this tip applies to. Empty or containing 0 means "all classes".
  ClassID: number[];
  PlayerMinLevel: number;
  PlayerMaxLevel: number;
  PlayerMinRealmRank: number;
  PlayerMaxRealmRank: number;
  TipID: number;
  IsNewbieTip: boolean;
  // Optional — when set the "Go To Feature" button opens the related window.
  CanOpenUI?: boolean;
  // Optional — when set the "View Wiki" button opens this URL.
  WikiURL?: string;
}

export const TIPS = tipData as Tip[];

// How the server opened the window:
//  - "single": one tip the player just triggered (each shows once per account).
//  - "browse": the shuffled list (horse routes, /tips), unseen tips first.
export type TipMode = "single" | "browse";

export interface TipRequest {
  tipId: number | undefined;
  mode: TipMode;
  seenTipIds: number[];
}

// DAoC realm rank is derived from the realm level (10 realm levels per rank).
const getRealmRank = (info?: PlayerInfo) =>
  Math.floor((info?.realmLevel ?? 0) / 10) + 1;

// The only inputs that affect which tips are shown and in what order. PlayerInfo
// is pushed frequently with these fields unchanged, so we compare this signature
// to avoid reshuffling when nothing tip-relevant actually changed.
export const getTipSignature = (
  info: PlayerInfo | undefined,
  request: TipRequest,
) =>
  [
    info?.level ?? 0,
    info?.classId ?? 0,
    getRealmRank(info),
    info?.isVeteran ?? false,
    request.tipId ?? "",
    request.mode,
    request.seenTipIds.join(","),
  ].join("|");

const shuffle = <T>(items: T[]): T[] => {
  const copy = [...items];
  for (let i = copy.length - 1; i > 0; i--) {
    const j = Math.floor(Math.random() * (i + 1));
    [copy[i], copy[j]] = [copy[j], copy[i]];
  }
  return copy;
};

// Builds the ordered, randomized tip list for the given player.
//  - Only eligible tips are included, based on the player's level, realm rank,
//    and class.
//  - Veterans never see newbie tips — they only get veteran tips.
//  - Everyone else gets all eligible tips shuffled.
//  - Tips the account has already seen go after the unseen ones.
//  - When the server requests a specific TipID it is pulled to the front so the
//    window opens on it (even if it wouldn't otherwise qualify). In single mode
//    it is the only tip.
export function buildTips(
  playerInfo: PlayerInfo | undefined,
  request: TipRequest,
): Tip[] {
  const requestedTipId = request.tipId;
  const requested =
    requestedTipId !== undefined
      ? TIPS.find((tip) => tip.TipID === requestedTipId)
      : undefined;
  if (request.mode === "single" && requested) return [requested];

  const level = playerInfo?.level ?? 0;
  const classId = playerInfo?.classId ?? 0;
  const realmRank = getRealmRank(playerInfo);
  const isVeteran = playerInfo?.isVeteran ?? false;

  const classRelevant = (tip: Tip) =>
    tip.ClassID.length === 0 ||
    tip.ClassID.includes(0) ||
    tip.ClassID.includes(classId);

  const meetsRequirements = (tip: Tip) =>
    level >= tip.PlayerMinLevel &&
    realmRank >= tip.PlayerMinRealmRank &&
    (tip.PlayerMaxLevel === 0 || level <= tip.PlayerMaxLevel) &&
    (tip.PlayerMaxRealmRank === 0 || realmRank <= tip.PlayerMaxRealmRank);

  const hasDescription = (tip: Tip) =>
    (tip.Description ?? "").trim().length > 0;

  const eligible = TIPS.filter(
    (tip) =>
      hasDescription(tip) && classRelevant(tip) && meetsRequirements(tip),
  );

  const pool = isVeteran
    ? eligible.filter((tip) => !tip.IsNewbieTip)
    : eligible;
  const seen = new Set(request.seenTipIds);
  const combined = [
    ...shuffle(pool.filter((tip) => !seen.has(tip.TipID))),
    ...shuffle(pool.filter((tip) => seen.has(tip.TipID))),
  ];

  if (requested) {
    return [
      requested,
      ...combined.filter((tip) => tip.TipID !== requestedTipId),
    ];
  }

  return combined;
}

// Normalizes an extra-data payload. The server uses TipID -1 to mean "no
// specific tip", which we treat as undefined. Older servers send only TipID:
// a specific tip from them means single mode, -1 means browse.
export function parseTipRequest(source: any): TipRequest {
  const id = source?.tipId ?? source?.TipID ?? source?.tipID;
  const tipId = typeof id === "number" && id !== -1 ? id : undefined;
  const rawMode = source?.mode ?? source?.Mode;
  const mode: TipMode =
    rawMode === "single" || rawMode === "browse"
      ? rawMode
      : tipId !== undefined
        ? "single"
        : "browse";
  const rawSeen =
    source?.seenTipIds ?? source?.SeenTipIDs ?? source?.seenTipIDs;
  const seenTipIds = Array.isArray(rawSeen)
    ? rawSeen.filter(
        (value: unknown): value is number => typeof value === "number",
      )
    : [];
  return { tipId, mode, seenTipIds };
}
