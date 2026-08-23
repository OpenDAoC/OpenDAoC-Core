import "../shared.css";
import "react-toastify/dist/ReactToastify.css";
import { useEffect, useMemo, useRef, useState } from "react";
import { useMutation, useQuery } from "@tanstack/react-query";
import {
  FaChevronDown,
  FaCrown,
  FaInfoCircle,
  FaSearch,
  FaSyncAlt,
  FaUserCheck,
  FaUserPlus,
} from "react-icons/fa";
import {
  GiAxeSword,
  GiBeveledStar,
  GiBowArrow,
  GiBroadDagger,
  GiBroadsword,
  GiCompass,
  GiMagicPalm,
} from "react-icons/gi";
import { type IconType } from "react-icons";
import { AuthStatus } from "../../hooks/usePlayerInfo";
import { WindowType } from "../../util";
import { eCharacterClass } from "../../utils/eCharacterClass";
import { usePlayerInfo } from "../components/PlayerInfoProvider";
import {
  declineJoinRequest,
  getGroupWindow,
  GroupBonusBreakdown,
  GroupJoinRequest,
  GROUP_PURPOSES,
  PURPOSE_MAX_LENGTH,
  GroupWindowCandidate,
  GroupWindowCharacter,
  GroupWindowMember,
  PublicGroup,
  inviteGroupCandidate,
  inviteGroupCandidateWithMessage,
  replaceGroupLfgFlags,
  requestToJoinGroup,
  setGroupPurpose,
  setGroupVisibility,
} from "../api/group";
import {
  GROUP_JOIN_REQUEST_PUSH_EVENT,
  publishGroupPendingCount,
} from "../hooks/useGroupPendingBadge";
import { useListen } from "../../hooks/useListen";
import {
  BTButton,
  BTChip,
  BTContentWell,
  BTEmptyState,
  BTIconTextButton,
  BTMenuButton,
  BTMenuItemButton,
  BTMenuItems,
  BTPanel,
  BTProgressBar,
  BTTabsN,
  BTText,
  BTTextField,
  BTWindowShell,
  BTTooltip,
} from "../design-system";
import { GROUP_WINDOW_SIZE } from "./windowSize";

const cx = (...classes: Array<string | false | null | undefined>) =>
  classes.filter(Boolean).join(" ");

const SIZE = {
  Width: GROUP_WINDOW_SIZE.width,
  Height: GROUP_WINDOW_SIZE.height,
};

const SHOW_MY_GROUP_PANEL = false;

type GroupTab = "characters" | "groups" | "players" | "pending";

const TAB_LABELS: Record<GroupTab, string> = {
  characters: "My Characters",
  groups: "Groups",
  players: "Players LFG",
  pending: "Pending",
};

const GROUP_CAPACITY = 8;
// Shared by the LFG rows and the header that labels their columns.
const CANDIDATE_ROW_GRID =
  "grid grid-cols-[40px_minmax(0,1fr)_60px_104px_96px]";
const PENDING_ROW_GRID = "grid grid-cols-[40px_minmax(0,1fr)_64px_96px]";
// The leader and zone take a fixed column so the levels sit as far left as they
// can, and the slack in the row goes to the purpose under them.
const PUBLIC_GROUP_ROW_GRID =
  "grid grid-cols-[180px_minmax(0,1fr)_40px_104px] gap-[8px]";
const MIN_LEVEL = 1;
const MAX_LEVEL = 50;
// The line under the list reports the action that was just taken, so it stops
// being true long before the window closes.
const ACTION_NOTE_TTL_MS = 60000;
const formatPercent = (value?: number) => `${Math.round((value ?? 0) * 100)}%`;
const formatBufferPercent = (value?: number) =>
  `${Math.round((value ?? 0) * 100)}%`;
// The realm a row belongs to is never in doubt, so both rogue base classes read
// as the one name players actually use for them.
const CLASS_NAME_OVERRIDES: Partial<Record<number, string>> = {
  [eCharacterClass.AlbionRogue]: "Rogue",
  [eCharacterClass.MidgardRogue]: "Rogue",
};
const getClassName = (classId: number) =>
  CLASS_NAME_OVERRIDES[classId] ||
  eCharacterClass[classId] ||
  `Class ${classId}`;
const getUniqueClassRatePercent = (breakdown?: GroupBonusBreakdown) =>
  breakdown?.uniqueClassCount
    ? breakdown.uniqueClassBonusPercent / breakdown.uniqueClassCount
    : 0;
const formatGuildSuffix = (guildName?: string | null) => {
  const trimmed = guildName?.trim();
  return trimmed ? ` <${trimmed}>` : "";
};
const formatExpiry = (expiresAt?: string) => {
  const remaining = expiresAt
    ? new Date(expiresAt).getTime() - Date.now()
    : Number.NaN;
  if (!Number.isFinite(remaining) || remaining <= 0) return "Expired";
  const minutes = Math.ceil(remaining / 60000);
  return minutes >= 60 ? `${Math.ceil(minutes / 60)}h` : `${minutes}m`;
};
const isBufferPaused = (pausedUntil?: string) =>
  pausedUntil ? new Date(pausedUntil).getTime() > Date.now() : false;
const clampLevel = (value: number) =>
  Math.min(MAX_LEVEL, Math.max(MIN_LEVEL, value));

const CLASS_IDS_BY_REALM: Record<number, number[]> = {
  1: [
    eCharacterClass.Armsman,
    eCharacterClass.Cabalist,
    eCharacterClass.Cleric,
    eCharacterClass.Friar,
    eCharacterClass.Infiltrator,
    eCharacterClass.Mercenary,
    eCharacterClass.Minstrel,
    eCharacterClass.Necromancer,
    eCharacterClass.Paladin,
    eCharacterClass.Reaver,
    eCharacterClass.Scout,
    eCharacterClass.Sorcerer,
    eCharacterClass.Theurgist,
    eCharacterClass.Wizard,
  ],
  2: [
    eCharacterClass.Berserker,
    eCharacterClass.Bonedancer,
    eCharacterClass.Healer,
    eCharacterClass.Hunter,
    eCharacterClass.Runemaster,
    eCharacterClass.Savage,
    eCharacterClass.Shadowblade,
    eCharacterClass.Shaman,
    eCharacterClass.Skald,
    eCharacterClass.Spiritmaster,
    eCharacterClass.Thane,
    eCharacterClass.Warrior,
  ],
  3: [
    eCharacterClass.Animist,
    eCharacterClass.Bard,
    eCharacterClass.Blademaster,
    eCharacterClass.Champion,
    eCharacterClass.Druid,
    eCharacterClass.Eldritch,
    eCharacterClass.Enchanter,
    eCharacterClass.Hero,
    eCharacterClass.Mentalist,
    eCharacterClass.Nightshade,
    eCharacterClass.Ranger,
    eCharacterClass.Valewalker,
    eCharacterClass.Warden,
  ],
};

// What a character is before it specialises. Off by default: most players are
// looking for the class someone ended up as, not the one they started in.
const BASE_CLASS_IDS_BY_REALM: Record<number, number[]> = {
  1: [
    eCharacterClass.Fighter,
    eCharacterClass.Acolyte,
    eCharacterClass.AlbionRogue,
    eCharacterClass.Mage,
    eCharacterClass.Elementalist,
    eCharacterClass.Disciple,
  ],
  2: [
    eCharacterClass.Viking,
    eCharacterClass.Mystic,
    eCharacterClass.Seer,
    eCharacterClass.MidgardRogue,
  ],
  3: [
    eCharacterClass.Guardian,
    eCharacterClass.Naturalist,
    eCharacterClass.Stalker,
    eCharacterClass.Magician,
    eCharacterClass.Forester,
  ],
};

// One icon per realm rather than per class: a base class is what everyone of
// that realm starts as, so the sprite is a column each for Albion, Midgard and
// Hibernia.
const BASE_CLASS_SPRITE = "/client/btui/group-icons/base-class-sprite.webp";
const BASE_CLASS_SPRITE_COLUMNS = 3;
const BASE_CLASS_SPRITE_INDEX: Partial<Record<number, number>> = {};
for (const [realm, classIds] of Object.entries(BASE_CLASS_IDS_BY_REALM)) {
  for (const classId of classIds) {
    BASE_CLASS_SPRITE_INDEX[classId] = Number(realm) - 1;
  }
}
const REALM_GLYPH_TONE = [
  { color: "#d65f6f", glow: "rgba(214,95,111,0.30)" },
  { color: "#5fb4de", glow: "rgba(75,164,217,0.30)" },
  { color: "#63c47a", glow: "rgba(92,190,116,0.30)" },
];

const ALBION_CLASS_SPRITE = "/client/btui/group-icons/albion-class-sprite.webp";
const ALBION_CLASS_SPRITE_COLUMNS = 16;
const ALBION_CLASS_SPRITE_INDEX: Partial<Record<number, number>> = {
  [eCharacterClass.Armsman]: 0,
  [eCharacterClass.Cabalist]: 1,
  [eCharacterClass.Cleric]: 2,
  [eCharacterClass.Friar]: 3,
  [eCharacterClass.Infiltrator]: 5,
  [eCharacterClass.Mercenary]: 7,
  [eCharacterClass.Minstrel]: 8,
  [eCharacterClass.Necromancer]: 9,
  [eCharacterClass.Paladin]: 10,
  [eCharacterClass.Reaver]: 11,
  [eCharacterClass.Scout]: 12,
  [eCharacterClass.Sorcerer]: 13,
  [eCharacterClass.Theurgist]: 14,
  [eCharacterClass.Wizard]: 15,
};

const MIDGARD_CLASS_SPRITE =
  "/client/btui/group-icons/midgard-class-sprite.webp";
