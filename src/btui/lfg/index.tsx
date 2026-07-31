import { useEffect, useMemo, useState } from "react";
import { useSearchParams } from "react-router-dom";
import Tooltip from "rc-tooltip";
import "./../shared.css";
import "./../components/tooltip.css";
import { FaSyncAlt } from "react-icons/fa";
import DAoCButton from "../components/DAoCButton";
import { BTIconTextButton } from "../design-system";
import "react-toastify/dist/ReactToastify.css";
import { PlayerInfo } from "../api/player";
import { httpGet, httpPost } from "../../http/http";
import { useQuery } from "@tanstack/react-query";
import { eCharacterClass } from "../../utils/eCharacterClass";
import { getRealmName } from "../../util";
import { readWindowExtraData } from "../windowExtraData";
import LFGForm, {
  CreateLFGPostingDto,
  eLFGActivityType,
  eLFGClassRole,
  LFGGroupingMode,
} from "./LFGForm";
import LFGCreateFlow from "./LFGCreateFlow";
import { AuthStatus } from "../../hooks/usePlayerInfo";

export interface PendingRequest {
  id: string;
  character: ActivePostingCharacter;
  role: string;
}

export interface ActivePosting {
  postingId: string;
  creatorCharacterId: string;
  creatorName: string;
  activityType: string;
  groupingMode?: LFGGroupingMode;
  groupSize: string;
  objective: string;
  neededRoles: ActivePostingNeededRole[];
  minLevel: number;
  maxLevel: number;
  autosplitCoins: boolean;
  autosplitLoot: boolean;
  createdAt: string;
  expiresAt: string;
  startTime?: string;
  realm: number;
  currentSize: number;
  isFull: boolean;
  isOnline: boolean;
  ageInMinutes: number;
  minutesUntilExpiration: number;
  formattedAge: string;
  formattedTimeUntil: string;
  ageColor: string;
  pendingRequestCount: number;
  groupMembers: ActivePostingCharacter[];
  isOwnPosting?: boolean;
}

export interface ActivePostingNeededRole {
  dbRole: DBRole;
  joinRequests: ActivePostingNeededRoleJoinRequest[];
}

export interface ActivePostingNeededRoleJoinRequest {
  id: string;
  isPending: boolean;
  isAccepted: boolean;
  character: ActivePostingCharacter;
}

export interface ActivePostingCharacter {
  id: string;
  name: string;
  level: string;
  classId: number;
  isMe: boolean;
  realm: number;
}

export interface DBRole {
  id: string;
  postingId: string;
  role: keyof typeof eLFGClassRole;
  countNeeded: number;
}

export interface ActivePostingsResponse {
  success: boolean;
  count: number;
  realm: number;
  postings: ActivePosting[];
  error?: string;
}

interface Props {
  playerInfo?: PlayerInfo;
  authStatus: AuthStatus;
}

const readPostingIdFromWindowExtraData = () => {
  const parsed = readWindowExtraData<any>();
  const source = parsed?.payload ?? parsed;
  return typeof source?.postingId === "string" ? source.postingId : "";
};

const getAgeColorClass = (color: string) => {
  switch (color.toLowerCase()) {
    case "green":
      return "text-green-400";
    case "yellow":
      return "text-slate-300";
    case "red":
      return "text-red-400";
    default:
      return "text-white";
  }
};

const getRealmLabel = (realm: number) => {
  if (!realm) {
    return null;
  }

  const label = getRealmName(realm);
  return label && label.toLowerCase() !== "unknown" ? label : null;
};

const isServerEventPosting = (posting: ActivePosting) =>
  posting.activityType?.toLowerCase() === "serverevent" ||
  posting.activityType?.toLowerCase() === "server event" ||
  posting.groupSize?.toLowerCase() === "server gathering";

const getActivityLabel = (posting: ActivePosting) =>
  isServerEventPosting(posting) ? "Server Event" : posting.activityType;

const getRoleLabel = (role: keyof typeof eLFGClassRole) => {
  switch (role) {
    case eLFGClassRole.Any:
      return "Any";
    case eLFGClassRole.Heals:
      return "Heals";
    case eLFGClassRole.Tank:
      return "Tank";
    case eLFGClassRole.Melee:
      return "Melee";
    case eLFGClassRole.Caster:
      return "Caster";
    case eLFGClassRole.Speed:
      return "Speed";
    case eLFGClassRole.Bomb:
      return "Bomb";
    case eLFGClassRole.AoE:
      return "AoE";
    case eLFGClassRole.Stealth:
      return "Stealth";
    case eLFGClassRole.DPS:
      return "DPS";
  }
  return "Unknown";
};

const formatStartTimeInUserLocale = (dateTime: string) => {
  const parsedDate = parseLfgApiDate(dateTime);
  if (!parsedDate) {
    return dateTime;
  }

  return parsedDate
    .toLocaleString(undefined, {
      hour: "2-digit",
      minute: "2-digit",
      hour12: false,
      weekday: "long",
      month: "long",
      day: "numeric",
    })
    .replace(",", " on");
};

const parseLfgApiDate = (dateTime?: string) => {
  if (!dateTime) {
    return null;
  }

  const trimmedDateTime = dateTime.trim();
  const hasTimezone = /(?:z|[+-]\d{2}:?\d{2})$/i.test(trimmedDateTime);
  const parsedDate = new Date(
    hasTimezone ? trimmedDateTime : `${trimmedDateTime}Z`,
  );

  if (Number.isNaN(parsedDate.getTime())) {
    return null;
  }

  return parsedDate;
};

const formatRelativeStartTime = (dateTime?: string) => {
  if (!dateTime) {
    return "Starting now";
  }

  const parsedDate = parseLfgApiDate(dateTime);
  if (!parsedDate) {
    return "Scheduled";
  }

  const minutes = Math.round((parsedDate.getTime() - Date.now()) / 60000);
  if (minutes <= 0) {
    return "Starting now";
  }

  if (minutes < 60) {
    return `Starts in ${minutes}m`;
  }

  const hours = Math.floor(minutes / 60);
  const remainingMinutes = minutes % 60;
  if (hours < 24) {
    return remainingMinutes
      ? `Starts in ${hours}h ${remainingMinutes}m`
      : `Starts in ${hours}h`;
  }

  const days = Math.floor(hours / 24);
  const remainingHours = hours % 24;
  return remainingHours
    ? `Starts in ${days}d ${remainingHours}h`
    : `Starts in ${days}d`;
};

const isScheduledPosting = (posting: ActivePosting) => {
  if (!posting.startTime) {
    return false;
  }

  const startDate = parseLfgApiDate(posting.startTime);
  return Boolean(startDate && startDate.getTime() > Date.now());
};

const getPostingStartTimestamp = (posting: ActivePosting) => {
  if (!posting.startTime) {
    return Date.now();
  }

  const startDate = parseLfgApiDate(posting.startTime);
  return startDate ? startDate.getTime() : Date.now();
};

const formatCompactStartTime = (dateTime?: string) => {
  if (!dateTime) {
    return "Now";
  }

  const parsedDate = parseLfgApiDate(dateTime);
  if (!parsedDate) {
    return "Soon";
  }

  return parsedDate.toLocaleString(undefined, {
    weekday: "short",
    hour: "2-digit",
    minute: "2-digit",
  });
};

const sortPostingsForDiscovery = (postings: ActivePosting[]) =>
  [...postings].sort((a, b) => {
    const aScheduled = isScheduledPosting(a);
    const bScheduled = isScheduledPosting(b);

    if (aScheduled !== bScheduled) {
      return aScheduled ? 1 : -1;
    }

    if (aScheduled && bScheduled) {
      return getPostingStartTimestamp(a) - getPostingStartTimestamp(b);
    }

    return (a.ageInMinutes || 0) - (b.ageInMinutes || 0);
  });

const calculatePostingAcceptedGroupSize = (posting: ActivePosting) => {
  return Math.max(posting.currentSize || 0, posting.creatorCharacterId ? 1 : 0);
};

const getCapacityFromGroupSizeLabel = (groupSize: string) => {
  const normalized = groupSize.toLowerCase();

  if (normalized.includes("solo")) {
    return 1;
  }

  if (normalized.includes("small")) {
    return 4;
  }

  if (normalized.includes("xp")) {
    return 6;
  }

  if (normalized.includes("8-man") || normalized.includes("full group")) {
    return 8;
  }

  if (normalized.includes("raid")) {
    return 16;
  }

  if (
    normalized.includes("realm gathering") ||
    normalized.includes("server gathering") ||
    normalized.includes("battlegroup")
  ) {
    return 24;
  }

  return null;
};

const calculatePostingMaxSize = (posting: ActivePosting) => {
  const hasAnyRole =
    posting.neededRoles?.some(
      (role) =>
        role.dbRole?.role?.toLowerCase() === eLFGClassRole.Any.toLowerCase(),
    ) || false;
  const openSlots =
    posting.neededRoles?.reduce(
      (count, role) => count + (role.dbRole?.countNeeded || 0),
      0,
    ) || 0;
  const inferredCapacity =
    calculatePostingAcceptedGroupSize(posting) + Math.max(openSlots, 0);

  // Open-to-all postings can intentionally exceed legacy size labels.
  if (hasAnyRole) {
    return Math.max(
      calculatePostingAcceptedGroupSize(posting),
      Math.max(inferredCapacity, 1),
    );
  }

  const labelCapacity = getCapacityFromGroupSizeLabel(posting.groupSize);

  if (labelCapacity) {
    return Math.max(
      calculatePostingAcceptedGroupSize(posting),
      Math.min(Math.max(inferredCapacity, 1), labelCapacity),
    );
  }

  return Math.max(1, Math.min(inferredCapacity, 24));
};

const isOpenRaidSignupRole = (
  posting: ActivePosting,
  role: ActivePostingNeededRole,
) =>
  isScheduledPosting(posting) &&
  role.dbRole.role === eLFGClassRole.Any &&
  calculatePostingMaxSize(posting) > 8;

const getSignupButtonLabel = (
  posting: ActivePosting,
  role: ActivePostingNeededRole,
) => {
  if (isOpenRaidSignupRole(posting, role)) {
    return "Sign up for Raid";
  }

  return `${isScheduledPosting(posting) ? "Reserve" : "Join"} as ${getRoleLabel(
    role.dbRole.role,
  )}`;
};

const getClassImagePath = (classId: number) => {
  const className = eCharacterClass[classId];
  if (!className) return "/classes/Armsman_Charplanner.webp"; // fallback
  return `/classes/${className}_Charplanner.webp`;
};

const getListingBadge = (posting: ActivePosting) => {
  if (posting.groupMembers && posting.groupMembers.length > 0) {
    return getClassImagePath(posting.groupMembers[0].classId);
  }
  return "/classes/Armsman_Charplanner.webp"; // fallback
};

const minutesFromNow = (minutes: number) =>
  new Date(Date.now() + minutes * 60000).toISOString();

const createPreviewPostings = (): ActivePosting[] => {
  const now = new Date();
  const createdAt = minutesFromNow(-12);

  return [
    {
      postingId: "preview-rvr-1",
      creatorCharacterId: "char-preview-me",
      creatorName: "Aldric",
      activityType: "RvR",
      groupSize: "8-Man",
      objective:
        "Pushing Hadrian's Wall. Need one more healer and utility before we port.",
      neededRoles: [
        {
          dbRole: {
            id: "preview-role-heals",
            postingId: "preview-rvr-1",
            role: "Heals",
            countNeeded: 1,
          },
          joinRequests: [
            {
              id: "preview-request-heals-1",
              isPending: true,
              isAccepted: false,
              character: {
                id: "preview-char-fiona",
                name: "Fiona",
                level: "50",
                classId: eCharacterClass.Cleric,
                isMe: false,
                realm: 1,
              },
            },
          ],
        },
        {
          dbRole: {
            id: "preview-role-speed",
            postingId: "preview-rvr-1",
            role: "Speed",
            countNeeded: 1,
          },
          joinRequests: [],
        },
        {
          dbRole: {
            id: "preview-role-caster",
            postingId: "preview-rvr-1",
            role: "Caster",
            countNeeded: 2,
          },
          joinRequests: [
            {
              id: "preview-request-caster-1",
              isPending: false,
              isAccepted: true,
              character: {
                id: "preview-char-selene",
                name: "Selene",
                level: "50",
                classId: eCharacterClass.Sorcerer,
                isMe: false,
                realm: 1,
              },
            },
          ],
        },
      ],
      minLevel: 45,
      maxLevel: 50,
      autosplitCoins: true,
      autosplitLoot: true,
      createdAt,
      expiresAt: minutesFromNow(120),
      startTime: minutesFromNow(15),
      realm: 1,
      currentSize: 4,
      isFull: false,
      isOnline: true,
      ageInMinutes: 12,
      minutesUntilExpiration: 88,
      formattedAge: "12m ago",
      formattedTimeUntil: "15m",
      ageColor: "green",
      pendingRequestCount: 1,
      isOwnPosting: true,
      groupMembers: [
        {
          id: "char-preview-me",
          name: "Aldric",
          level: "50",
          classId: eCharacterClass.Paladin,
          isMe: true,
          realm: 1,
        },
        {
          id: "preview-char-brom",
          name: "Brom",
          level: "50",
          classId: eCharacterClass.Armsman,
          isMe: false,
          realm: 1,
        },
        {
          id: "preview-char-selene",
          name: "Selene",
          level: "50",
          classId: eCharacterClass.Sorcerer,
          isMe: false,
          realm: 1,
        },
      ],
    },
    {
      postingId: "preview-pve-1",
      creatorCharacterId: "preview-char-nyra",
      creatorName: "Nyra",
      activityType: "Darkness Falls",
      groupSize: "XP Group",
      objective:
        "Fast seals run and roaming pulls. Need tank and one extra DPS.",
      neededRoles: [
        {
          dbRole: {
            id: "preview-role-tank",
            postingId: "preview-pve-1",
            role: "Tank",
            countNeeded: 1,
          },
          joinRequests: [
            {
              id: "preview-request-me",
              isPending: true,
              isAccepted: false,
              character: {
                id: "preview-char-you-2",
                name: "Aldric Alt",
                level: "47",
                classId: eCharacterClass.Paladin,
                isMe: true,
                realm: 1,
              },
            },
          ],
        },
        {
          dbRole: {
            id: "preview-role-dps",
            postingId: "preview-pve-1",
            role: "DPS",
            countNeeded: 2,
          },
          joinRequests: [],
        },
      ],
      minLevel: 40,
      maxLevel: 50,
      autosplitCoins: true,
      autosplitLoot: false,
      createdAt: minutesFromNow(-34),
      expiresAt: minutesFromNow(180),
      startTime: minutesFromNow(45),
      realm: 1,
      currentSize: 3,
      isFull: false,
      isOnline: true,
      ageInMinutes: 34,
      minutesUntilExpiration: 146,
      formattedAge: "34m ago",
      formattedTimeUntil: "45m",
      ageColor: "yellow",
      pendingRequestCount: 1,
      isOwnPosting: false,
      groupMembers: [
        {
          id: "preview-char-nyra",
          name: "Nyra",
          level: "50",
          classId: eCharacterClass.Cleric,
          isMe: false,
          realm: 1,
        },
        {
          id: "preview-char-cassian",
          name: "Cassian",
          level: "49",
          classId: eCharacterClass.Wizard,
          isMe: false,
          realm: 1,
        },
      ],
    },
    {
      postingId: "preview-hib-1",
      creatorCharacterId: "preview-char-brialla",
      creatorName: "Brialla",
      activityType: "Dragon Raid",
      groupSize: "Battlegroup Core",
      objective:
        "Organizing supports and bomb teams early. Looking for speed, heals, and bomb casters.",
      neededRoles: [
        {
          dbRole: {
            id: "preview-role-bomb",
            postingId: "preview-hib-1",
            role: "Bomb",
            countNeeded: 2,
          },
          joinRequests: [],
        },
        {
          dbRole: {
            id: "preview-role-heals-2",
            postingId: "preview-hib-1",
            role: "Heals",
            countNeeded: 1,
          },
          joinRequests: [],
        },
        {
          dbRole: {
            id: "preview-role-speed-2",
            postingId: "preview-hib-1",
            role: "Speed",
            countNeeded: 1,
          },
          joinRequests: [],
        },
      ],
      minLevel: 50,
      maxLevel: 50,
      autosplitCoins: false,
      autosplitLoot: true,
      createdAt: minutesFromNow(-95),
      expiresAt: minutesFromNow(260),
      startTime: new Date(
        now.getFullYear(),
        now.getMonth(),
        now.getDate() + 1,
        20,
        0,
        0,
        0,
      ).toISOString(),
      realm: 3,
      currentSize: 5,
      isFull: false,
      isOnline: true,
      ageInMinutes: 95,
      minutesUntilExpiration: 210,
      formattedAge: "1h 35m ago",
      formattedTimeUntil: "1h 30m",
      ageColor: "red",
      pendingRequestCount: 0,
      isOwnPosting: false,
      groupMembers: [
        {
          id: "preview-char-brialla",
          name: "Brialla",
          level: "50",
          classId: eCharacterClass.Bard,
          isMe: false,
          realm: 3,
        },
        {
          id: "preview-char-eloran",
          name: "Eloran",
          level: "50",
          classId: eCharacterClass.Druid,
          isMe: false,
          realm: 3,
        },
        {
          id: "preview-char-fiach",
          name: "Fiach",
          level: "50",
          classId: eCharacterClass.Hero,
          isMe: false,
          realm: 3,
        },
      ],
    },
  ];
};

const buildSearchIndex = (posting: ActivePosting) =>
  [
    posting.creatorName,
    posting.activityType,
    posting.groupSize,
    posting.objective,
    posting.neededRoles.map((role) => getRoleLabel(role.dbRole.role)).join(" "),
    posting.groupMembers.map((member) => member.name).join(" "),
  ]
    .join(" ")
    .toLowerCase();

const getOpenSlotCount = (posting: ActivePosting) =>
  Math.max(
    0,
    calculatePostingMaxSize(posting) -
      calculatePostingAcceptedGroupSize(posting),
  );

const isPostingExpired = (posting: ActivePosting) => {
  if (typeof posting.minutesUntilExpiration === "number") {
    return posting.minutesUntilExpiration <= 0;
  }

  const expiresAt = parseLfgApiDate(posting.expiresAt);
  if (!expiresAt) {
    return false;
  }

  return expiresAt.getTime() <= Date.now();
};