const MIDGARD_CLASS_SPRITE_COLUMNS = 12;
const MIDGARD_CLASS_SPRITE_INDEX: Partial<Record<number, number>> = {
  [eCharacterClass.Thane]: 0,
  [eCharacterClass.Shadowblade]: 1,
  [eCharacterClass.Shaman]: 2,
  [eCharacterClass.Berserker]: 3,
  [eCharacterClass.Skald]: 4,
  [eCharacterClass.Spiritmaster]: 5,
  [eCharacterClass.Warrior]: 6,
  [eCharacterClass.Bonedancer]: 7,
  [eCharacterClass.Healer]: 8,
  [eCharacterClass.Hunter]: 9,
  [eCharacterClass.Runemaster]: 10,
  [eCharacterClass.Savage]: 11,
};

const HIBERNIA_CLASS_SPRITE =
  "/client/btui/group-icons/hibernia-class-sprite.webp";
const HIBERNIA_CLASS_SPRITE_COLUMNS = 13;
const HIBERNIA_CLASS_SPRITE_INDEX: Partial<Record<number, number>> = {
  [eCharacterClass.Animist]: 0,
  [eCharacterClass.Nightshade]: 1,
  [eCharacterClass.Hero]: 2,
  [eCharacterClass.Champion]: 3,
  [eCharacterClass.Eldritch]: 4,
  [eCharacterClass.Druid]: 5,
  [eCharacterClass.Mentalist]: 6,
  [eCharacterClass.Enchanter]: 7,
  [eCharacterClass.Bard]: 8,
  [eCharacterClass.Blademaster]: 9,
  [eCharacterClass.Ranger]: 10,
  [eCharacterClass.Warden]: 11,
  [eCharacterClass.Valewalker]: 12,
};

type ClassGlyph = {
  Icon: IconType;
  color: string;
  glow: string;
  imageSrc?: string;
  sprite?: {
    src: string;
    index: number;
    columns: number;
  };
};

const getClassGlyph = (classId: number): ClassGlyph => {
  const baseSpriteIndex = BASE_CLASS_SPRITE_INDEX[classId];
  if (baseSpriteIndex !== undefined) {
    return {
      Icon: GiAxeSword,
      ...REALM_GLYPH_TONE[baseSpriteIndex],
      sprite: {
        src: BASE_CLASS_SPRITE,
        index: baseSpriteIndex,
        columns: BASE_CLASS_SPRITE_COLUMNS,
      },
    };
  }

  const albionSpriteIndex = ALBION_CLASS_SPRITE_INDEX[classId];
  if (albionSpriteIndex !== undefined) {
    return {
      Icon: GiAxeSword,
      color: "#d65f6f",
      glow: "rgba(214,95,111,0.30)",
      sprite: {
        src: ALBION_CLASS_SPRITE,
        index: albionSpriteIndex,
        columns: ALBION_CLASS_SPRITE_COLUMNS,
      },
    };
  }

  const midgardSpriteIndex = MIDGARD_CLASS_SPRITE_INDEX[classId];
  if (midgardSpriteIndex !== undefined) {
    return {
      Icon: GiAxeSword,
      color: "#5fb4de",
      glow: "rgba(75,164,217,0.30)",
      sprite: {
        src: MIDGARD_CLASS_SPRITE,
        index: midgardSpriteIndex,
        columns: MIDGARD_CLASS_SPRITE_COLUMNS,
      },
    };
  }

  const hiberniaSpriteIndex = HIBERNIA_CLASS_SPRITE_INDEX[classId];
  if (hiberniaSpriteIndex !== undefined) {
    return {
      Icon: GiAxeSword,
      color: "#63c47a",
      glow: "rgba(92,190,116,0.30)",
      sprite: {
        src: HIBERNIA_CLASS_SPRITE,
        index: hiberniaSpriteIndex,
        columns: HIBERNIA_CLASS_SPRITE_COLUMNS,
      },
    };
  }

  switch (classId) {
    case eCharacterClass.Armsman:
      return {
        Icon: GiBroadsword,
        color: "#b78932",
        glow: "rgba(183,137,50,0.24)",
        imageSrc: "/client/btui/group-icons/armsman.svg",
      };
    case eCharacterClass.Cabalist:
      return {
        Icon: GiMagicPalm,
        color: "#b78932",
        glow: "rgba(183,137,50,0.24)",
        imageSrc: "/client/btui/group-icons/cabalist.svg",
      };
    case eCharacterClass.Cleric:
      return {
        Icon: GiBeveledStar,
        color: "#b78932",
        glow: "rgba(183,137,50,0.24)",
        imageSrc: "/client/btui/group-icons/cleric.svg",
      };
    case eCharacterClass.Healer:
    case eCharacterClass.Druid:
      return {
        Icon: GiBeveledStar,
        color: "#cbb45f",
        glow: "rgba(203,180,95,0.28)",
        imageSrc: "/client/btui/group-icons/cleric.webp",
      };
    case eCharacterClass.Wizard:
    case eCharacterClass.Magician:
    case eCharacterClass.Elementalist:
    case eCharacterClass.Mage:
    case eCharacterClass.Mystic:
    case eCharacterClass.Sorcerer:
    case eCharacterClass.Runemaster:
    case eCharacterClass.Spiritmaster:
    case eCharacterClass.Eldritch:
    case eCharacterClass.Mentalist:
      return {
        Icon: GiMagicPalm,
        color: "#a66eda",
        glow: "rgba(166,110,218,0.30)",
        imageSrc: "/client/btui/group-icons/default.webp",
      };
    case eCharacterClass.Ranger:
    case eCharacterClass.Forester:
    case eCharacterClass.Hunter:
    case eCharacterClass.Scout:
      return {
        Icon: GiBowArrow,
        color: "#b6905c",
        glow: "rgba(182,144,92,0.25)",
        imageSrc: "/client/btui/group-icons/default.webp",
      };
    case eCharacterClass.Infiltrator:
    case eCharacterClass.AlbionRogue:
    case eCharacterClass.MidgardRogue:
    case eCharacterClass.Stalker:
    case eCharacterClass.Shadowblade:
    case eCharacterClass.Nightshade:
      return {
        Icon: GiBroadDagger,
        color: "#aaa9a3",
        glow: "rgba(170,169,163,0.24)",
        imageSrc: "/client/btui/group-icons/default.webp",
      };
    case eCharacterClass.Minstrel:
    case eCharacterClass.Bard:
    case eCharacterClass.Skald:
      return {
        Icon: GiCompass,
        color: "#b99c61",
        glow: "rgba(185,156,97,0.27)",
        imageSrc: "/client/btui/group-icons/default.webp",
      };
    case eCharacterClass.Fighter:
    case eCharacterClass.Viking:
    case eCharacterClass.Guardian:
    case eCharacterClass.Warrior:
    case eCharacterClass.Hero:
      return {
        Icon: GiBroadsword,
        color: "#bdbbb3",
        glow: "rgba(189,187,179,0.24)",
        imageSrc: "/client/btui/group-icons/default.webp",
      };
    default:
      return {
        Icon: GiAxeSword,
        color: "#bdbbb3",
        glow: "rgba(189,187,179,0.22)",
        imageSrc: "/client/btui/group-icons/default.webp",
      };
  }
};

function IconTile({
  classId,
  small = false,
}: {
  classId: number;
  small?: boolean;
}) {
  const { Icon, color, glow, imageSrc, sprite } = getClassGlyph(classId);
  const iconSize = small ? 20 : 24;
  const tileSize = small ? 34 : 40;
  const tileClass = small ? "h-[34px] w-[34px]" : "h-[40px] w-[40px]";

  if (sprite) {
    return (
      <div
        className={`relative shrink-0 overflow-hidden border border-neutral-800 bg-black/60 ${tileClass}`}
        style={{
          backgroundImage: `url(${sprite.src})`,
          backgroundPosition: `-${sprite.index * tileSize}px 0`,
          backgroundRepeat: "no-repeat",
          backgroundSize: `${sprite.columns * tileSize}px ${tileSize}px`,
          filter: "drop-shadow(0 1px 1px #000)",
        }}
      />
    );
  }

  if (imageSrc) {
    return (
      <div
        className={`relative flex shrink-0 items-center justify-center overflow-hidden border border-neutral-800 bg-black/60 ${tileClass}`}
      >
        <img
          src={imageSrc}
          alt=""
          draggable={false}
          className="h-full w-full object-contain"
        />
      </div>
    );
  }

  return (
    <div
      className={`relative flex shrink-0 items-center justify-center overflow-hidden border border-neutral-800 bg-[radial-gradient(circle_at_50%_48%,#171717_0%,#080808_58%,#020202_100%)] shadow-[inset_0_0_0_1px_#1f1d1a,inset_0_1px_0_rgba(255,255,255,0.08)] ${tileClass}`}
    >
      <div
        className="pointer-events-none absolute inset-[5px] opacity-20 blur-[5px]"
        style={{ backgroundColor: glow }}
      />
      <Icon
        size={iconSize}
        className="relative opacity-80 [filter:brightness(0.92)_contrast(0.82)_saturate(0.68)_drop-shadow(0_1px_1px_#000)]"
        color={color}
      />
    </div>
  );
}

function InfoHint({ children }: { children: React.ReactNode }) {
  return (
    <div className="group relative flex items-center">
      <button
        type="button"
        className="flex h-[15px] w-[15px] items-center justify-center rounded-full border border-neutral-700 bg-black/70 text-neutral-400 hover:border-[#8a734f] hover:text-btgold"
        aria-label="Bonus details"
      >
        <FaInfoCircle size={9} />
      </button>
      <div className="pointer-events-none absolute right-0 top-[19px] z-40 hidden w-[240px] whitespace-normal rounded-md border border-neutral-700/90 bg-black p-[9px] text-left text-[13px] leading-[17px] text-neutral-300 shadow-[0_10px_22px_rgba(0,0,0,0.72)] group-hover:block">
        {children}
      </div>
    </div>
  );
}

function BonusInfoText() {
  return (
    <>
      <BTText as="div" tone="gold" bold size="text-sm" className="mb-[4px]">
        XP Bonus
      </BTText>
      <div>
        Size comes from group size. Class comes from unique classes. Candidate
        rows show the extra bonus that player would add to your current group.
      </div>
      <BTText as="div" tone="muted" size="text-sm" className="mt-[6px]">
        LFG Buffer is wait credit earned while flagged for group. A full buffer
        can add the LFG XP bonus once grouped.
      </BTText>
    </>
  );
}

function GroupMemberCard({ member }: { member: GroupWindowMember }) {
  const bufferLabel =
    member.lfgBufferPercent >= 1
      ? "Wait 100%"
      : `Wait ${formatBufferPercent(member.lfgBufferPercent)}`;

  return (
    <div className="mb-[5px] flex items-center gap-[8px] border-b border-neutral-900/80 bg-black/40 px-[7px] py-[6px] last:mb-0 last:border-b-0">
      <IconTile classId={member.classId} small />
      <div className="min-w-0 flex-1 text-left">
        <BTText as="div" tone="gold" size="text-sm" truncate>
          {member.name}
          {formatGuildSuffix(member.guildName)}
        </BTText>
        <BTText as="div" tone="muted" size="text-sm" truncate>
          Level {member.level} {getClassName(member.classId)}
        </BTText>
      </div>
      <div className="shrink-0 text-right">
        <div className="flex items-center justify-end gap-[3px]">
          {member.isLeader && (
            <FaCrown size={9} className="text-btgold" aria-label="Leader" />
          )}
          <BTText tone="success" size="text-sm" bold>
            +{formatPercent(member.bonusContributionPercent)}
          </BTText>
        </div>
        <BTText
          size="text-sm"
          tone="subtle"
          title="LFG Buffer wait credit earned while flagged for group."
        >
          {bufferLabel}
        </BTText>
      </div>
    </div>
  );
}

function CandidateRow({
  candidate,
  inviteDisabled,
  invitePending,
  onInvite,
  onInviteWithInfo,
  inviteWithInfoTitle,
}: {
  candidate: GroupWindowCandidate;
  inviteDisabled: boolean;
  invitePending: boolean;
  onInvite: () => void;
  onInviteWithInfo: () => void;
  inviteWithInfoTitle: string;
}) {
  const projectedBreakdown = candidate.projectedBonusBreakdown;
  const uniqueClassRate = getUniqueClassRatePercent(projectedBreakdown);
  const bonusFormula = `${formatPercent(projectedBreakdown?.groupSizeBonusPercent)} group size + ${projectedBreakdown?.uniqueClassCount ?? 0} unique classes x ${formatPercent(uniqueClassRate)} = ${formatPercent(projectedBreakdown?.uniqueClassBonusPercent)} class bonus; ${formatPercent(projectedBreakdown?.totalBonusPercent)} total bonus with you`;
  const paused = isBufferPaused(candidate.lfgBufferPausedUntil);
  const contactCharacterName = candidate.accountContactCharacterName?.trim();
  const note = candidate.note?.trim();
  const showContactCharacter =
    contactCharacterName &&
    contactCharacterName.toLowerCase() !== candidate.name.toLowerCase();

  return (
    <div
      className={cx(
        CANDIDATE_ROW_GRID,
        "items-center gap-[10px] border-b border-neutral-900/80 bg-black/40 px-[9px] py-[8px] last:border-b-0",
      )}
    >
      <IconTile classId={candidate.classId} small />
      <div className="min-w-0 text-left">
        <BTText as="div" tone="gold" size="text-sm" truncate>
          {candidate.name}
          {formatGuildSuffix(candidate.guildName)}
        </BTText>
        <BTText as="div" tone="muted" size="text-sm" truncate>
          Level {candidate.level} {getClassName(candidate.classId)}
        </BTText>
        {note ? (
          <BTText as="div" tone="warning" size="text-sm" truncate title={note}>
            "{note}"
          </BTText>
        ) : showContactCharacter ? (
          <BTText as="div" tone="subtle" size="text-sm" truncate>
            Online as {contactCharacterName}
          </BTText>
        ) : null}
      </div>
      <BTTooltip tooltip="LFG Buffer wait credit earned while this character is flagged for group. A full buffer can add the LFG XP bonus once grouped.">
        <div className="text-left">
          <BTText as="div" tone="subtle" size="text-sm">
            Buffer
          </BTText>
          <BTText as="div" tone={paused ? "warning" : "gold"} size="text-sm">
            {paused
              ? "Paused"
              : formatBufferPercent(candidate.lfgBufferPercent)}
          </BTText>
        </div>
      </BTTooltip>
      <BTTooltip tooltip={bonusFormula}>
        <div className="grid grid-cols-[36px_1fr] items-center gap-[6px] border border-neutral-900 bg-black/55 px-[6px] py-[4px]">
          <BTText
            tone="success"
            bold
            className="text-center text-[15px] leading-none"
          >
            +{formatPercent(candidate.bonusDeltaPercent)}
          </BTText>
          <div className="text-[13px] leading-[16px] text-neutral-400">
            <div>
              Size {formatPercent(projectedBreakdown?.groupSizeBonusPercent)}
            </div>
            <div>
              Class {formatPercent(projectedBreakdown?.uniqueClassBonusPercent)}
            </div>
          </div>
        </div>
      </BTTooltip>
      <div className="flex flex-col gap-[4px]">
        <BTButton
          variant="primary"
          colorScheme="yellow"
          size="compact"
          disabled={inviteDisabled}
          onClick={onInvite}
          className="!min-w-0 !px-0 text-[13px]"
          title={
            candidate.canInvite
              ? `Invite ${candidate.name}`
              : "Your group cannot invite this player right now"
          }
        >
          {invitePending ? "…" : "Invite"}
        </BTButton>
        <BTButton
          variant="toolbar"
          size="compact"
          disabled={inviteDisabled}
          onClick={onInviteWithInfo}
          className="!min-w-0 !px-0 text-[13px]"
          title={inviteWithInfoTitle}
        >
          Invite with Info
        </BTButton>
      </div>
    </div>
  );
}

function JoinRequestRow({
  request,
  inviteDisabled,
  invitePending,
  declineDisabled,
  onInvite,
  onDecline,
}: {
  request: GroupJoinRequest;
  inviteDisabled: boolean;
  invitePending: boolean;
  declineDisabled: boolean;
  onInvite: () => void;
  onDecline: () => void;
}) {
  const message = request.message?.trim();
  const className = request.className?.trim() || getClassName(request.classId);

  return (
    <div
      className={cx(
        PENDING_ROW_GRID,
        "items-center gap-[10px] border-b border-neutral-900/80 bg-black/40 px-[9px] py-[8px] last:border-b-0",
      )}
    >
      <IconTile classId={request.classId} small />
      <div className="min-w-0 text-left">
        <BTText as="div" tone="gold" size="text-sm" truncate>
          {request.name}
          {formatGuildSuffix(request.guildName)}
        </BTText>
        <BTText as="div" tone="muted" size="text-sm" truncate>
          Level {request.level} {className}
        </BTText>
        {message ? (
          <BTText
            as="div"
            tone="warning"
            size="text-sm"
            truncate
            title={message}
          >
            "{message}"
          </BTText>
        ) : null}
      </div>
      <BTTooltip tooltip="A request the player has not withdrawn expires on its own.">
        <div className="text-left">
          <BTText as="div" tone="subtle" size="text-sm">
            Expires
          </BTText>
          <BTText as="div" tone="default" size="text-sm">
            {formatExpiry(request.expiresAt)}
          </BTText>
        </div>
      </BTTooltip>
      <div className="flex flex-col gap-[4px]">
        <BTButton
          variant="primary"
          colorScheme="yellow"
          size="compact"
          disabled={inviteDisabled}
          onClick={onInvite}
          className="!min-w-0 !px-0 text-[13px]"
          title={`Invite ${request.name}`}
        >
          {invitePending ? "…" : "Invite"}
        </BTButton>
        <BTButton
          variant="toolbar"
          size="compact"
          disabled={declineDisabled}
          onClick={onDecline}
          className="!min-w-0 !px-0 text-[13px]"
          title={`Decline ${request.name}`}
        >
          Decline
        </BTButton>
      </div>
    </div>
  );
}