const getNeededRoleText = (posting: ActivePosting) => {
  const openRoles = posting.neededRoles
    .filter(
      (role) =>
        role.dbRole.countNeeded >
        role.joinRequests.filter((request) => request.isAccepted).length,
    )
    .flatMap((role) =>
      Array.from(
        {
          length:
            role.dbRole.countNeeded -
            role.joinRequests.filter((request) => request.isAccepted).length,
        },
        () => getRoleLabel(role.dbRole.role),
      ),
    );

  if (openRoles.length === 0) {
    return "Group full";
  }

  const uniqueRoles = Array.from(new Set(openRoles));
  if (uniqueRoles.length <= 2) {
    return `Needs ${uniqueRoles.join(", ").toLowerCase()}`;
  }

  return `${openRoles.length} slots open`;
};

const getListingToneClass = (posting: ActivePosting) => {
  const openSlots = getOpenSlotCount(posting);
  if (openSlots === 0) {
    return "text-slate-300";
  }

  if (openSlots === 1 || posting.pendingRequestCount > 0) {
    return "text-slate-200";
  }

  return "text-green-300";
};

function SectionTitle({
  title,
  description,
  action,
}: {
  title: string;
  description?: string;
  action?: React.ReactNode;
}) {
  return (
    <div className="flex items-start justify-between gap-4">
      <div className="text-left">
        <div className="text-lg ysabeauBold text-white">{title}</div>
        {description && (
          <div className="lfg-mini-label mt-1">{description}</div>
        )}
      </div>
      {action}
    </div>
  );
}

function PostingListCard({
  posting,
  selected,
  onSelect,
}: {
  posting: ActivePosting;
  selected: boolean;
  onSelect: () => void;
}) {
  const scheduled = isScheduledPosting(posting);

  return (
    <button
      onClick={onSelect}
      className={`w-full text-left lfg-panel lfg-reference-row transition-colors ${
        selected
          ? "is-selected border-slate-300/40 bg-slate-700/15"
          : "hover:border-slate-300/25"
      }`}
    >
      <div className="flex justify-between items-start gap-3">
        <div>
          <div className="font-bold text-white">{posting.creatorName}</div>
          <div className="text-xs text-neutral-400">
            {getActivityLabel(posting)} - {posting.groupSize}
          </div>
        </div>
        <div className="text-right">
          <div className="text-sm text-white">
            {calculatePostingAcceptedGroupSize(posting)}/
            {calculatePostingMaxSize(posting)}
          </div>
          <div className={`text-[11px] ${getAgeColorClass(posting.ageColor)}`}>
            {posting.startTime
              ? `Starts in ${posting.formattedTimeUntil}`
              : posting.formattedAge}
          </div>
        </div>
      </div>

      {posting.objective && (
        <div className="text-sm text-neutral-100 mt-2 line-clamp-2">
          {posting.objective}
        </div>
      )}

      <div className="flex flex-wrap gap-1 mt-3">
        {isServerEventPosting(posting) && (
          <span className="lfg-chip lfg-chip-highlight">Server Event</span>
        )}
        {posting.neededRoles.map((role) => (
          <span key={role.dbRole.id} className="lfg-chip">
            {role.dbRole.countNeeded > 1 ? `${role.dbRole.countNeeded}x ` : ""}
            {getRoleLabel(role.dbRole.role)}
          </span>
        ))}
      </div>

      <div className="mt-3 flex items-center justify-between text-[11px] text-neutral-400">
        <span>
          Lvl {posting.minLevel}-{posting.maxLevel}
        </span>
        {posting.pendingRequestCount > 0 && (
          <span className="text-slate-300">
            {posting.pendingRequestCount} pending
          </span>
        )}
      </div>
    </button>
  );
}

function ListingBoardRow({
  posting,
  onSelect,
}: {
  posting: ActivePosting;
  onSelect: () => void;
}) {
  const scheduled = isScheduledPosting(posting);

  return (
    <button
      onClick={onSelect}
      className="w-full text-left lfg-panel lfg-reference-row lfg-reference-row-interactive transition-colors"
    >
      <div className="lfg-reference-crest">
        <img
          src={getListingBadge(posting)}
          alt={posting.creatorName}
          className="w-full h-full object-cover object-top scale-150"
        />
      </div>

      <div className="min-w-0 lfg-reference-main">
        <div className="text-[15px] text-white ysabeauBold leading-tight">
          {posting.creatorName}'s Group
        </div>
        <div className="text-[12px] text-neutral-300 mt-1">
          {getActivityLabel(posting)} - {posting.groupSize}
        </div>
        {posting.objective && (
          <div className="text-[11px] text-neutral-400 mt-1 line-clamp-1">
            {posting.objective}
          </div>
        )}
      </div>

      <div className="lfg-reference-size">
        <span className="lfg-reference-meta-icon">👥</span>
        {calculatePostingAcceptedGroupSize(posting)}/
        {calculatePostingMaxSize(posting)}
      </div>

      <div className="lfg-reference-meta">
        Lvl {posting.minLevel}-{posting.maxLevel}
      </div>

      <div className={`lfg-reference-status ${getListingToneClass(posting)}`}>
        {getNeededRoleText(posting)}
        <div className="text-[10px] text-neutral-500 mt-1">
          {scheduled
            ? formatRelativeStartTime(posting.startTime)
            : posting.formattedAge}
        </div>
      </div>

      <div className="lfg-reference-action-cell">
        {isServerEventPosting(posting)
          ? "Event"
          : scheduled
            ? "Reserve"
            : "Join"}
      </div>
    </button>
  );
}

function UpcomingPostingCard({
  posting,
  onSelect,
}: {
  posting: ActivePosting;
  onSelect: () => void;
}) {
  return (
    <button onClick={onSelect} className="lfg-upcoming-card">
      <div className="lfg-upcoming-time">
        {formatCompactStartTime(posting.startTime)}
      </div>
      <div className="lfg-upcoming-title">{getActivityLabel(posting)}</div>
      <div className="lfg-upcoming-meta">
        {posting.creatorName} • {calculatePostingAcceptedGroupSize(posting)}/
        {calculatePostingMaxSize(posting)}
      </div>
      <div className="lfg-upcoming-need">{getNeededRoleText(posting)}</div>
    </button>
  );
}

function ListingSection({
  title,
  description,
  postings,
  onSelect,
}: {
  title: string;
  description?: string;
  postings: ActivePosting[];
  onSelect: (postingId: string) => void;
}) {
  if (postings.length === 0) {
    return null;
  }

  return (
    <div className="lfg-listing-section">
      <div className="lfg-listing-section-header">
        <div>
          <div className="lfg-listing-section-title">{title}</div>
          {description && (
            <div className="lfg-listing-section-description">{description}</div>
          )}
        </div>
        <div className="lfg-listing-section-count">
          {postings.length} listing{postings.length === 1 ? "" : "s"}
        </div>
      </div>
      <div className="space-y-1">
        {postings.map((posting) => (
          <ListingBoardRow
            key={posting.postingId}
            posting={posting}
            onSelect={() => onSelect(posting.postingId)}
          />
        ))}
      </div>
    </div>
  );
}

function EmptyListingsState({
  totalListings,
  hasFilters,
  onClearFilters,
  onCreateListing,
}: {
  totalListings: number;
  hasFilters: boolean;
  onClearFilters: () => void;
  onCreateListing: () => void;
}) {
  return (
    <div className="h-[245px] overflow-hidden border border-neutral-700/80 bg-[linear-gradient(180deg,rgba(17,18,20,0.95)_0%,rgba(8,9,11,0.98)_100%)] shadow-[inset_0_1px_0_rgba(255,255,255,0.05),inset_0_-1px_0_rgba(0,0,0,0.9)]">
      <div className="relative h-full p-5">
        <div className="absolute inset-x-5 top-4 h-px bg-gradient-to-r from-transparent via-slate-400/24 to-transparent" />
        <div className="absolute inset-x-5 bottom-4 h-px bg-gradient-to-r from-transparent via-black/90 to-transparent" />

        <div className="grid h-full grid-cols-[112px_minmax(0,1fr)_180px] items-stretch gap-5">
          <div className="flex items-center justify-center border border-neutral-700/80 bg-[linear-gradient(180deg,rgba(39,39,42,0.44)_0%,rgba(5,5,6,0.8)_100%)] shadow-[inset_0_0_18px_rgba(0,0,0,0.7)]">
            <div className="text-center">
              <div className="text-[30px] ysabeauBold leading-none text-neutral-100">
                LFG
              </div>
              <div className="mt-2 text-[10px] font-bold uppercase text-slate-400">
                Board
              </div>
            </div>
          </div>

          <div className="flex min-w-0 flex-col justify-center text-left">
            <div className="text-[11px] font-bold uppercase text-slate-300">
              Recruitment Board
            </div>
            <div className="mt-2 text-[28px] ysabeauBold leading-none text-white">
              {hasFilters ? "No notices match." : "The board is quiet."}
            </div>
            <div className="mt-4 max-w-[500px] text-sm leading-5 text-neutral-400">
              {hasFilters
                ? totalListings > 0
                  ? "There are notices here, but the current filters have tucked them away."
                  : "No one is recruiting right now. You can post the first call."
                : "No one is recruiting right now. Post a call for allies and it will appear here for your realm."}
            </div>

            <div className="mt-5 flex flex-wrap gap-2">
              {["Leveling", "RvR", "Raids"].map((label) => (
                <span
                  key={label}
                  className="border border-neutral-700/70 bg-black/25 px-3 py-1 text-[11px] uppercase text-neutral-300"
                >
                  {label}
                </span>
              ))}
            </div>
          </div>

          <div className="flex flex-col justify-center gap-2 border-l border-neutral-800/90 pl-5">
            {hasFilters && (
              <button
                type="button"
                onClick={onClearFilters}
                className="h-9 border border-slate-500/35 bg-slate-800/60 px-4 text-[11px] font-bold uppercase text-slate-100 transition-colors hover:border-slate-300/50 hover:bg-slate-700/70"
              >
                Show Notices
              </button>
            )}
            <button
              type="button"
              onClick={onCreateListing}
              className="h-9 border border-neutral-600/80 bg-black/35 px-4 text-[11px] font-bold uppercase text-neutral-200 transition-colors hover:border-slate-400/40 hover:text-white"
            >
              Create Listing
            </button>
          </div>
        </div>
      </div>
    </div>
  );
}