function PublicGroupRow({
  group,
  selected,
  isMine,
  isGrouped,
  requestDisabled,
  requestPending,
  onSelect,
  onRequestToJoin,
}: {
  group: PublicGroup;
  selected: boolean;
  isMine: boolean;
  isGrouped: boolean;
  requestDisabled: boolean;
  requestPending: boolean;
  onSelect: () => void;
  onRequestToJoin: () => void;
}) {
  return (
    // A row that holds its own button cannot be one, so it selects the way the
    // character rows do.
    <div
      role="button"
      tabIndex={0}
      aria-pressed={selected}
      onClick={onSelect}
      onKeyDown={(event) => {
        if (event.key !== "Enter" && event.key !== " ") return;
        event.preventDefault();
        onSelect();
      }}
      className={cx(
        PUBLIC_GROUP_ROW_GRID,
        "w-full items-center gap-[8px] border-b border-neutral-900/80 px-[9px] py-[8px] text-left last:border-b-0",
        selected
          ? "bg-[#233f54]/75 ring-1 ring-inset ring-[#4d9ed0]"
          : isMine
            ? "bg-[#1b2416]/70 hover:bg-[#1b2416]/90"
            : "bg-black/40 hover:bg-black/60",
      )}
    >
      <div className="flex min-w-0 items-center gap-[6px]">
        <div className="min-w-0">
          <BTText as="div" tone="gold" size="text-sm" truncate>
            {group.leaderName}&apos;s Group
          </BTText>
          <BTText as="div" tone="muted" size="text-sm" truncate>
            {group.leaderZoneName}
          </BTText>
        </div>
        {isMine && (
          <BTChip
            surface="flat"
            tone="highlight"
            className="h-[18px] shrink-0 border border-[#6a8d42]/60 px-[6px] text-[12px] text-[#8fd36f]"
          >
            Yours
          </BTChip>
        )}
      </div>
      <div className="min-w-0">
        <BTText as="div" size="text-sm" tone="default" truncate>
          Lvl {group.minLevel}-{group.maxLevel}
        </BTText>
        <BTText
          as="div"
          size="text-sm"
          tone="muted"
          truncate
          title={group.purpose?.trim() || undefined}
        >
          {group.purpose?.trim() || "—"}
        </BTText>
      </div>
      <BTText size="text-sm" tone="subtle" className="text-right">
        {group.memberCount}/{group.capacity}
      </BTText>
      <BTButton
        variant="primary"
        colorScheme="yellow"
        size="compact"
        disabled={requestDisabled}
        onClick={(event) => {
          event.stopPropagation();
          onRequestToJoin();
        }}
        className="!min-w-0 !px-0 text-[12px]"
        title={
          isMine
            ? "This is your own group."
            : isGrouped
              ? "You are already in a group."
              : `Ask ${group.leaderName} for an invite`
        }
      >
        {isMine ? "Your Group" : requestPending ? "…" : "Request to Join"}
      </BTButton>
    </div>
  );
}

function CharacterFlagRow({
  character,
  selected,
  disabled,
  note,
  onToggle,
  onNoteChange,
  onNoteCommit,
}: {
  character: GroupWindowCharacter;
  selected: boolean;
  disabled: boolean;
  note: string;
  onToggle: () => void;
  onNoteChange: (value: string) => void;
  onNoteCommit: () => void;
}) {
  const paused = isBufferPaused(character.lfgBufferPausedUntil);
  const unavailableReason =
    character.lfgUnavailableReason ||
    (character.isGrouped ? "Already in a group." : "");
  const rowDisabled =
    disabled || character.canFlagLfg === false || !!unavailableReason;

  return (
    <BTTooltip tooltip={unavailableReason || undefined}>
      <div
        role="button"
        aria-disabled={rowDisabled}
        aria-pressed={selected}
        tabIndex={rowDisabled ? -1 : 0}
        onClick={() => {
          if (!rowDisabled) onToggle();
        }}
        onKeyDown={(event) => {
          if (rowDisabled || (event.key !== "Enter" && event.key !== " "))
            return;
          event.preventDefault();
          onToggle();
        }}
        className={cx(
          "mb-[6px] flex flex-col gap-[8px] border px-[10px] py-[8px] text-left transition-colors last:mb-0",
          selected
            ? "border-[#6a8d42]/70 bg-[#141d0f]/70"
            : "border-neutral-800 bg-black/35 hover:border-neutral-700",
          rowDisabled && "cursor-not-allowed opacity-50",
        )}
      >
        <div className="flex items-center gap-[10px]">
          <IconTile classId={character.classId} />
          <div className="min-w-0 flex-1">
            <BTText as="div" tone="gold" size="text-sm" truncate>
              {character.name}
              {formatGuildSuffix(character.guildName)}
              {character.isCurrent ? " (Current)" : ""}
            </BTText>
            <BTText as="div" tone="muted" size="text-sm" truncate>
              Level {character.level} {getClassName(character.classId)}
            </BTText>
          </div>
          <div className="shrink-0 text-right">
            {unavailableReason ? (
              <BTText size="text-sm" tone="subtle" truncate>
                {character.isGrouped ? "Grouped" : unavailableReason}
              </BTText>
            ) : selected ? (
              <BTChip
                surface="flat"
                tone="highlight"
                className="h-[20px] gap-[4px] border border-[#6a8d42]/60 px-[7px] text-[13px] text-[#8fd36f]"
              >
                <FaUserCheck size={10} />
                LFG ON
              </BTChip>
            ) : (
              <BTText
                size="text-sm"
                tone="subtle"
                className="inline-flex items-center gap-[5px]"
              >
                Available
                <FaUserPlus size={11} />
              </BTText>
            )}
            {selected && !unavailableReason && (
              <BTText
                as="div"
                size="text-sm"
                tone="subtle"
                className="mt-[3px]"
              >
                {paused
                  ? "Paused"
                  : `Buffer ${formatBufferPercent(character.lfgBufferPercent)}`}
              </BTText>
            )}
          </div>
        </div>
        {selected && (
          <BTTextField
            value={note}
            disabled={rowDisabled}
            maxLength={120}
            surface="flat"
            onClick={(event) => event.stopPropagation()}
            onKeyDown={(event) => {
              event.stopPropagation();
              if (event.key === "Enter") {
                event.currentTarget.blur();
              }
            }}
            onChange={(event) => onNoteChange(event.target.value)}
            onBlur={onNoteCommit}
            placeholder="Add a note other players will see..."
            className="h-[26px] w-full border px-[8px] text-[13px]"
          />
        )}
      </div>
    </BTTooltip>
  );
}

export default function GroupWindow() {
  const { authStatus } = usePlayerInfo();
  const [selectedCharacterIds, setSelectedCharacterIds] = useState<string[]>(
    [],
  );
  const [flagNotesByCharacterId, setFlagNotesByCharacterId] = useState<
    Record<string, string>
  >({});
  const [flagUpdateError, setFlagUpdateError] = useState("");
  const [activeTab, setActiveTab] = useState<GroupTab>("groups");
  const defaultTabAppliedRef = useRef(false);
  const [searchText, setSearchText] = useState("");
  // Empty means every class, which is what an untouched filter should do.
  const [selectedClassIds, setSelectedClassIds] = useState<number[]>([]);
  const [showBaseClasses, setShowBaseClasses] = useState(false);
  const [levelFilter, setLevelFilter] = useState({
    min: MIN_LEVEL,
    max: MAX_LEVEL,
  });
  const [openFilter, setOpenFilter] = useState<
    "class" | "level" | "purpose" | null
  >(null);
  const [inviteMessage, setInviteMessage] = useState("");
  const [pendingInviteCharacterId, setPendingInviteCharacterId] = useState<
    string | null
  >(null);
  const [selectedPublicGroupLeaderId, setSelectedPublicGroupLeaderId] =
    useState<string | null>(null);
  const [purpose, setPurpose] = useState("");
  const [pendingRequestLeaderId, setPendingRequestLeaderId] = useState<
    string | null
  >(null);
  const [purposeDraft, setPurposeDraft] = useState("");
  // Kept as text while the player types so the field can be emptied; the number
  // only changes when they leave it, the way the Auction House filters work.
  const [levelInputs, setLevelInputs] = useState({
    min: String(MIN_LEVEL),
    max: String(MAX_LEVEL),
  });
  const actionNoteTimerRef = useRef<ReturnType<typeof setTimeout> | null>(null);

  const showInviteMessage = (message: string) => {
    if (actionNoteTimerRef.current) clearTimeout(actionNoteTimerRef.current);
    actionNoteTimerRef.current = null;

    setInviteMessage(message);
    if (!message) return;

    actionNoteTimerRef.current = setTimeout(
      () => setInviteMessage(""),
      ACTION_NOTE_TTL_MS,
    );
  };

  useEffect(
    () => () => {
      if (actionNoteTimerRef.current) clearTimeout(actionNoteTimerRef.current);
    },
    [],
  );

  const normalizedLevelFilter = useMemo(() => {
    const min = clampLevel(Math.min(levelFilter.min, levelFilter.max));
    const max = clampLevel(Math.max(levelFilter.min, levelFilter.max));
    return { min, max };
  }, [levelFilter.max, levelFilter.min]);

  const { data, isLoading, refetch, isFetching } = useQuery({
    queryKey: [
      "group-window",
      normalizedLevelFilter.min,
      normalizedLevelFilter.max,
    ],
    queryFn: () =>
      getGroupWindow({
        minLevel: normalizedLevelFilter.min,
        maxLevel: normalizedLevelFilter.max,
      }),
    enabled: authStatus === AuthStatus.Valid,
    refetchInterval: 180000,
  });

  useEffect(() => {
    if (!data?.myCharacters) return;
    setSelectedCharacterIds(
      data.myCharacters
        .filter((character) => character.isFlaggedLfg)
        .map((character) => character.characterId),
    );
    setFlagNotesByCharacterId((current) => {
      const next = { ...current };
      for (const character of data.myCharacters) {
        if (character.isFlaggedLfg) {
          next[character.characterId] = character.lfgNote ?? "";
        } else if (next[character.characterId] === undefined) {
          next[character.characterId] = "";
        }
      }
      return next;
    });
  }, [data?.myCharacters]);

  useEffect(() => {
    setLevelInputs({
      min: String(levelFilter.min),
      max: String(levelFilter.max),
    });
  }, [levelFilter.min, levelFilter.max]);

  // Requests are answered here, so this window owns the count the menu badge
  // reads — including the zero that clears it once the last one is gone, and a
  // stale badge lit by a push the server no longer has a request for.
  useEffect(() => {
    if (!data) return;
    publishGroupPendingCount(data.joinRequests?.length ?? 0);
  }, [data]);

  // A push only says a request arrived. Fetching turns it into a real count.
  useListen(GROUP_JOIN_REQUEST_PUSH_EVENT, () => {
    void refetch();
  });

  const replaceFlagsMutation = useMutation({
    mutationFn: (request: {
      characterIds: string[];
      notesByCharacterId: Record<string, string>;
    }) =>
      replaceGroupLfgFlags(request.characterIds, request.notesByCharacterId),
    onSuccess: async (response, characterIds) => {
      if (response.success) {
        setSelectedCharacterIds(characterIds.characterIds);
        setFlagUpdateError("");
      } else {
        setFlagUpdateError(response.error || "Unable to update flags");
      }
      await refetch();
    },
    onError: async () => {
      setFlagUpdateError("Unable to reach the group service");
      await refetch();
    },
  });

  const inviteCandidateMutation = useMutation({
    mutationFn: (request: { characterId: string; message?: string }) =>
      request.message
        ? inviteGroupCandidateWithMessage(request.characterId, request.message)
        : inviteGroupCandidate(request.characterId),
    onMutate: ({ characterId }) => {
      setPendingInviteCharacterId(characterId);
      showInviteMessage("");
    },
    onSuccess: async (response) => {
      showInviteMessage(
        response.message ||
          response.error ||
          (response.success ? "Invitation sent." : "Unable to send invite"),
      );
      await refetch();
    },
    onError: async () => {
      showInviteMessage("Unable to reach the group service");
      await refetch();
    },
    onSettled: () => {
      setPendingInviteCharacterId(null);
    },
  });

  const purposeMutation = useMutation({
    mutationFn: (next: string) => setGroupPurpose(next),
    onSuccess: async (response) => {
      if (!response.success) {
        showInviteMessage(response.error || "Unable to set the group purpose.");
      }
      await refetch();
    },
    onError: () => showInviteMessage("Unable to reach the group service."),
  });

  const joinRequestMutation = useMutation({
    mutationFn: (request: { leaderCharacterId: string; message: string }) =>
      requestToJoinGroup(request.leaderCharacterId, request.message),
    onMutate: ({ leaderCharacterId }) => {
      setPendingRequestLeaderId(leaderCharacterId);
      showInviteMessage("");
    },
    onSuccess: async (response) => {
      showInviteMessage(
        response.message ||
          response.error ||
          (response.success
            ? "Request sent to the group leader."
            : "Unable to send the request"),
      );
      await refetch();
    },
    onError: async () => {
      showInviteMessage("Unable to reach the group service");
      await refetch();
    },
    onSettled: () => setPendingRequestLeaderId(null),
  });

  const declineRequestMutation = useMutation({
    mutationFn: (characterId: string) => declineJoinRequest(characterId),
    onMutate: () => showInviteMessage(""),
    onSuccess: async (response) => {
      showInviteMessage(
        response.message ||
          response.error ||
          (response.success ? "Request declined." : "Unable to decline"),
      );
      await refetch();
    },
    onError: async () => {
      showInviteMessage("Unable to reach the group service");
      await refetch();
    },
  });

  const visibilityMutation = useMutation({
    mutationFn: (isPublic: boolean) => setGroupVisibility(isPublic),
    onSuccess: async (response) => {
      if (!response.success) {
        showInviteMessage(
          response.error || "Unable to update group visibility.",
        );
      }
      await refetch();
    },
    onError: () => showInviteMessage("Unable to reach the group service."),
  });

  const currentPlayer = data?.currentPlayer;
  const members = data?.group?.members ?? [];
  const candidates = data?.lfgCandidates ?? [];
  const publicGroups = data?.publicGroups ?? [];
  const selectedPublicGroup = publicGroups.find(
    (group) => group.leaderCharacterId === selectedPublicGroupLeaderId,
  );
  const selectedPublicGroupMembers = selectedPublicGroup?.members ?? [];
  // The player's own group comes back with the rest of them now, so it is
  // marked in the list rather than filtered out of it.
  const myPublicGroup = useMemo(() => {
    const myCharacterId = data?.currentPlayer?.characterId;
    if (!myCharacterId) return undefined;

    return data?.publicGroups?.find((group) =>
      group.members.some((member) => member.characterId === myCharacterId),
    );
  }, [data?.currentPlayer?.characterId, data?.publicGroups]);

  // Whatever the server has is what the leader's dropdown shows, preset or
  // typed, so an existing purpose comes back instead of an empty trigger.
  useEffect(() => {
    setPurpose((data?.group?.purpose ?? myPublicGroup?.purpose ?? "").trim());
  }, [data?.group?.purpose, myPublicGroup?.purpose]);
  const myCharacters = data?.myCharacters ?? [];
  const joinRequests = data?.joinRequests ?? [];
  const isLeader = data?.group?.isLeader === true;
  const groupBreakdown = data?.group?.bonusBreakdown;
  const groupUniqueClassRate = getUniqueClassRatePercent(groupBreakdown);
  const isGrouped = currentPlayer?.isGrouped === true;
  const canEditFlags = !isGrouped;
  const currentRealm =
    currentPlayer?.realm ??
    myCharacters.find((character) => character.isCurrent)?.realm ??
    myCharacters[0]?.realm ??
    0;
  const realmCharacters = useMemo(
    () =>
      currentRealm
        ? myCharacters.filter((character) => character.realm === currentRealm)
        : myCharacters,
    [currentRealm, myCharacters],
  );
  const classOptions = useMemo(
    () =>
      [
        ...(CLASS_IDS_BY_REALM[currentRealm] ?? []),
        ...(showBaseClasses
          ? (BASE_CLASS_IDS_BY_REALM[currentRealm] ?? [])
          : []),
      ].map((classId) => ({
        classId,
        label: getClassName(classId),
      })),
    [currentRealm, showBaseClasses],
  );

  // A base class left selected once its toggle is off would filter the list
  // from a button the player can no longer see.
  const toggleBaseClasses = () => {
    setShowBaseClasses((current) => {
      if (current) {
        const baseIds = new Set(BASE_CLASS_IDS_BY_REALM[currentRealm] ?? []);
        setSelectedClassIds((ids) => ids.filter((id) => !baseIds.has(id)));
      }
      return !current;
    });
  };

  const toggleClassFilter = (classId: number) => {
    setSelectedClassIds((current) =>
      current.includes(classId)
        ? current.filter((id) => id !== classId)
        : [...current, classId],
    );
  };
  const filteredCandidates = useMemo(() => {
    const normalizedSearch = searchText.trim().toLowerCase();

    return candidates.filter((candidate) => {
      if (
        selectedClassIds.length &&
        !selectedClassIds.includes(candidate.classId)
      ) {
        return false;
      }

      if (
        candidate.level < normalizedLevelFilter.min ||
        candidate.level > normalizedLevelFilter.max
      ) {
        return false;
      }

      if (!normalizedSearch) {
        return true;
      }

      return (
        candidate.name.toLowerCase().includes(normalizedSearch) ||
        getClassName(candidate.classId).toLowerCase().includes(normalizedSearch)
      );
    });
  }, [
    candidates,
    normalizedLevelFilter.max,
    normalizedLevelFilter.min,
    searchText,
    selectedClassIds,
  ]);
  // What the leader's tell says about the group the invite comes from. The
  // player never types this, so it has to read like something they would.
  const buildInviteMessage = () => {
    const levels = members.map((member) => member.level);
    const range = levels.length
      ? Math.min(...levels) === Math.max(...levels)
        ? `level ${Math.min(...levels)}`
        : `levels ${Math.min(...levels)}-${Math.max(...levels)}`
      : "";
    const groupPurpose = data?.group?.purpose?.trim();
    const details = [`${members.length}/${GROUP_CAPACITY}`, range, groupPurpose]
      .filter(Boolean)
      .join(", ");

    return `Want a group? We are ${details}. Invite incoming, accept if you are interested.`;
  };

  const buildJoinRequestMessage = () => {
    const me = currentPlayer;
    const who = me
      ? `Level ${me.level} ${getClassName(me.classId)}`
      : "A player";

    return `${who} here, room for one more? Happy to join if you have a spot.`;
  };

  const selectedClassLabel = !selectedClassIds.length
    ? "All Classes"
    : selectedClassIds.length === 1
      ? getClassName(selectedClassIds[0])
      : `${selectedClassIds.length} Classes`;
  const levelFilterLabel =
    normalizedLevelFilter.min === MIN_LEVEL &&
    normalizedLevelFilter.max === MAX_LEVEL
      ? "Any Level"
      : `Lvl ${normalizedLevelFilter.min}-${normalizedLevelFilter.max}`;

  // Requests are keyed by leader character id, so a solo player collects them
  // too — the tab follows the requests rather than the group.
  const showPendingTab = isLeader || joinRequests.length > 0;
  // Being in a group does not stop a player looking at the other groups or at
  // who is flagged, but flagging a character for group is not something a
  // grouped player can do, so that tab is the one that goes.
  const availableTabs = useMemo<GroupTab[]>(() => {
    const tabs: GroupTab[] = isGrouped
      ? ["groups", "players"]
      : ["characters", "groups", "players"];
    if (showPendingTab) tabs.push("pending");
    return tabs;
  }, [isGrouped, showPendingTab]);

  useEffect(() => {
    if (!availableTabs.includes(activeTab)) setActiveTab(availableTabs[0]);
  }, [activeTab, availableTabs]);

  const selectedSet = useMemo(
    () => new Set(selectedCharacterIds),
    [selectedCharacterIds],
  );

  const toggleCharacter = (characterId: string) => {
    if (!canEditFlags || replaceFlagsMutation.isPending) return;

    const character = myCharacters.find(
      (candidate) => candidate.characterId === characterId,
    );
    if (
      !character ||
      character.canFlagLfg === false ||
      character.lfgUnavailableReason ||
      character.isGrouped
    ) {
      return;
    }

    const nextCharacterIds = selectedCharacterIds.includes(characterId)
      ? selectedCharacterIds.filter((id) => id !== characterId)
      : [...selectedCharacterIds, characterId];

    setSelectedCharacterIds(nextCharacterIds);
    setFlagUpdateError("");
    replaceFlagsMutation.mutate({
      characterIds: nextCharacterIds,
      notesByCharacterId: flagNotesByCharacterId,
    });
  };

  const updateFlagNote = (characterId: string, note: string) => {
    setFlagNotesByCharacterId((current) => ({
      ...current,
      [characterId]: note.slice(0, 120),
    }));
  };

  const saveFlagNotes = () => {
    if (!canEditFlags || replaceFlagsMutation.isPending) return;

    setFlagUpdateError("");
    replaceFlagsMutation.mutate({
      characterIds: selectedCharacterIds,
      notesByCharacterId: flagNotesByCharacterId,
    });
  };

  const inviteCandidate = (
    candidate: GroupWindowCandidate,
    message?: string,
  ) => {
    if (!candidate.canInvite || inviteCandidateMutation.isPending) return;

    inviteCandidateMutation.mutate({
      characterId: candidate.characterId,
      message,
    });
  };

  const applyPurpose = (value: string) => {
    const next = value.trim().slice(0, PURPOSE_MAX_LENGTH);
    if (purposeMutation.isPending || next === purpose) return;

    setPurpose(next);
    purposeMutation.mutate(next);
  };

  const requestToJoin = (group: PublicGroup) => {
    if (joinRequestMutation.isPending) return;

    joinRequestMutation.mutate({
      leaderCharacterId: group.leaderCharacterId,
      message: buildJoinRequestMessage(),
    });
  };

  // An empty field is a player midway through typing, not level zero, so it
  // falls back to the end of the range it stands for rather than refusing the
  // deletion.
  const commitLevelFilter = (key: "min" | "max") => {
    const parsed = Number.parseInt(levelInputs[key].trim(), 10);
    const next = Number.isFinite(parsed)
      ? clampLevel(parsed)
      : key === "min"
        ? MIN_LEVEL
        : MAX_LEVEL;

    setLevelInputs((current) => ({ ...current, [key]: String(next) }));
    setLevelFilter((current) => ({ ...current, [key]: next }));
  };

  return (
    <BTWindowShell
      authStatus={authStatus}
      width={SIZE.Width}
      height={SIZE.Height}
      background="none"
      type={WindowType.Group}
      contentClassName="relative h-full w-full overflow-hidden p-0"
      showCornerIcons
    >
      <div
        className="ysabeau nine-slice-frame h-full w-full text-white"
        style={{ "--nine-slice-border": "9px" } as React.CSSProperties}
      >
        <div className="relative h-full w-full overflow-hidden">
          <div className="absolute inset-x-0 top-0 z-[2] px-[2px]">
            <div className="flex items-center justify-between gap-[12px]">
              <BTTabsN
                bare
                className="ml-[25px] block w-fit px-0 ysabeauBold"
                value={activeTab}
                onValueChange={(tab) => setActiveTab(tab as GroupTab)}
                tabs={availableTabs.map((tab) => ({
                  value: tab,
                  label: TAB_LABELS[tab],
                  badgeReview: tab === "pending" && joinRequests.length > 0,
                }))}
              />
              <div className="flex items-center gap-[8px] pr-[6px]">
                <BTIconTextButton
                  height={30}
                  icon={
                    <FaSyncAlt className={isFetching ? "animate-spin" : ""} />
                  }
                  onClick={() => void refetch()}
                  title="Refresh List"
                >
                  {isFetching ? "Refreshing" : "Refresh"}
                </BTIconTextButton>
                <BTProgressBar
                  percent={(members.length / GROUP_CAPACITY) * 100}
                  surface="embedded"
                  className="mr-[20px] h-[30px] w-[60px] rounded-md goldBorder text-center shadow-[inset_0_0_0_1px_rgba(0,0,0,0.65)]"
                  label={
                    <BTText size="text-sm">
                      {members.length} / {GROUP_CAPACITY}
                    </BTText>
                  }
                />
              </div>
            </div>

            {/* A leader's own controls get the row under the tabs, so the tab
                strip keeps its width whatever the purpose text is. */}
            {isLeader && (
              <div className="mt-[5px] grid grid-cols-3 items-center gap-[8px] pl-[25px] pr-[26px]">
                <div className="relative col-start-2 shrink-0 justify-self-center">
                  <BTMenuButton
                    surface="flat"
                    aria-label="Group purpose"
                    disabled={purposeMutation.isPending}
                    onClick={() => {
                      setPurposeDraft(purpose);
                      setOpenFilter((current) =>
                        current === "purpose" ? null : "purpose",
                      );
                    }}
                    className={cx(
                      // Fixed, not a minimum: a long purpose has to truncate
                      // inside the trigger rather than push the buttons
                      // beside it off a window that cannot grow.
                      "h-[30px] w-[144px] shrink-0 justify-between px-[10px] text-[13px]",
                      purpose && "border-[#8a734f]/80",
                    )}
                    title={purpose || "Say what this group is for"}
                  >
                    <span
                      className={cx(
                        "min-w-0 flex-1 truncate text-left",
                        purpose ? "text-btgold" : "text-neutral-300",
                      )}
                    >
                      {purpose || "Purpose"}
                    </span>
                    <FaChevronDown
                      size={9}
                      className="shrink-0 text-neutral-400"
                    />
                  </BTMenuButton>
                  {openFilter === "purpose" && (
                    <BTMenuItems
                      surface="flat"
                      className="absolute right-0 top-[34px] z-30 w-[212px] p-[4px]"
                    >
                      {GROUP_PURPOSES.map((option) => (
                        <BTMenuItemButton
                          key={option}
                          className={cx(
                            "justify-start text-left",
                            option === purpose && "text-btgold",
                          )}
                          onClick={() => {
                            applyPurpose(option);
                            setOpenFilter(null);
                          }}
                        >
                          {option}
                        </BTMenuItemButton>
                      ))}
                      <div className="my-[4px] border-t border-neutral-800" />
                      <div className="flex items-center gap-[5px] px-[4px] pb-[4px]">
                        <BTTextField
                          value={purposeDraft}
                          surface="flat"
                          maxLength={PURPOSE_MAX_LENGTH}
                          autoFocus
                          placeholder="Type your own..."
                          onChange={(event) =>
                            setPurposeDraft(event.target.value)
                          }
                          onKeyDown={(event) => {
                            event.stopPropagation();
                            if (event.key !== "Enter") return;
                            applyPurpose(purposeDraft);
                            setOpenFilter(null);
                          }}
                          className="h-[26px] min-w-0 flex-1 border px-[6px] text-[13px]"
                        />
                        <BTButton
                          variant="primary"
                          colorScheme="yellow"
                          surface="flat"
                          disabled={!purposeDraft.trim()}
                          onClick={() => {
                            applyPurpose(purposeDraft);
                            setOpenFilter(null);
                          }}
                          className="h-[26px] !min-w-0 px-[8px] text-[13px]"
                        >
                          Set
                        </BTButton>
                      </div>
                      <BTMenuItemButton
                        disabled={!purpose}
                        className="justify-start text-left"
                        onClick={() => {
                          setPurposeDraft("");
                          applyPurpose("");
                          setOpenFilter(null);
                        }}
                      >
                        Clear
                      </BTMenuItemButton>
                    </BTMenuItems>
                  )}
                </div>
                {data?.group?.isLeader && (
                  <BTButton
                    variant={data.group.isPublic ? "primary" : "toolbar"}
                    colorScheme={data.group.isPublic ? "yellow" : undefined}
                    surface="flat"
                    disabled={visibilityMutation.isPending}
                    onClick={() =>
                      visibilityMutation.mutate(!data.group.isPublic)
                    }
                    className="col-start-3 h-[30px] min-w-0 justify-self-end px-[10px]"
                    title={
                      data.group.isPublic
                        ? "Group is visible to LFG players. Click to hide it."
                        : "Group is hidden from LFG players. Click to list it."
                    }
                  >
                    {data.group.isPublic ? "Public" : "Private"}
                  </BTButton>
                )}
              </div>
            )}
          </div>

          <div
            className={cx(
              "absolute inset-x-0 bottom-0 flex gap-[8px] overflow-hidden px-[2px] pb-[2px]",
              isLeader ? "top-[79px]" : "top-[44px]",
            )}
          >
            {/* LEFT PANEL: My Group */}
            {SHOW_MY_GROUP_PANEL && (
              <BTPanel
                variant="embedded"
                className="flex h-full w-[228px] shrink-0 flex-col overflow-hidden"
              >
                <div className="flex items-center justify-between px-[4px] pb-[6px]">
                  <BTText bold size="text-sm" tone="gold" className="uppercase">
                    My Group
                  </BTText>
                  <BTChip
                    surface="flat"
                    tone="soft"
                    className="px-[7px] py-[2px] text-[13px]"
                  >
                    {members.length}/{GROUP_CAPACITY}
                  </BTChip>
                </div>
                <BTContentWell
                  surface="embedded"
                  className="min-h-0 flex-1 overflow-hidden rounded-md goldBorder bg-black/15"
                >
                  <div className="h-full overflow-y-auto">
                    {members.length ? (
                      members.map((member) => (
                        <GroupMemberCard
                          key={member.characterId}
                          member={member}
                        />
                      ))
                    ) : (
                      <BTEmptyState className="h-full">
                        Not in a group yet.
                      </BTEmptyState>
                    )}
                  </div>
                </BTContentWell>
                <div className="mt-[8px] rounded-md goldBorder bg-black/25 px-[10px] py-[9px]">
                  <BTText size="text-sm" tone="muted" className="uppercase">
                    Group XP Bonus
                  </BTText>
                  <div className="mt-[4px] flex items-end gap-[8px]">
                    <BTText
                      bold
                      size="text-2xl"
                      tone="success"
                      className="leading-none"
                    >
                      +{formatPercent(data?.group?.bonusPercent)}
                    </BTText>
                    {data?.group?.lfgBufferBonusPercent ? (
                      <BTText
                        tone="warning"
                        size="text-sm"
                        className="pb-[2px]"
                      >
                        +{formatPercent(data.group.lfgBufferBonusPercent)} LFG
                      </BTText>
                    ) : null}
                  </div>
                  <BTTooltip
                    tooltip={`${formatPercent(groupBreakdown?.groupSizeBonusPercent)} group size + ${groupBreakdown?.uniqueClassCount ?? 0} unique classes x ${formatPercent(groupUniqueClassRate)} = ${formatPercent(groupBreakdown?.uniqueClassBonusPercent)} class bonus; ${formatPercent(groupBreakdown?.totalBonusPercent)} total`}
                  >
                    <div className="mt-[8px] grid grid-cols-2 gap-[6px]">
                      <div className="border border-neutral-900 bg-black/40 px-[7px] py-[5px]">
                        <BTText as="div" tone="subtle" size="text-sm">
                          Size
                        </BTText>
                        <BTText as="div" tone="default" size="text-sm">
                          {formatPercent(groupBreakdown?.groupSizeBonusPercent)}
                        </BTText>
                      </div>
                      <div className="border border-neutral-900 bg-black/40 px-[7px] py-[5px]">
                        <BTText as="div" tone="subtle" size="text-sm">
                          Class
                        </BTText>
                        <BTText as="div" tone="default" size="text-sm">
                          {formatPercent(
                            groupBreakdown?.uniqueClassBonusPercent,
                          )}
                        </BTText>
                      </div>
                    </div>
                  </BTTooltip>
                </div>
                {data?.group?.isLeader && (
                  <div className="mt-[8px] border-t border-neutral-800 pt-[8px]">
                    <BTText
                      as="div"
                      size="text-sm"
                      tone="muted"
                      className="mb-[5px] uppercase"
                    >
                      Group Visibility
                    </BTText>
                    <div className="flex gap-[5px]">
                      {([true, false] as const).map((isPublic) => (
                        <BTButton
                          key={String(isPublic)}
                          variant={
                            data.group.isPublic === isPublic
                              ? "primary"
                              : "toolbar"
                          }
                          colorScheme={isPublic ? "yellow" : undefined}
                          surface="flat"
                          disabled={visibilityMutation.isPending}
                          onClick={() => visibilityMutation.mutate(isPublic)}
                          className="h-[24px] flex-1 min-w-0 px-[4px]"
                          title={
                            isPublic
                              ? "Visible to LFG players"
                              : "Hidden from LFG players"
                          }
                        >
                          {isPublic ? "Public" : "Private"}
                        </BTButton>
                      ))}
                    </div>
                  </div>
                )}
              </BTPanel>
            )}

            {/* RIGHT PANEL: My Characters / Groups / Players LFG */}
            <BTPanel
              variant="embedded"
              className="relative flex min-h-0 flex-1 flex-col overflow-hidden text-left"
            >
              {activeTab === "players" ? (
                <>
                  <div className="mb-[10px] flex h-[32px] shrink-0 items-center gap-[8px]">
                    <label className="flex h-[32px] flex-1 items-center gap-[8px] rounded-md goldBorder bg-black/35 px-[10px] focus-within:border-[#8a734f]">
                      <FaSearch
                        size={12}
                        className="shrink-0 text-neutral-400"
                      />
                      <input
                        value={searchText}
                        onChange={(event) => setSearchText(event.target.value)}
                        className="h-full min-w-0 flex-1 bg-transparent text-[13px] text-neutral-100 outline-none placeholder:text-neutral-400"
                        placeholder="Search by name or class..."
                      />
                    </label>

                    <div className="relative shrink-0">
                      <BTMenuButton
                        surface="flat"
                        onClick={() =>
                          setOpenFilter((current) =>
                            current === "class" ? null : "class",
                          )
                        }
                        className={cx(
                          "h-[32px] min-w-[136px] justify-between px-[10px] text-[13px]",
                          selectedClassIds.length > 0 && "border-[#8a734f]/80",
                        )}
                      >
                        <span
                          className={
                            selectedClassIds.length > 0
                              ? "text-btgold"
                              : "text-neutral-300"
                          }
                        >
                          {selectedClassLabel}
                        </span>
                        <FaChevronDown size={9} className="text-neutral-400" />
                      </BTMenuButton>
                      {openFilter === "class" && (
                        // A grid of toggles rather than a list: picking the
                        // three classes a group is short of is one visit here
                        // instead of three, and every class is on screen at
                        // once.
                        <BTMenuItems
                          surface="flat"
                          className="absolute right-0 top-[36px] z-30 max-h-[300px] w-[330px] overflow-y-auto p-[7px]"
                        >
                          {/* Shares the class grid's columns so All is exactly
                              one class button wide. */}
                          <div className="mb-[7px] grid grid-cols-3 items-center gap-[5px]">
                            <BTButton
                              variant={showBaseClasses ? "primary" : "toolbar"}
                              colorScheme={
                                showBaseClasses ? "yellow" : undefined
                              }
                              surface="flat"
                              onClick={toggleBaseClasses}
                              className="col-span-2 h-[24px] min-w-0 px-[6px] text-[12px]"
                              title="Also list the starter classes players have before they specialise."
                            >
                              Show Base Classes
                            </BTButton>
                            <BTButton
                              variant="toolbar"
                              surface="flat"
                              disabled={!selectedClassIds.length}
                              onClick={() => setSelectedClassIds([])}
                              // Disabled, its tooltip wraps it in a span, so it
                              // only fills its column if both are told to.
                              fullWidth
                              className="h-[24px] w-full min-w-0 px-[4px] text-[12px]"
                              title="Show every class again"
                            >
                              All
                            </BTButton>
                          </div>
                          {classOptions.length ? (
                            <div className="grid grid-cols-3 gap-[5px]">
                              {classOptions.map((option) => {
                                const active = selectedClassIds.includes(
                                  option.classId,
                                );

                                return (
                                  <BTButton
                                    key={option.classId}
                                    variant={active ? "primary" : "toolbar"}
                                    colorScheme={active ? "yellow" : undefined}
                                    surface="flat"
                                    aria-pressed={active}
                                    onClick={() =>
                                      toggleClassFilter(option.classId)
                                    }
                                    className="h-[24px] min-w-0 truncate px-[4px] text-[12px]"
                                    title={option.label}
                                  >
                                    {option.label}
                                  </BTButton>
                                );
                              })}
                            </div>
                          ) : (
                            <BTEmptyState className="h-[32px]">
                              Realm unavailable
                            </BTEmptyState>
                          )}
                        </BTMenuItems>
                      )}
                    </div>

                    <div className="relative shrink-0">
                      <BTMenuButton
                        surface="flat"
                        onClick={() =>
                          setOpenFilter((current) =>
                            current === "level" ? null : "level",
                          )
                        }
                        className={cx(
                          "h-[32px] min-w-[112px] justify-between px-[10px] text-[13px]",
                          (normalizedLevelFilter.min !== MIN_LEVEL ||
                            normalizedLevelFilter.max !== MAX_LEVEL) &&
                            "border-[#8a734f]/80",
                        )}
                      >
                        <span
                          className={
                            normalizedLevelFilter.min !== MIN_LEVEL ||
                            normalizedLevelFilter.max !== MAX_LEVEL
                              ? "text-btgold"
                              : "text-neutral-300"
                          }
                        >
                          {levelFilterLabel}
                        </span>
                        <FaChevronDown size={9} className="text-neutral-400" />
                      </BTMenuButton>
                      {openFilter === "level" && (
                        <BTMenuItems
                          surface="flat"
                          className="absolute right-0 top-[36px] z-30 w-[190px] p-[10px]"
                        >
                          <div className="mb-[8px] grid grid-cols-2 gap-[8px]">
                            <label className="text-[13px] text-neutral-400">
                              Min
                              <BTTextField
                                type="number"
                                min={MIN_LEVEL}
                                max={MAX_LEVEL}
                                value={levelInputs.min}
                                surface="flat"
                                onChange={(event) =>
                                  setLevelInputs((current) => ({
                                    ...current,
                                    min: event.target.value,
                                  }))
                                }
                                onBlur={() => commitLevelFilter("min")}
                                onKeyDown={(event) => {
                                  event.stopPropagation();
                                  if (event.key !== "Enter") return;
                                  event.currentTarget.blur();
                                }}
                                onFocus={(event) => event.target.select()}
                                className="mt-[3px] h-[26px] w-full border px-[6px] text-[13px]"
                              />
                            </label>
                            <label className="text-[13px] text-neutral-400">
                              Max
                              <BTTextField
                                type="number"
                                min={MIN_LEVEL}
                                max={MAX_LEVEL}
                                value={levelInputs.max}
                                surface="flat"
                                onChange={(event) =>
                                  setLevelInputs((current) => ({
                                    ...current,
                                    max: event.target.value,
                                  }))
                                }
                                onBlur={() => commitLevelFilter("max")}
                                onKeyDown={(event) => {
                                  event.stopPropagation();
                                  if (event.key !== "Enter") return;
                                  event.currentTarget.blur();
                                }}
                                onFocus={(event) => event.target.select()}
                                className="mt-[3px] h-[26px] w-full border px-[6px] text-[13px]"
                              />
                            </label>
                          </div>
                          <div className="flex gap-[6px]">
                            <BTButton
                              variant="toolbar"
                              surface="flat"
                              onClick={() =>
                                setLevelFilter({
                                  min: MIN_LEVEL,
                                  max: MAX_LEVEL,
                                })
                              }
                              className="h-[24px] flex-1 min-w-0 px-0"
                            >
                              Reset
                            </BTButton>
                            <BTButton
                              variant="primary"
                              colorScheme="yellow"
                              surface="flat"
                              onClick={() => setOpenFilter(null)}
                              className="h-[24px] flex-1 min-w-0 px-0"
                            >
                              Done
                            </BTButton>
                          </div>
                        </BTMenuItems>
                      )}
                    </div>
                  </div>

                  <div
                    className={cx(
                      CANDIDATE_ROW_GRID,
                      "mb-[6px] shrink-0 gap-[10px] px-[9px] text-[13px] uppercase text-neutral-400",
                    )}
                  >
                    <div />
                    <div>Players Looking for Group</div>
                    <div>Buffer</div>
                    <div className="flex items-center gap-[5px]">
                      XP Bonus
                      <InfoHint>
                        <BonusInfoText />
                      </InfoHint>
                    </div>
                    <div className="text-center">Action</div>
                  </div>

                  <BTContentWell
                    surface="embedded"
                    className="min-h-0 flex-1 overflow-hidden rounded-md goldBorder bg-black/15"
                  >
                    <div className="h-full overflow-y-auto">
                      {isLoading ? (
                        <BTEmptyState className="h-full">
                          Searching...
                        </BTEmptyState>
                      ) : filteredCandidates.length ? (
                        filteredCandidates.map((candidate) => (
                          <CandidateRow
                            key={candidate.characterId}
                            candidate={candidate}
                            inviteDisabled={
                              !candidate.canInvite ||
                              inviteCandidateMutation.isPending
                            }
                            invitePending={
                              pendingInviteCharacterId === candidate.characterId
                            }
                            onInvite={() => inviteCandidate(candidate)}
                            onInviteWithInfo={() =>
                              inviteCandidate(candidate, buildInviteMessage())
                            }
                            inviteWithInfoTitle={`Sends a tell first: "${buildInviteMessage()}"`}
                          />
                        ))
                      ) : (
                        <BTEmptyState className="h-full">
                          No players match these filters.
                        </BTEmptyState>
                      )}
                    </div>
                  </BTContentWell>
                  <div className="mt-[6px] h-[18px] shrink-0 truncate text-[13px] leading-[18px] text-neutral-400">
                    {inviteMessage}
                  </div>
                </>
              ) : activeTab === "pending" ? (
                <>
                  <div className="mb-[9px] flex shrink-0 items-center justify-between">
                    <BTText size="text-sm" tone="default">
                      Players Waiting on You
                    </BTText>
                    <BTText size="text-sm" tone="muted">
                      {`${joinRequests.length} pending`}
                    </BTText>
                  </div>

                  <div
                    className={cx(
                      PENDING_ROW_GRID,
                      "mb-[6px] shrink-0 gap-[10px] px-[9px] text-[13px] uppercase text-neutral-400",
                    )}
                  >
                    <div />
                    <div>Players Requesting to Join</div>
                    <div>Expires</div>
                    <div className="text-center">Action</div>
                  </div>

                  <BTContentWell
                    surface="embedded"
                    className="min-h-0 flex-1 overflow-hidden rounded-md goldBorder bg-black/15"
                  >
                    <div className="h-full overflow-y-auto">
                      {isLoading ? (
                        <BTEmptyState className="h-full">
                          Searching...
                        </BTEmptyState>
                      ) : joinRequests.length ? (
                        joinRequests.map((request) => (
                          <JoinRequestRow
                            key={request.requestId}
                            request={request}
                            inviteDisabled={inviteCandidateMutation.isPending}
                            invitePending={
                              pendingInviteCharacterId === request.characterId
                            }
                            declineDisabled={declineRequestMutation.isPending}
                            onInvite={() =>
                              inviteCandidateMutation.mutate({
                                characterId: request.characterId,
                              })
                            }
                            onDecline={() =>
                              declineRequestMutation.mutate(request.characterId)
                            }
                          />
                        ))
                      ) : (
                        <BTEmptyState className="h-full">
                          Nobody is waiting to join right now.
                        </BTEmptyState>
                      )}
                    </div>
                  </BTContentWell>
                  <div className="mt-[6px] h-[18px] shrink-0 truncate text-[13px] leading-[18px] text-neutral-400">
                    {inviteMessage}
                  </div>
                </>
              ) : activeTab === "groups" ? (
                <>
                  <div className="mb-[9px] flex shrink-0 items-center justify-between">
                    <BTText size="text-sm" tone="default">
                      Public Groups
                    </BTText>
                    <BTText size="text-sm" tone="muted">
                      {`${publicGroups.length} available`}
                    </BTText>
                  </div>
                  <div
                    className={cx(
                      PUBLIC_GROUP_ROW_GRID,
                      "mb-[6px] shrink-0 px-[9px] text-[13px] uppercase text-neutral-400",
                    )}
                  >
                    <div>Group / Leader Zone</div>
                    <div>Levels</div>
                    <div className="text-right">Members</div>
                    <div />
                  </div>
                  <div className="flex min-h-0 flex-1 flex-col gap-[8px]">
                    <BTContentWell
                      surface="embedded"
                      className="min-h-0 flex-1 overflow-hidden rounded-md goldBorder bg-black/15"
                    >
                      <div className="h-full overflow-y-auto">
                        {publicGroups.length ? (
                          publicGroups.map((group) => (
                            <PublicGroupRow
                              key={
                                group.leaderCharacterId ??
                                `${group.leaderName}-${group.leaderZoneName}`
                              }
                              group={group}
                              selected={
                                group.leaderCharacterId ===
                                selectedPublicGroupLeaderId
                              }
                              onSelect={() =>
                                setSelectedPublicGroupLeaderId(
                                  group.leaderCharacterId,
                                )
                              }
                              isMine={group === myPublicGroup}
                              isGrouped={isGrouped}
                              requestDisabled={
                                group === myPublicGroup ||
                                isGrouped ||
                                group.memberCount >= group.capacity ||
                                joinRequestMutation.isPending
                              }
                              requestPending={
                                pendingRequestLeaderId ===
                                group.leaderCharacterId
                              }
                              onRequestToJoin={() => requestToJoin(group)}
                            />
                          ))
                        ) : (
                          <BTEmptyState className="h-full">
                            No public groups are recruiting right now.
                          </BTEmptyState>
                        )}
                      </div>
                    </BTContentWell>
                    {/* A full group is eight players, so its members fit the
                        width of the list they came from as four by two. */}
                    <BTContentWell
                      surface="embedded"
                      className="h-[158px] shrink-0 overflow-hidden rounded-md goldBorder bg-black/15 p-[7px]"
                    >
                      {selectedPublicGroup ? (
                        <>
                          <div className="mb-[6px] flex items-center justify-between gap-[8px]">
                            <BTText tone="gold" size="text-sm" truncate>
                              {selectedPublicGroup.leaderName}&apos;s Group
                            </BTText>
                            <BTText tone="muted" size="text-sm" truncate>
                              {selectedPublicGroup.leaderZoneName} ·{" "}
                              {selectedPublicGroupMembers.length} members
                            </BTText>
                          </div>
                          <div className="grid h-[calc(100%-26px)] grid-cols-4 grid-rows-2 gap-[6px]">
                            {selectedPublicGroupMembers.map((member) => (
                              <div
                                key={member.characterId}
                                className="flex min-w-0 items-center gap-[6px] border border-neutral-900 bg-black/35 px-[6px] py-[5px]"
                              >
                                <IconTile classId={member.classId} small />
                                <div className="min-w-0">
                                  <BTText
                                    as="div"
                                    tone={member.isLeader ? "gold" : "default"}
                                    size="text-sm"
                                    truncate
                                    title={`${member.name}${formatGuildSuffix(member.guildName)}`}
                                  >
                                    {member.isLeader ? "♛ " : ""}
                                    {member.name}
                                  </BTText>
                                  <BTText
                                    as="div"
                                    tone="muted"
                                    size="text-sm"
                                    truncate
                                  >
                                    Level {member.level}{" "}
                                    {getClassName(member.classId)}
                                  </BTText>
                                </div>
                              </div>
                            ))}
                          </div>
                        </>
                      ) : (
                        <BTEmptyState className="h-full">
                          Select a group to view its members.
                        </BTEmptyState>
                      )}
                    </BTContentWell>
                  </div>
                </>
              ) : (
                <>
                  <div className="mb-[9px] flex shrink-0 items-center justify-between">
                    <BTText size="text-sm" tone="default">
                      Flag Characters Looking for Group
                    </BTText>
                    <BTText size="text-sm" tone="muted">
                      {replaceFlagsMutation.isPending
                        ? "Saving..."
                        : `${
                            realmCharacters.filter((character) =>
                              selectedSet.has(character.characterId),
                            ).length
                          } active`}
                    </BTText>
                  </div>
                  <BTContentWell
                    surface="embedded"
                    className="min-h-0 flex-1 overflow-hidden rounded-md goldBorder bg-black/15 p-[6px]"
                  >
                    <div className="h-full overflow-y-auto">
                      {realmCharacters.map((character) => (
                        <CharacterFlagRow
                          key={character.characterId}
                          character={character}
                          selected={selectedSet.has(character.characterId)}
                          disabled={
                            !canEditFlags || replaceFlagsMutation.isPending
                          }
                          note={
                            flagNotesByCharacterId[character.characterId] ?? ""
                          }
                          onToggle={() =>
                            toggleCharacter(character.characterId)
                          }
                          onNoteChange={(note) =>
                            updateFlagNote(character.characterId, note)
                          }
                          onNoteCommit={saveFlagNotes}
                        />
                      ))}
                    </div>
                  </BTContentWell>
                  {flagUpdateError && (
                    <BTText
                      as="div"
                      size="text-sm"
                      tone="danger"
                      className="mt-[6px] shrink-0 truncate"
                    >
                      {flagUpdateError}
                    </BTText>
                  )}
                </>
              )}
            </BTPanel>
          </div>
        </div>
      </div>
    </BTWindowShell>
  );
}