function LFGWindow({ playerInfo, authStatus }: Props) {
  const [searchParams, setSearchParams] = useSearchParams();
  const [showForm, setShowForm] = useState(false);
  const [selectedPostingId, setSelectedPostingId] = useState(
    searchParams.get("posting") || readPostingIdFromWindowExtraData(),
  );
  const [searchQuery, setSearchQuery] = useState("");
  const [activityFilter, setActivityFilter] = useState("All");
  const [roleFilter, setRoleFilter] = useState("All");
  const [timingFilter, setTimingFilter] = useState("All");
  const [onlyNeedPlayers, setOnlyNeedPlayers] = useState(true);

  const [formData, setFormData] = useState<CreateLFGPostingDto>({
    activityType: eLFGActivityType.PvELeveling,
    objective: "",
    neededRoles: [],
    minLevel: 1,
    maxLevel: 50,
    autosplitCoins: true,
    autosplitLoot: true,
    enrollInAutogroup: false,
    groupingMode: "roles",
    maxGroupSize: 8,
  });

  const [error, setError] = useState("");
  const [joinError, setJoinError] = useState("");
  const [joinNotice, setJoinNotice] = useState("");
  const [isSubmitting, setIsSubmitting] = useState(false);
  const [managingRequest, setManagingRequest] = useState<string | null>(null);
  const [requestingRole, setRequestingRole] =
    useState<ActivePostingNeededRole | null>(null);
  const [showCharacterModal, setShowCharacterModal] = useState(false);
  const [selectedRoleForRequest, setSelectedRoleForRequest] =
    useState<ActivePostingNeededRole | null>(null);
  const [showTransferModal, setShowTransferModal] = useState(false);
  const [transferSearchQuery, setTransferSearchQuery] = useState("");
  const [transferSearchResults, setTransferSearchResults] = useState<any[]>([]);
  const [isSearchingTransfer, setIsSearchingTransfer] = useState(false);
  const [isTransferring, setIsTransferring] = useState(false);
  const [activeMemberMenuId, setActiveMemberMenuId] = useState<string | null>(
    null,
  );
  const [isRemovingMember, setIsRemovingMember] = useState(false);
  const [showEditModal, setShowEditModal] = useState(false);
  const [isUpdating, setIsUpdating] = useState(false);

  useEffect(() => {
    const handleClickOutside = () => setActiveMemberMenuId(null);
    if (activeMemberMenuId) {
      document.addEventListener("click", handleClickOutside);
    }
    return () => document.removeEventListener("click", handleClickOutside);
  }, [activeMemberMenuId]);

  useEffect(() => {
    const applyWindowExtraData = (event?: Event) => {
      const eventPostingId =
        event instanceof CustomEvent &&
        typeof event.detail?.postingId === "string"
          ? event.detail.postingId
          : event instanceof CustomEvent &&
              typeof event.detail?.payload?.postingId === "string"
            ? event.detail.payload.postingId
            : "";
      const postingId = eventPostingId || readPostingIdFromWindowExtraData();
      if (postingId) {
        setShowForm(false);
        setSelectedPostingId(postingId);
      }
    };

    applyWindowExtraData();
    window.addEventListener("btui-window-extra-data", applyWindowExtraData);
    return () =>
      window.removeEventListener(
        "btui-window-extra-data",
        applyWindowExtraData,
      );
  }, []);

  useEffect(() => {
    setJoinError("");
    setJoinNotice("");
  }, [selectedPostingId]);

  useEffect(() => {
    const nextSearchParams = new URLSearchParams(searchParams);
    if (selectedPostingId) {
      nextSearchParams.set("posting", selectedPostingId);
    } else {
      nextSearchParams.delete("posting");
    }
    if (nextSearchParams.toString() !== searchParams.toString()) {
      setSearchParams(nextSearchParams, { replace: true });
    }
  }, [searchParams, selectedPostingId, setSearchParams]);

  const fetchActivePostings = async (): Promise<ActivePostingsResponse> => {
    return {
      success: false,
      count: 0,
      realm: 0,
      postings: [],
    };
    /*
    if (!playerInfo) {
      return {
        success: false,
        count: 0,
        realm: 0,
        postings: [],
      };
    }

    try {
      const response: any = await httpGet("lfg/active-postings");
      return response;
    } catch (_err) {
      return {
        success: false,
        count: 0,
        realm: 0,
        postings: [],
      };
    }*/
  };

  const {
    data: activePostings,
    refetch: refetchPostings,
    isLoading,
  } = useQuery({
    queryKey: ["lfg-active-postings"],
    queryFn: fetchActivePostings,
    enabled: authStatus === AuthStatus.Valid,
    refetchInterval: 30000,
    staleTime: 15000,
  });

  const shouldUsePreviewData =
    (searchParams.get("mock") === "1" || searchParams.get("preview") === "1") &&
    (!activePostings?.postings || activePostings.postings.length === 0);

  const previewPostings = useMemo(() => createPreviewPostings(), []);

  const displayPostings = shouldUsePreviewData
    ? {
        success: true,
        count: previewPostings.length,
        realm: previewPostings[0]?.realm || 0,
        postings: previewPostings,
      }
    : activePostings;

  const activePostingsOnly = useMemo(
    () =>
      (displayPostings?.postings || []).filter(
        (posting) => !isPostingExpired(posting),
      ),
    [displayPostings],
  );

  const filteredPostings = useMemo(() => {
    const postings = activePostingsOnly;
    const query = searchQuery.trim().toLowerCase();
    const filtered = postings.filter((posting) => {
      if (query && !buildSearchIndex(posting).includes(query)) {
        return false;
      }

      if (activityFilter !== "All" && posting.activityType !== activityFilter) {
        return false;
      }

      if (
        roleFilter !== "All" &&
        !posting.neededRoles.some(
          (role) => getRoleLabel(role.dbRole.role) === roleFilter,
        )
      ) {
        return false;
      }

      if (timingFilter === "Now" && isScheduledPosting(posting)) {
        return false;
      }

      if (timingFilter === "Upcoming" && !isScheduledPosting(posting)) {
        return false;
      }

      if (onlyNeedPlayers && getOpenSlotCount(posting) <= 0) {
        return false;
      }

      return true;
    });

    return sortPostingsForDiscovery(filtered);
  }, [
    activityFilter,
    activePostingsOnly,
    onlyNeedPlayers,
    roleFilter,
    searchQuery,
    timingFilter,
  ]);

  const activityOptions = useMemo(
    () =>
      ["All"].concat(
        Array.from(
          new Set(activePostingsOnly.map((posting) => posting.activityType)),
        ),
      ),
    [activePostingsOnly],
  );

  const roleOptions = useMemo(
    () =>
      ["All"].concat(
        Array.from(
          new Set(
            activePostingsOnly.flatMap((posting) =>
              posting.neededRoles.map((role) => getRoleLabel(role.dbRole.role)),
            ),
          ),
        ),
      ),
    [activePostingsOnly],
  );

  const upcomingPostings = useMemo(
    () =>
      sortPostingsForDiscovery(
        activePostingsOnly.filter(
          (posting) =>
            isScheduledPosting(posting) && getOpenSlotCount(posting) > 0,
        ),
      ).slice(0, 4),
    [activePostingsOnly],
  );

  const formingNowCount = activePostingsOnly.filter(
    (posting) => !isScheduledPosting(posting) && getOpenSlotCount(posting) > 0,
  ).length;

  const filteredFormingNowPostings = filteredPostings.filter(
    (posting) => !isScheduledPosting(posting),
  );
  const filteredUpcomingPostings = filteredPostings.filter((posting) =>
    isScheduledPosting(posting),
  );
  const hasListingFilters =
    searchQuery.trim().length > 0 ||
    activityFilter !== "All" ||
    roleFilter !== "All" ||
    timingFilter !== "All" ||
    onlyNeedPlayers;

  const selectedPosting = activePostingsOnly.find(
    (posting) => posting.postingId === selectedPostingId,
  );

  const pendingRequests = selectedPosting?.neededRoles?.flatMap((role) =>
    role.joinRequests.filter((request) => request.isPending),
  );
  const myPendingRequests = selectedPosting?.neededRoles?.flatMap((role) =>
    role.joinRequests.filter(
      (request) => request.isPending && request.character?.isMe,
    ),
  );
  const myAcceptedRequests = selectedPosting?.neededRoles?.flatMap((role) =>
    role.joinRequests.filter(
      (request) => request.isAccepted && request.character?.isMe,
    ),
  );
  const rolesWithPendingRequests = selectedPosting?.neededRoles?.filter(
    (role) =>
      role.joinRequests.filter((request) => request.isPending).length > 0,
  );

  const resetForm = () => {
    setFormData({
      activityType: eLFGActivityType.PvELeveling,
      objective: "",
      neededRoles: [],
      minLevel: 1,
      maxLevel: 50,
      autosplitCoins: true,
      autosplitLoot: true,
      enrollInAutogroup: false,
      startTime: undefined,
      characterId: undefined,
      groupingMode: "roles",
      maxGroupSize: 8,
    });
  };

  const handleSubmit = async () => {
    if (!formData.characterId) {
      setError("Please select a character");
      return;
    }

    const validRoles = formData.neededRoles.filter(
      (role) => role.countNeeded > 0,
    );

    if (formData.startTime) {
      const startDate = new Date(formData.startTime);
      const now = new Date();
      const oneYearFromNow = new Date();
      oneYearFromNow.setFullYear(oneYearFromNow.getFullYear() + 1);

      if (startDate < now) {
        setError("Start time cannot be in the past");
        return;
      }

      if (startDate > oneYearFromNow) {
        setError("Start time cannot be more than a year in the future");
        return;
      }
    }

    setError("");
    setIsSubmitting(true);

    try {
      const payload: CreateLFGPostingDto = {
        ...formData,
        neededRoles: validRoles,
      };
      const response: any = await httpPost("lfg/create-posting", payload);
      if (response.success) {
        setShowForm(false);
        resetForm();
        await refetchPostings();
      } else {
        setError(response.error || "Failed to create posting");
      }
    } catch (_err) {
      setError("Failed to create posting. Please try again.");
    } finally {
      setIsSubmitting(false);
    }
  };

  const handleManageRequest = async (
    postingId: string,
    requestId: string,
    action: "accept" | "reject",
  ) => {
    setManagingRequest(requestId);
    try {
      const response: any = await httpPost("lfg/manage-request", {
        postingId,
        requestId,
        action,
      });
      if (response.success) {
        await refetchPostings();
      }
    } finally {
      setManagingRequest(null);
    }
  };

  const handleWithdrawRequest = async (
    postingId: string,
    requestId: string,
  ) => {
    setManagingRequest(requestId);
    setJoinError("");
    setJoinNotice("");
    try {
      const response: any = await httpPost("lfg/withdraw-request", {
        postingId,
        requestId,
      });
      if (response.success) {
        setJoinNotice(response.message || "Your LFG request was removed.");
        await refetchPostings();
      } else {
        setJoinError(response.error || "Unable to leave this LFG posting.");
      }
    } catch (_err) {
      setJoinError("Unable to reach the LFG service. Try again in a moment.");
    } finally {
      setManagingRequest(null);
    }
  };

  const handleRequestToJoin = async (
    postingId: string,
    role: ActivePostingNeededRole,
    characterId: string,
  ) => {
    setRequestingRole(role);
    setJoinError("");
    setJoinNotice("");
    setShowCharacterModal(false);
    try {
      const response: any = await httpPost("lfg/request-to-join-role", {
        postingId,
        roleId: role.dbRole.id,
        characterId,
      });
      if (response.success) {
        setJoinNotice(response.message || "You have joined this LFG posting.");
        await refetchPostings();
      } else {
        setJoinError(response.error || "Unable to join this LFG posting.");
      }
    } catch (_err) {
      setJoinError("Unable to reach the LFG service. Try again in a moment.");
    } finally {
      setRequestingRole(null);
    }
  };

  const handleSearchTransfer = async () => {
    if (transferSearchQuery.length < 3) {
      return;
    }
    setIsSearchingTransfer(true);
    try {
      const response: any = await httpGet(
        `lfg/search-character?name=${encodeURIComponent(
          transferSearchQuery.trim(),
        )}`,
      );
      if (response.success) {
        setTransferSearchResults(response.results);
      } else {
        setTransferSearchResults([]);
      }
    } catch (_err) {
      setTransferSearchResults([]);
    } finally {
      setIsSearchingTransfer(false);
    }
  };

  const handleTransferOwnership = async (newOwnerId: string) => {
    if (!selectedPosting) {
      return;
    }
    setIsTransferring(true);
    try {
      const response: any = await httpPost("lfg/transfer-ownership", {
        postingId: selectedPosting.postingId,
        newOwnerCharacterId: newOwnerId,
      });
      if (response.success) {
        setShowTransferModal(false);
        setSelectedPostingId("");
        await refetchPostings();
      }
    } finally {
      setIsTransferring(false);
    }
  };

  const handleRemoveMember = async (characterId: string) => {
    if (!selectedPosting) {
      return;
    }
    setIsRemovingMember(true);
    try {
      const response: any = await httpPost("lfg/remove-member", {
        postingId: selectedPosting.postingId,
        characterId,
      });
      if (response.success) {
        setActiveMemberMenuId(null);
        await refetchPostings();
      }
    } finally {
      setIsRemovingMember(false);
    }
  };

  const handleUpdatePosting = async () => {
    setError("");
    setIsUpdating(true);
    try {
      const response: any = await httpPost("lfg/update-posting", {
        ...formData,
        postingId: selectedPosting?.postingId,
      });
      if (response.success) {
        setShowEditModal(false);
        await refetchPostings();
      } else {
        setError(response.error || "Failed to update posting");
      }
    } catch (_err) {
      setError("Failed to update posting. Please try again.");
    } finally {
      setIsUpdating(false);
    }
  };

  const openEditModal = () => {
    if (!selectedPosting) {
      return;
    }

    setFormData({
      activityType:
        eLFGActivityType[
          selectedPosting.activityType as keyof typeof eLFGActivityType
        ] || eLFGActivityType.RvR,
      objective: selectedPosting.objective,
      neededRoles: selectedPosting.neededRoles.map((role) => ({
        id: role.dbRole.id,
        role: role.dbRole.role,
        countNeeded: role.dbRole.countNeeded,
      })),
      minLevel: selectedPosting.minLevel,
      maxLevel: selectedPosting.maxLevel,
      autosplitCoins: selectedPosting.autosplitCoins,
      autosplitLoot: selectedPosting.autosplitLoot,
      enrollInAutogroup: false,
      startTime: selectedPosting.startTime,
      characterId: selectedPosting.creatorCharacterId,
    });

    setShowEditModal(true);
  };

  const openCharacterSelectionModal = (role: ActivePostingNeededRole) => {
    setJoinError("");
    setJoinNotice("");
    setSelectedRoleForRequest(role);
    setShowCharacterModal(true);
  };

  const clearListingFilters = () => {
    setSearchQuery("");
    setActivityFilter("All");
    setRoleFilter("All");
    setTimingFilter("All");
    setOnlyNeedPlayers(false);
  };

  const isEditorMode = showForm || showEditModal;
  const isDetailView = Boolean(selectedPosting) && !isEditorMode;

  return (
    <div className="w-full h-full flex flex-col lfg-window-shell">
      {isEditorMode ? (
        <div className="px-5 pt-4 pb-3 border-b border-neutral-700/50 lfg-topbar">
          <div className="flex items-center justify-between gap-4">
            <div className="text-left">
              <div className="text-[18px] ysabeauBold text-white">
                {showEditModal ? "Edit Group Listing" : "Create Group Listing"}
              </div>
            </div>

            <div className="flex items-center gap-2">
              <BTIconTextButton
                icon={<FaSyncAlt className={isLoading ? "animate-spin" : ""} />}
                onClick={() => refetchPostings()}
              >
                Refresh
              </BTIconTextButton>
              <button
                onClick={() => {
                  setShowForm(false);
                  setShowEditModal(false);
                  setError("");
                  if (!selectedPostingId) {
                    resetForm();
                  }
                }}
                className="lfg-toolbar-button"
              >
                Back
              </button>
            </div>
          </div>
        </div>
      ) : isDetailView ? (
        <div className="px-5 pt-3 pb-2 border-b border-neutral-700/50 lfg-topbar">
          <div className="flex items-center justify-between gap-4">
            <div className="text-left min-w-0">
              <div className="text-[18px] ysabeauBold text-white truncate">
                {selectedPosting?.creatorName}&apos;s Group
              </div>
              <div className="text-xs text-neutral-400 truncate">
                {selectedPosting?.activityType} • {selectedPosting?.groupSize}
              </div>
            </div>

            <div className="flex items-center gap-2">
              <BTIconTextButton
                icon={<FaSyncAlt className={isLoading ? "animate-spin" : ""} />}
                onClick={() => refetchPostings()}
              >
                Refresh
              </BTIconTextButton>
              <button
                onClick={() => setSelectedPostingId("")}
                className="lfg-toolbar-button"
              >
                Back To Listings
              </button>
            </div>
          </div>
        </div>
      ) : (
        <div className="px-5 pt-1 pb-0 border-b border-neutral-700/50 lfg-topbar">
          <div className="lfg-reference-header">
            <div className="lfg-reference-title-row">
              <div className="text-left">
                <div className="whitespace-nowrap text-xl ysabeauBold leading-none">
                  Looking For Group
                </div>
              </div>
            </div>

            <div className="ml-auto flex items-center gap-2">
              <button
                onClick={() => setShowForm(true)}
                className="lfg-reference-primary"
              >
                <span className="lfg-reference-plus">+</span>
                Create Listing
              </button>
              <BTIconTextButton
                icon={<FaSyncAlt className={isLoading ? "animate-spin" : ""} />}
                onClick={() => refetchPostings()}
              >
                Refresh
              </BTIconTextButton>
            </div>
          </div>

          <div className="lfg-reference-tabs lfg-reference-tabs-static">
            <div className="lfg-reference-tab active">Listings</div>
            <div className="ml-auto flex items-center text-xs text-neutral-500 px-1">
              {shouldUsePreviewData ? (
                <span className="lfg-reference-preview">Preview Data</span>
              ) : (
                <span>{activePostingsOnly.length} active listings</span>
              )}
            </div>
          </div>
        </div>
      )}

      <div className="flex-1 min-h-0 overflow-hidden">
        {showEditModal && (
          <div className="h-full p-5">
            <div className="lfg-panel h-full min-h-0 flex flex-col overflow-hidden">
              <div className="px-5 py-4 border-b border-neutral-700/50 flex items-center justify-between">
                <div className="text-left">
                  <div className="text-lg ysabeauBold text-white">
                    Edit Posting
                  </div>
                </div>
                <button
                  onClick={() => setShowEditModal(false)}
                  className="text-neutral-300 hover:text-white"
                >
                  Close
                </button>
              </div>
              <LFGForm
                formData={formData}
                setFormData={setFormData}
                error={error}
                setError={setError}
                isSubmitting={isUpdating}
                onSubmit={handleUpdatePosting}
                onCancel={() => setShowEditModal(false)}
                playerInfo={playerInfo}
                submitLabel="Save Changes"
              />
            </div>
          </div>
        )}

        {!showEditModal &&
          (showForm ? (
            <div className="h-full p-5">
              <div className="lfg-panel h-full min-h-0 flex flex-col overflow-hidden">
                <LFGCreateFlow
                  formData={formData}
                  setFormData={setFormData}
                  error={error}
                  setError={setError}
                  isSubmitting={isSubmitting}
                  onSubmit={handleSubmit}
                  onCancel={() => {
                    setShowForm(false);
                    setError("");
                    resetForm();
                  }}
                  playerInfo={playerInfo}
                />
              </div>
            </div>
          ) : isDetailView ? (
            <div className="h-full p-5 overflow-y-auto">
              <div className="lfg-panel lfg-hero-panel min-h-0 overflow-y-auto p-4">
                {selectedPosting ? (
                  <div className="lfg-detail-shell">
                    <div className="lfg-detail-hero">
                      <div className="lfg-detail-identity">
                        <div className="lfg-kicker">
                          {getActivityLabel(selectedPosting)} party
                        </div>
                        <div className="lfg-detail-title-row">
                          <div className="lfg-detail-title">
                            {selectedPosting.creatorName}
                          </div>
                          {selectedPosting.isOwnPosting && (
                            <span className="lfg-chip lfg-chip-highlight">
                              Your Posting
                            </span>
                          )}
                          {isServerEventPosting(selectedPosting) && (
                            <span className="lfg-chip lfg-chip-highlight">
                              Server Event
                            </span>
                          )}
                        </div>
                        <div className="lfg-detail-subtitle">
                          {getActivityLabel(selectedPosting)} -{" "}
                          {selectedPosting.groupSize}
                        </div>
                        <div className="lfg-detail-objective">
                          {selectedPosting.objective || "No objective set."}
                        </div>
                      </div>

                      <div className="lfg-detail-facts">
                        <div className="lfg-detail-fact">
                          <span>Party</span>
                          <strong>
                            {calculatePostingAcceptedGroupSize(selectedPosting)}
                            /{calculatePostingMaxSize(selectedPosting)}
                          </strong>
                          <small>
                            {selectedPosting.groupMembers.length} member
                            {selectedPosting.groupMembers.length === 1
                              ? ""
                              : "s"}
                          </small>
                        </div>
                        <div className="lfg-detail-fact">
                          <span>Level</span>
                          <strong>
                            {selectedPosting.minLevel}-
                            {selectedPosting.maxLevel}
                          </strong>
                          <small>{getRealmName(selectedPosting.realm)}</small>
                        </div>
                        <div className="lfg-detail-fact">
                          <span>Queue</span>
                          <strong>
                            {selectedPosting.pendingRequestCount || 0}
                          </strong>
                          <small>pending</small>
                        </div>
                      </div>
                    </div>

                    <div className="lfg-detail-tags">
                      <span className="lfg-chip">
                        Realm: {getRealmName(selectedPosting.realm)}
                      </span>
                      <span className="lfg-chip">
                        Level {selectedPosting.minLevel}-
                        {selectedPosting.maxLevel}
                      </span>
                      <span className="lfg-chip">
                        {selectedPosting.autosplitCoins
                          ? "Coin Split On"
                          : "Coin Split Off"}
                      </span>
                      <span className="lfg-chip">
                        {selectedPosting.autosplitLoot
                          ? "Loot Split On"
                          : "Loot Split Off"}
                      </span>
                    </div>

                    <div className="lfg-detail-grid">
                      <div className="lfg-detail-main">
                        <div className="lfg-subpanel p-4">
                          <SectionTitle
                            title="Needed Roles"
                            description="Open slots"
                          />
                          <div className="lfg-detail-role-list">
                            {selectedPosting.neededRoles.map((role) => (
                              <div
                                key={role.dbRole.id}
                                className="lfg-detail-role-row"
                              >
                                <span>{getRoleLabel(role.dbRole.role)}</span>
                                <strong>{role.dbRole.countNeeded}</strong>
                              </div>
                            ))}
                          </div>
                        </div>

                        {!selectedPosting.isOwnPosting && (
                          <div className="lfg-subpanel lfg-detail-signup">
                            <div className="lfg-detail-signup-row">
                              <div>
                                <SectionTitle
                                  title={
                                    isScheduledPosting(selectedPosting)
                                      ? "Reserve a Slot"
                                      : "Request to Join"
                                  }
                                  description="Choose a role"
                                />
                              </div>
                              <div className="lfg-detail-signup-actions">
                                {selectedPosting.neededRoles.map((role) => {
                                  const myRequest = role.joinRequests.find(
                                    (request) => request.character?.isMe,
                                  );
                                  const isApplied = Boolean(
                                    myRequest?.isPending,
                                  );
                                  const isSignedUp = Boolean(
                                    myRequest?.isAccepted,
                                  );
                                  const isRaidSignup = isOpenRaidSignupRole(
                                    selectedPosting,
                                    role,
                                  );
                                  const button = (
                                    <button
                                      key={role.dbRole.id}
                                      onClick={() =>
                                        isSignedUp && myRequest
                                          ? handleWithdrawRequest(
                                              selectedPosting.postingId,
                                              myRequest.id,
                                            )
                                          : openCharacterSelectionModal(role)
                                      }
                                      disabled={
                                        requestingRole !== null ||
                                        isApplied ||
                                        managingRequest === myRequest?.id
                                      }
                                      className={`lfg-action-button px-4 py-2 text-sm disabled:opacity-50 disabled:cursor-not-allowed ${
                                        isSignedUp
                                          ? "lfg-action-button-danger"
                                          : isRaidSignup
                                            ? "lfg-action-button-primary"
                                            : ""
                                      }`}
                                    >
                                      {managingRequest === myRequest?.id
                                        ? "Leaving..."
                                        : requestingRole?.dbRole.id ===
                                            role.dbRole.id
                                          ? "Requesting..."
                                          : isSignedUp
                                            ? "Leave Signup"
                                            : getSignupButtonLabel(
                                                selectedPosting,
                                                role,
                                              )}
                                    </button>
                                  );

                                  if (!isApplied) {
                                    return button;
                                  }

                                  return (
                                    <Tooltip
                                      key={role.dbRole.id}
                                      placement="top"
                                      overlay={
                                        <div className="bg-black p-1">
                                          You have already applied for this role
                                        </div>
                                      }
                                    >
                                      {button}
                                    </Tooltip>
                                  );
                                })}
                              </div>
                            </div>
                            {joinError && (
                              <div className="lfg-detail-error" role="alert">
                                {joinError}
                              </div>
                            )}
                            {joinNotice && (
                              <div className="lfg-detail-notice" role="status">
                                {joinNotice}
                              </div>
                            )}
                          </div>
                        )}

                        {myPendingRequests && myPendingRequests.length > 0 && (
                          <div className="lfg-subpanel p-4">
                            <SectionTitle
                              title="My Pending Requests"
                              description="Active requests"
                            />
                            <div className="mt-3 space-y-2">
                              {myPendingRequests.map((request) => (
                                <div
                                  key={request.id}
                                  className="lfg-panel p-3 flex justify-between items-center gap-3"
                                >
                                  <div className="text-left">
                                    <div className="font-medium text-white">
                                      {request.character?.name}
                                    </div>
                                    <div className="text-xs text-neutral-400">
                                      Lvl {request.character?.level}{" "}
                                      {
                                        eCharacterClass[
                                          request.character?.classId
                                        ]
                                      }
                                    </div>
                                  </div>
                                  <button
                                    onClick={() =>
                                      handleWithdrawRequest(
                                        selectedPosting.postingId,
                                        request.id,
                                      )
                                    }
                                    disabled={managingRequest === request.id}
                                    className="lfg-action-button px-3 py-1 text-sm disabled:opacity-50"
                                  >
                                    {managingRequest === request.id
                                      ? "..."
                                      : "Cancel"}
                                  </button>
                                </div>
                              ))}
                            </div>
                          </div>
                        )}

                        {myAcceptedRequests &&
                          myAcceptedRequests.length > 0 && (
                            <div className="lfg-subpanel p-4">
                              <SectionTitle
                                title="My Signup"
                                description="Accepted"
                              />
                              <div className="mt-3 space-y-2">
                                {myAcceptedRequests.map((request) => (
                                  <div
                                    key={request.id}
                                    className="lfg-panel p-3 flex justify-between items-center gap-3"
                                  >
                                    <div className="text-left">
                                      <div className="font-medium text-white">
                                        {request.character?.name}
                                      </div>
                                      <div className="text-xs text-neutral-400">
                                        Lvl {request.character?.level}{" "}
                                        {
                                          eCharacterClass[
                                            request.character?.classId
                                          ]
                                        }
                                      </div>
                                    </div>
                                    <button
                                      onClick={() =>
                                        handleWithdrawRequest(
                                          selectedPosting.postingId,
                                          request.id,
                                        )
                                      }
                                      disabled={managingRequest === request.id}
                                      className="lfg-action-button lfg-action-button-danger px-3 py-1 text-sm disabled:opacity-50"
                                    >
                                      {managingRequest === request.id
                                        ? "Leaving..."
                                        : "Leave"}
                                    </button>
                                  </div>
                                ))}
                              </div>
                            </div>
                          )}

                        {selectedPosting.isOwnPosting &&
                          rolesWithPendingRequests && (
                            <div className="lfg-subpanel p-4">
                              <SectionTitle
                                title={`Pending Applicants (${pendingRequests?.length || 0})`}
                                description="Review by role"
                              />
                              <div className="mt-3 space-y-3">
                                {rolesWithPendingRequests.length > 0 ? (
                                  Object.entries(
                                    rolesWithPendingRequests.reduce(
                                      (acc, role) => {
                                        const roleName =
                                          role.dbRole.role || "Unknown";
                                        if (!acc[roleName]) {
                                          acc[roleName] = [];
                                        }
                                        acc[roleName].push(role);
                                        return acc;
                                      },
                                      {} as Record<
                                        string,
                                        typeof rolesWithPendingRequests
                                      >,
                                    ),
                                  ).map(([roleKey, roles]) => (
                                    <div key={roleKey}>
                                      <div className="text-xs uppercase text-slate-300 mb-2 text-left">
                                        {getRoleLabel(
                                          roleKey as keyof typeof eLFGClassRole,
                                        )}
                                      </div>
                                      <div className="space-y-2">
                                        {roles
                                          .flatMap((role) =>
                                            role.joinRequests.filter(
                                              (request) => request.isPending,
                                            ),
                                          )
                                          .map((request) => (
                                            <div
                                              key={request.id}
                                              className="lfg-panel p-3 flex justify-between items-center gap-3"
                                            >
                                              <div className="text-left">
                                                <div className="font-medium text-white">
                                                  {request.character?.name}
                                                </div>
                                                <div className="text-xs text-neutral-400">
                                                  Lvl {request.character?.level}{" "}
                                                  {
                                                    eCharacterClass[
                                                      request.character?.classId
                                                    ]
                                                  }
                                                </div>
                                              </div>
                                              <div className="flex gap-2">
                                                <button
                                                  onClick={() =>
                                                    handleManageRequest(
                                                      selectedPosting.postingId,
                                                      request.id,
                                                      "accept",
                                                    )
                                                  }
                                                  disabled={
                                                    managingRequest ===
                                                    request.id
                                                  }
                                                  className="lfg-action-button px-3 py-1 text-sm disabled:opacity-50"
                                                >
                                                  {managingRequest ===
                                                  request.id
                                                    ? "..."
                                                    : "Accept"}
                                                </button>
                                                <button
                                                  onClick={() =>
                                                    handleManageRequest(
                                                      selectedPosting.postingId,
                                                      request.id,
                                                      "reject",
                                                    )
                                                  }
                                                  disabled={
                                                    managingRequest ===
                                                    request.id
                                                  }
                                                  className="lfg-action-button px-3 py-1 text-sm disabled:opacity-50"
                                                >
                                                  {managingRequest ===
                                                  request.id
                                                    ? "..."
                                                    : "Decline"}
                                                </button>
                                              </div>
                                            </div>
                                          ))}
                                      </div>
                                    </div>
                                  ))
                                ) : (
                                  <div className="lfg-empty-state">
                                    No pending applicants.
                                  </div>
                                )}
                              </div>
                            </div>
                          )}
                      </div>

                      <div className="lfg-detail-sidebar">
                        <div className="lfg-subpanel p-4">
                          <SectionTitle title="Timing" description="Start" />
                          <div
                            className={`mt-3 text-base font-bold ${getAgeColorClass(
                              selectedPosting.ageColor,
                            )}`}
                          >
                            {isScheduledPosting(selectedPosting)
                              ? formatRelativeStartTime(
                                  selectedPosting.startTime,
                                )
                              : "Forming now"}
                          </div>
                          <div className="text-xs text-neutral-400">
                            {selectedPosting.startTime
                              ? formatStartTimeInUserLocale(
                                  selectedPosting.startTime,
                                )
                              : "Starting now"}
                          </div>
                          {isScheduledPosting(selectedPosting) && (
                            <div className="lfg-reminder-note">
                              In-game reminders at 15 and 5 minutes before
                              start.
                            </div>
                          )}
                        </div>

                        <div className="lfg-subpanel p-4">
                          <SectionTitle
                            title={`Group Members (${selectedPosting.groupMembers.length})`}
                            description="Accepted players"
                          />
                          <div className="mt-3 space-y-2">
                            {selectedPosting.groupMembers.length > 0 ? (
                              selectedPosting.groupMembers.map((member) => (
                                <div
                                  key={member.id}
                                  className="lfg-panel p-3 flex justify-between items-center gap-3 relative"
                                >
                                  <div className="text-left">
                                    <div className="font-medium text-white">
                                      {member.name}
                                    </div>
                                    <div className="text-xs text-neutral-400">
                                      {eCharacterClass[member.classId]} • Lvl{" "}
                                      {member.level}
                                    </div>
                                  </div>
                                  {selectedPosting.isOwnPosting &&
                                  !member.isMe ? (
                                    <div className="relative">
                                      <button
                                        onClick={(e) => {
                                          e.stopPropagation();
                                          setActiveMemberMenuId(
                                            activeMemberMenuId === member.id
                                              ? null
                                              : member.id,
                                          );
                                        }}
                                        className="text-xs text-neutral-400 hover:text-white"
                                      >
                                        Manage
                                      </button>
                                      {activeMemberMenuId === member.id && (
                                        <div className="absolute right-0 top-full mt-1 w-40 bg-neutral-900 border border-neutral-700 rounded shadow-lg z-10">
                                          <button
                                            onClick={(e) => {
                                              e.stopPropagation();
                                              handleRemoveMember(member.id);
                                            }}
                                            disabled={isRemovingMember}
                                            className="w-full text-left px-4 py-2 text-sm text-red-300 hover:bg-neutral-800 disabled:opacity-50"
                                          >
                                            {isRemovingMember
                                              ? "Removing..."
                                              : "Remove Member"}
                                          </button>
                                        </div>
                                      )}
                                    </div>
                                  ) : (
                                    <span className="text-xs text-neutral-500">
                                      {member.isMe ? "You" : ""}
                                    </span>
                                  )}
                                </div>
                              ))
                            ) : (
                              <div className="lfg-empty-state">
                                No accepted members yet.
                              </div>
                            )}
                          </div>
                        </div>

                        {selectedPosting.isOwnPosting && (
                          <div className="lfg-subpanel p-4">
                            <SectionTitle
                              title="Owner Actions"
                              description="Manage listing"
                            />
                            <div className="mt-3 space-y-2">
                              <button
                                onClick={() => setShowTransferModal(true)}
                                className="lfg-action-button w-full px-3 py-2 text-left"
                              >
                                Transfer Ownership
                              </button>
                              <button
                                onClick={openEditModal}
                                className="lfg-action-button w-full px-3 py-2 text-left"
                              >
                                Edit Posting
                              </button>
                            </div>
                          </div>
                        )}
                      </div>
                    </div>
                  </div>
                ) : (
                  <div className="h-full flex items-center justify-center">
                    <div className="lfg-empty-state lfg-empty-state-large max-w-md">
                      <div className="lfg-empty-title">No Group Selected</div>
                      <div className="mt-2">
                        Select a posting from the left to see full details,
                        required roles, and join options.
                      </div>
                      <div className="mt-4 text-xs text-neutral-500">
                        Future groups can be reserved now, with in-game
                        reminders near start time.
                      </div>
                    </div>
                  </div>
                )}
              </div>
            </div>
          ) : (
            <div className="h-full min-h-0 p-5 overflow-y-auto">
              <div className="lfg-panel lfg-reference-board min-h-0 flex flex-col p-0 overflow-hidden">
                <div className="lfg-reference-board-header">
                  <div className="flex items-center justify-between gap-4">
                    <div className="flex items-center gap-3">
                      {getRealmLabel(displayPostings?.realm || 0) && (
                        <span className="lfg-reference-realm-pill">
                          {getRealmLabel(displayPostings?.realm || 0)} listings
                          only
                        </span>
                      )}
                      {shouldUsePreviewData && (
                        <span className="lfg-reference-preview">
                          Preview Data
                        </span>
                      )}
                    </div>
                    <div className="lfg-board-pulse">
                      <span>{formingNowCount} forming now</span>
                      <span>{upcomingPostings.length} upcoming</span>
                    </div>
                  </div>
                </div>

                {upcomingPostings.length > 0 && (
                  <div className="lfg-upcoming-strip">
                    <div className="lfg-upcoming-heading">
                      <div>
                        <div className="lfg-kicker">Next Up</div>
                        <div className="text-sm text-white">
                          Scheduled groups players can reserve now
                        </div>
                      </div>
                      <button
                        type="button"
                        onClick={() => setTimingFilter("Upcoming")}
                        className="lfg-upcoming-view-all"
                      >
                        View All
                      </button>
                    </div>
                    <div className="lfg-upcoming-grid">
                      {upcomingPostings.map((posting) => (
                        <UpcomingPostingCard
                          key={posting.postingId}
                          posting={posting}
                          onSelect={() =>
                            setSelectedPostingId(posting.postingId)
                          }
                        />
                      ))}
                    </div>
                  </div>
                )}

                <div className="lfg-reference-filter-bar">
                  <input
                    value={searchQuery}
                    onChange={(e) => setSearchQuery(e.target.value)}
                    placeholder="Search listings..."
                    className="lfg-reference-search"
                  />
                  <select
                    value={activityFilter}
                    onChange={(e) => setActivityFilter(e.target.value)}
                    className="lfg-reference-select"
                  >
                    {activityOptions.map((option) => (
                      <option key={option} value={option}>
                        {option === "All" ? "Activity" : option}
                      </option>
                    ))}
                  </select>
                  <select
                    value={roleFilter}
                    onChange={(e) => setRoleFilter(e.target.value)}
                    className="lfg-reference-select"
                  >
                    {roleOptions.map((option) => (
                      <option key={option} value={option}>
                        {option === "All" ? "Role" : option}
                      </option>
                    ))}
                  </select>
                  <div className="lfg-timing-segment">
                    {["All", "Now", "Upcoming"].map((option) => (
                      <button
                        key={option}
                        type="button"
                        onClick={() => setTimingFilter(option)}
                        className={timingFilter === option ? "is-active" : ""}
                      >
                        {option}
                      </button>
                    ))}
                  </div>
                  <label className="lfg-reference-checkbox">
                    <input
                      type="checkbox"
                      checked={onlyNeedPlayers}
                      onChange={(e) => setOnlyNeedPlayers(e.target.checked)}
                    />
                    <span>Only show listings needing players</span>
                  </label>
                </div>

                <div className="px-4 pb-4 flex-1 min-h-0 overflow-y-auto">
                  {isLoading ? (
                    <div className="lfg-empty-state">Loading postings...</div>
                  ) : filteredPostings.length > 0 ? (
                    timingFilter === "All" ? (
                      <div className="space-y-4">
                        <ListingSection
                          title="Forming Now"
                          description="Immediate groups"
                          postings={filteredFormingNowPostings}
                          onSelect={setSelectedPostingId}
                        />
                        <ListingSection
                          title="Upcoming"
                          description="Scheduled groups"
                          postings={filteredUpcomingPostings}
                          onSelect={setSelectedPostingId}
                        />
                      </div>
                    ) : (
                      <div className="space-y-2">
                        {filteredPostings.map((posting) => (
                          <ListingBoardRow
                            key={posting.postingId}
                            posting={posting}
                            onSelect={() =>
                              setSelectedPostingId(posting.postingId)
                            }
                          />
                        ))}
                      </div>
                    )
                  ) : (
                    <EmptyListingsState
                      totalListings={activePostingsOnly.length}
                      hasFilters={hasListingFilters}
                      onClearFilters={clearListingFilters}
                      onCreateListing={() => setShowForm(true)}
                    />
                  )}
                </div>

                <div className="lfg-reference-results">
                  Results: {filteredPostings.length} listing
                  {filteredPostings.length === 1 ? "" : "s"}
                </div>
              </div>
            </div>
          ))}
      </div>

      {showCharacterModal && selectedPosting && (
        <div className="fixed inset-0 bg-black/60 flex items-center justify-center z-50">
          <div className="lfg-panel p-6 max-w-md w-full mx-4">
            <div className="flex justify-between items-center mb-4">
              <h2 className="text-xl font-bold text-white ysabeauBold">
                Select Character
              </h2>
              <button
                onClick={() => setShowCharacterModal(false)}
                className="text-neutral-300 hover:text-white"
              >
                Close
              </button>
            </div>
            <div className="text-sm text-neutral-400 mb-4 text-left">
              Select which character to apply as{" "}
              {getRoleLabel(
                (selectedRoleForRequest?.dbRole.role ||
                  eLFGClassRole.Any) as keyof typeof eLFGClassRole,
              )}
              .
            </div>
            <div className="space-y-2 max-h-96 overflow-y-auto">
              {playerInfo?.allCharactersInfo &&
              playerInfo.allCharactersInfo.length > 0 ? (
                playerInfo.allCharactersInfo.map((character) => (
                  <button
                    key={character.id}
                    onClick={() => {
                      if (
                        selectedPosting.realm > 0 &&
                        character.realm !== selectedPosting.realm
                      ) {
                        return;
                      }
                      handleRequestToJoin(
                        selectedPosting.postingId,
                        selectedRoleForRequest!,
                        character.id,
                      );
                    }}
                    className={`w-full text-left lfg-subpanel p-3 ${
                      selectedPosting.realm > 0 &&
                      character.realm !== selectedPosting.realm
                        ? "opacity-30 cursor-not-allowed"
                        : "hover:border-slate-300/30"
                    }`}
                  >
                    <div className="font-bold text-white">{character.name}</div>
                    <div className="text-xs text-neutral-400">
                      Level {character.level}{" "}
                      {eCharacterClass[character.classId]}
                    </div>
                  </button>
                ))
              ) : (
                <div className="lfg-empty-state">No characters available.</div>
              )}
            </div>
          </div>
        </div>
      )}

      {showTransferModal && (
        <div className="fixed inset-0 bg-black/60 flex items-center justify-center z-50">
          <div className="lfg-panel p-6 max-w-md w-full mx-4">
            <div className="flex justify-between items-center mb-4">
              <h2 className="text-xl font-bold text-white ysabeauBold">
                Transfer Ownership
              </h2>
              <button
                onClick={() => {
                  setShowTransferModal(false);
                  setTransferSearchQuery("");
                  setTransferSearchResults([]);
                }}
                className="text-neutral-300 hover:text-white"
              >
                Close
              </button>
            </div>

            <div className="text-sm text-neutral-400 mb-4 text-left">
              Search for a player to transfer ownership of this posting to.
            </div>

            <div className="flex gap-2 mb-4">
              <input
                type="text"
                value={transferSearchQuery}
                onChange={(e) => setTransferSearchQuery(e.target.value)}
                onKeyDown={(e) => e.key === "Enter" && handleSearchTransfer()}
                placeholder="Character name..."
                className="flex-1 bg-black/25 border border-neutral-700 rounded px-3 py-2 text-white"
              />
              <button
                onClick={handleSearchTransfer}
                disabled={isSearchingTransfer || transferSearchQuery.length < 3}
                className="px-4 py-2 bg-sky-700/80 hover:bg-sky-600 rounded text-sm disabled:opacity-50"
              >
                {isSearchingTransfer ? "..." : "Search"}
              </button>
            </div>

            <div className="space-y-2 max-h-60 overflow-y-auto">
              {transferSearchResults.length > 0 ? (
                transferSearchResults.map((character) => (
                  <button
                    key={character.id}
                    onClick={() => handleTransferOwnership(character.id)}
                    disabled={isTransferring}
                    className="w-full text-left lfg-subpanel p-3 hover:border-slate-300/30 disabled:opacity-50"
                  >
                    <div className="font-bold text-white">{character.name}</div>
                    <div className="text-xs text-neutral-400">
                      Lvl {character.level} {character.className}
                    </div>
                  </button>
                ))
              ) : transferSearchQuery.length >= 3 && !isSearchingTransfer ? (
                <div className="lfg-empty-state">No characters found.</div>
              ) : null}
            </div>
          </div>
        </div>
      )}
    </div>
  );
}

export default LFGWindow;
