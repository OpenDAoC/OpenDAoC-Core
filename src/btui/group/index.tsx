import "../shared.css";
import "react-toastify/dist/ReactToastify.css";
import { useEffect, useMemo, useState } from "react";
import { useMutation, useQuery } from "@tanstack/react-query";
import {
  FaChevronDown,
  FaCrown,
  FaInfoCircle,
  FaSearch,
  FaSyncAlt,
  FaTimes,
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
import { WindowType } from "../../util";
import { eCharacterClass } from "../../utils/eCharacterClass";
import BTUIWindow from "../components/BTUIWindow";
import { usePlayerInfo } from "../components/PlayerInfoProvider";
import {
  getGroupWindow,
  GroupBonusBreakdown,
  GroupWindowCandidate,
  GroupWindowCharacter,
  GroupWindowMember,
  inviteGroupCandidate,
  replaceGroupLfgFlags,
} from "../api/group";

const SIZE = {
  Width: 870,
  Height: 580,
};

const GROUP_CAPACITY = 8;
const MIN_LEVEL = 1;
const MAX_LEVEL = 50;
const serifText = "[font-family:Georgia,Times_New_Roman,serif]";
const formatPercent = (value?: number) => `${Math.round((value ?? 0) * 100)}%`;
const formatBufferPercent = (value?: number) =>
  `${Math.round((value ?? 0) * 100)}%`;
const getClassName = (classId: number) =>
  eCharacterClass[classId] || `Class ${classId}`;
const getUniqueClassRatePercent = (breakdown?: GroupBonusBreakdown) =>
  breakdown?.uniqueClassCount
    ? breakdown.uniqueClassBonusPercent / breakdown.uniqueClassCount
    : 0;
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
const HIBERNIA_CLASS_SPRITE_COLUMNS = 12;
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

function StonePanel({
  children,
  className = "",
}: {
  children: React.ReactNode;
  className?: string;
}) {
  return (
    <div
      className={`overflow-hidden border border-[#302c27] bg-[linear-gradient(180deg,#171615,#0f0e0d)] shadow-[inset_0_0_0_1px_#050505,inset_0_1px_0_rgba(255,255,255,0.048),inset_0_0_30px_rgba(0,0,0,0.84)] ${className}`}
      style={{
        backgroundImage:
          "radial-gradient(circle at 18% 16%, rgba(255,255,255,0.03), transparent 18%), radial-gradient(circle at 78% 66%, rgba(255,255,255,0.02), transparent 24%), linear-gradient(180deg,#171615,#0f0e0d)",
      }}
    >
      <div className="pointer-events-none absolute inset-[4px] border border-[#211f1c]" />
      <div className="pointer-events-none absolute left-[5px] right-[5px] top-[5px] h-px bg-[#4b453c] opacity-55" />
      <div className="pointer-events-none absolute bottom-[5px] left-[5px] right-[5px] h-px bg-black opacity-65" />
      <div className="pointer-events-none absolute right-[2px] top-[2px] h-[26px] w-[26px] border-l border-[#2a2723] bg-[#11100f] opacity-80 [clip-path:polygon(100%_0,100%_100%,0_0)]" />
      <div className="pointer-events-none absolute left-[3px] top-[3px] h-[12px] w-[12px] border-l border-t border-[#5a5146] opacity-45" />
      <div className="pointer-events-none absolute right-[3px] top-[3px] h-[12px] w-[12px] border-r border-t border-[#5a5146] opacity-45" />
      <div className="pointer-events-none absolute bottom-[3px] left-[3px] h-[12px] w-[12px] border-b border-l border-[#5a5146] opacity-35" />
      <div className="pointer-events-none absolute bottom-[3px] right-[3px] h-[12px] w-[12px] border-b border-r border-[#5a5146] opacity-35" />
      {children}
    </div>
  );
}

function FrameTrim() {
  const cornerClass =
    "pointer-events-none absolute h-[24px] w-[24px] border-[#675f52] opacity-70";
  const slashClass =
    "pointer-events-none absolute h-px w-[28px] bg-[#675f52] opacity-55";
  const tabRailClass =
    "pointer-events-none absolute top-[48px] h-px bg-[#5a5146] opacity-70";

  return (
    <>
      <div
        className={`${cornerClass} left-[4px] top-[4px] border-l border-t`}
      />
      <div
        className={`${slashClass} left-[3px] top-[14px] origin-left -rotate-45`}
      />
      <div
        className={`${cornerClass} right-[4px] top-[4px] border-r border-t`}
      />
      <div
        className={`${slashClass} right-[3px] top-[14px] origin-right rotate-45`}
      />
      <div
        className={`${cornerClass} bottom-[4px] left-[4px] border-b border-l`}
      />
      <div
        className={`${slashClass} bottom-[14px] left-[3px] origin-left rotate-45`}
      />
      <div
        className={`${cornerClass} bottom-[4px] right-[4px] border-b border-r`}
      />
      <div
        className={`${slashClass} bottom-[14px] right-[3px] origin-right -rotate-45`}
      />
      <div className={`${tabRailClass} left-[10px] w-[276px]`} />
      <div className={`${tabRailClass} right-[10px] w-[278px]`} />
      <div className="pointer-events-none absolute left-[294px] top-[36px] h-[8px] w-[8px] rotate-45 border-b border-l border-[#5a5146] opacity-70" />
      <div className="pointer-events-none absolute right-[294px] top-[36px] h-[8px] w-[8px] rotate-45 border-r border-t border-[#5a5146] opacity-70" />
      <div className="pointer-events-none absolute left-[10px] right-[10px] top-[53px] h-px bg-black opacity-65" />
    </>
  );
}

function TabButton({
  active,
  disabled,
  children,
  onClick,
}: {
  active: boolean;
  disabled?: boolean;
  children: React.ReactNode;
  onClick: () => void;
}) {
  return (
    <div className="relative h-[42px] w-[170px]">
      <button
        type="button"
        disabled={disabled}
        onClick={onClick}
        className={`absolute inset-0 flex items-center justify-center border bg-[linear-gradient(180deg,#2a2722,#141311)] ${serifText} text-[13px] outline-none shadow-[inset_0_1px_0_rgba(255,255,255,0.055),inset_0_0_0_1px_#060606] disabled:opacity-45 ${
          active
            ? "border-[#6a5f4c] text-[#d2c5ad]"
            : "border-[#3f3931] text-[#8f877b] hover:text-[#bdb3a2]"
        }`}
        aria-label="Group tab"
        style={{
          clipPath:
            "polygon(8px 0, calc(100% - 8px) 0, 100% 8px, 100% 100%, 0 100%, 0 8px)",
        }}
      >
        {children}
      </button>
    </div>
  );
}

function IconTile({
  classId,
  small = false,
}: {
  classId: number;
  small?: boolean;
}) {
  const { Icon, color, glow, imageSrc, sprite } = getClassGlyph(classId);
  const iconSize = small ? 24 : 28;
  const tileSize = small ? 37 : 40;
  const tileClass = small ? "h-[37px] w-[37px]" : "h-[40px] w-[40px]";

  if (sprite) {
    return (
      <div
        className={`relative shrink-0 overflow-hidden ${tileClass}`}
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
        className={`relative flex shrink-0 items-center justify-center overflow-hidden ${tileClass}`}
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
      className={`relative flex shrink-0 items-center justify-center overflow-hidden border border-[#4a4740] bg-[radial-gradient(circle_at_50%_48%,#171717_0%,#080808_58%,#020202_100%)] shadow-[inset_0_0_0_1px_#1f1d1a,inset_0_1px_0_rgba(255,255,255,0.08)] ${
        small ? "h-[34px] w-[34px]" : "h-[40px] w-[40px]"
      }`}
    >
      <div
        className="pointer-events-none absolute inset-[5px] opacity-18 blur-[5px]"
        style={{ backgroundColor: glow }}
      />
      <Icon
        size={iconSize}
        className="relative opacity-78 [filter:brightness(0.92)_contrast(0.82)_saturate(0.68)_drop-shadow(0_1px_1px_#000)]"
        color={color}
      />
    </div>
  );
}

function FilterButton({
  label,
  active = false,
  onClick,
}: {
  label: string;
  active?: boolean;
  onClick: () => void;
}) {
  return (
    <button
      type="button"
      onClick={onClick}
      className={`flex h-[26px] w-[104px] items-center justify-between border bg-[linear-gradient(180deg,#1d1b19,#11100f)] px-[8px] ${serifText} text-[11px] shadow-[inset_0_1px_0_rgba(255,255,255,0.04),inset_0_0_0_1px_#080808] ${
        active
          ? "border-[#7c6941] text-[#d6c38d]"
          : "border-[#39342e] text-[#afa493] hover:border-[#5a5146] hover:text-[#d0c5b6]"
      }`}
    >
      <span className="truncate">{label}</span>
      <FaChevronDown size={10} className="text-[#aaa193]" />
    </button>
  );
}

function InfoHint({ children }: { children: React.ReactNode }) {
  return (
    <div className="group relative flex items-center">
      <button
        type="button"
        className="flex h-[16px] w-[16px] items-center justify-center border border-[#51483a] bg-[#151311] text-[#a99f90] shadow-[inset_0_1px_0_rgba(255,255,255,0.04),inset_0_0_0_1px_#050505] hover:border-[#7c6941] hover:text-[#d9c58b]"
        aria-label="Bonus details"
      >
        <FaInfoCircle size={10} />
      </button>
      <div className="pointer-events-none absolute right-0 top-[20px] z-40 hidden w-[250px] whitespace-normal border border-[#5a4f3e] bg-[#0d0c0b] p-[8px] text-left text-[11px] leading-[14px] text-[#c9beac] shadow-[0_10px_22px_rgba(0,0,0,0.72),inset_0_0_0_1px_#050505] group-hover:block">
        {children}
      </div>
    </div>
  );
}

function BonusInfoText() {
  return (
    <>
      <div className="mb-[4px] text-[#d8c389]">XP Bonus</div>
      <div>
        Size comes from group size. Class comes from unique classes. Candidate
        rows show the extra bonus that player would add to your current group.
      </div>
      <div className="mt-[5px] text-[#b9ad82]">
        LFG Buffer is wait credit earned while flagged for group. A full buffer
        can add the LFG XP bonus once grouped.
      </div>
    </>
  );
}

function GroupMemberCard({ member }: { member: GroupWindowMember }) {
  const bufferLabel =
    member.lfgBufferPercent >= 1
      ? "Wait 100%"
      : `Wait ${formatBufferPercent(member.lfgBufferPercent)}`;

  return (
    <div className="relative mb-[4px] grid h-[49px] w-full grid-cols-[42px_1fr_40px] items-center gap-[5px] overflow-hidden px-[5px]">
      <img
        src="/client/btui/group-icons/left-member-row-bg.webp"
        alt=""
        draggable={false}
        className="pointer-events-none absolute inset-0 z-0 h-full w-full object-fill"
      />
      <div className="relative z-10">
        <IconTile classId={member.classId} small />
      </div>
      <div className="relative z-10 min-w-0 text-left">
        <div className="truncate text-[13px] leading-[15px] text-[#ad854e] [text-shadow:0_1px_0_#000]">
          {member.name}
        </div>
        <div className="truncate text-[10px] leading-[12px] text-[#a89e90]">
          Level {member.level} {getClassName(member.classId)}
        </div>
      </div>
      <div className="relative z-10 text-right">
        <div className="flex items-center justify-end gap-[2px] text-[10px] leading-[12px] text-[#4d9f40]">
          {member.isLeader && <FaCrown size={9} className="text-[#b99a45]" />}+
          {formatPercent(member.bonusContributionPercent)}
        </div>
        <div
          className="text-[9px] leading-[11px] text-[#b0a596]"
          title="LFG Buffer wait credit earned while flagged for group."
        >
          {bufferLabel}
        </div>
      </div>
    </div>
  );
}

function CandidateRow({
  candidate,
  inviteDisabled,
  invitePending,
  onInvite,
}: {
  candidate: GroupWindowCandidate;
  inviteDisabled: boolean;
  invitePending: boolean;
  onInvite: () => void;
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
      className="relative grid h-[58px] w-full grid-cols-[42px_minmax(0,1fr)_68px_118px_64px] items-center gap-[7px] border border-[#342f29] bg-[linear-gradient(180deg,#211f1d_0%,#181614_52%,#11100f_100%)] px-[6px] shadow-[inset_0_1px_0_rgba(255,255,255,0.034),inset_0_0_0_1px_#080808,0_1px_0_rgba(0,0,0,0.5)]"
      style={{
        clipPath:
          "polygon(0 0, calc(100% - 10px) 0, 100% 10px, 100% calc(100% - 10px), calc(100% - 10px) 100%, 0 100%)",
      }}
    >
      <div className="pointer-events-none absolute left-[4px] right-[4px] top-[3px] h-px bg-[#4b453c] opacity-20" />
      <div className="pointer-events-none absolute bottom-[2px] left-[4px] right-[4px] h-px bg-black opacity-34" />
      <div className="pointer-events-none absolute inset-[4px] border border-[#151412] opacity-40" />
      <div className="pointer-events-none absolute right-[5px] top-[5px] h-[9px] w-[9px] border-r border-t border-[#5a5146] opacity-22" />
      <div className="pointer-events-none absolute bottom-[5px] right-[5px] h-[9px] w-[9px] border-b border-r border-black opacity-30" />
      <IconTile classId={candidate.classId} small />
      <div className="min-w-0 text-left">
        <div className="truncate text-[14px] leading-[16px] text-[#ad854e] [text-shadow:0_1px_0_#000]">
          {candidate.name}
        </div>
        <div className="truncate text-[12px] leading-[14px] text-[#a89e90]">
          Level {candidate.level} {getClassName(candidate.classId)}
        </div>
        {note ? (
          <div
            className="truncate text-[10px] leading-[12px] text-[#c6b27b]"
            title={note}
          >
            "{note}"
          </div>
        ) : showContactCharacter ? (
          <div className="truncate text-[10px] leading-[12px] text-[#c6b27b]">
            Currently online as {contactCharacterName}
          </div>
        ) : null}
      </div>
      <div
        className="text-left text-[11px] leading-[13px] text-[#afa493]"
        title="LFG Buffer wait credit earned while this character is flagged for group. A full buffer can add the LFG XP bonus once grouped."
      >
        <div className="text-[#7d7468]">Buffer</div>
        <div className="text-[#c6b27b]">
          {paused ? "Paused" : formatBufferPercent(candidate.lfgBufferPercent)}
        </div>
      </div>
      <div
        className="grid h-[36px] grid-cols-[38px_1fr] items-center gap-[5px] border border-[#2a2622] bg-[#11100f] px-[5px] text-left [text-shadow:0_1px_0_#000]"
        title={bonusFormula}
      >
        <div className="text-center text-[16px] leading-[18px] text-[#4d9f40]">
          +{formatPercent(candidate.bonusDeltaPercent)}
        </div>
        <div className="text-[11px] leading-[13px] text-[#b0a596]">
          <div>
            Size {formatPercent(projectedBreakdown?.groupSizeBonusPercent)}
          </div>
          <div>
            Class {formatPercent(projectedBreakdown?.uniqueClassBonusPercent)}
          </div>
        </div>
      </div>
      <button
        type="button"
        disabled={inviteDisabled}
        onClick={onInvite}
        className={`h-[28px] w-[64px] border ${serifText} text-[10px] leading-[26px] shadow-[inset_0_1px_0_rgba(255,255,255,0.055),inset_0_0_0_1px_#060606] ${
          inviteDisabled
            ? "cursor-not-allowed border-[#2d2924] bg-[#151311] text-[#6f685e]"
            : "border-[#5c4b2f] bg-[linear-gradient(180deg,#2b2418,#18130d)] text-[#d9c58b] hover:border-[#806b3d] hover:text-[#fff1bd]"
        }`}
        title={
          candidate.canInvite
            ? `Invite ${candidate.name}`
            : "Your group cannot invite this player right now"
        }
      >
        {invitePending ? "..." : "Invite"}
      </button>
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
    <div
      role="button"
      aria-disabled={rowDisabled}
      aria-pressed={selected}
      title={unavailableReason || undefined}
      tabIndex={rowDisabled ? -1 : 0}
      onClick={() => {
        if (!rowDisabled) onToggle();
      }}
      onKeyDown={(event) => {
        if (rowDisabled || (event.key !== "Enter" && event.key !== " ")) return;
        event.preventDefault();
        onToggle();
      }}
      className={`relative grid h-[76px] w-full grid-cols-[44px_minmax(0,1fr)_126px] grid-rows-[44px_22px] items-center gap-x-[8px] overflow-hidden border px-[5px] py-[5px] text-left shadow-[inset_0_1px_0_rgba(255,255,255,0.055),inset_0_0_0_1px_#080808] ${
        selected
          ? "border-[#b59643] bg-[linear-gradient(90deg,rgba(80,103,44,0.58),#242016_36%,#171513)] shadow-[inset_0_0_0_1px_#211806,inset_0_0_20px_rgba(92,151,61,0.24),0_0_0_1px_rgba(197,158,67,0.34)]"
          : "border-[#36322d] bg-[linear-gradient(180deg,#211f1c,#171615)] hover:border-[#5b554b]"
      } ${rowDisabled ? "cursor-not-allowed opacity-45" : ""}`}
    >
      {selected && (
        <>
          <div className="pointer-events-none absolute bottom-[4px] left-[3px] top-[4px] w-[3px] bg-[#79b65b] shadow-[0_0_8px_rgba(121,182,91,0.72)]" />
          <div className="pointer-events-none absolute inset-x-[4px] top-[3px] h-px bg-[#d7bb64] opacity-45" />
        </>
      )}
      <div className="row-span-1">
        <IconTile classId={character.classId} />
      </div>
      <div className="min-w-0 text-left">
        <div className="truncate text-[15px] leading-[17px] text-[#d1a456]">
          {character.name}
          {character.isCurrent ? " (Current)" : ""}
        </div>
        <div className="truncate text-[12px] leading-[14px] text-[#c9beac]">
          Level {character.level} {getClassName(character.classId)}
        </div>
      </div>
      <div className="flex min-w-0 items-center justify-end gap-[6px] text-[12px] text-[#c8c0b0]">
        {unavailableReason ? (
          <span className="truncate text-[#9d9385]">
            {character.isGrouped ? "Grouped" : unavailableReason}
          </span>
        ) : selected ? (
          <div className="min-w-0 text-right">
            <div className="inline-flex h-[20px] items-center gap-[4px] border border-[#6a8d42] bg-[#172513] px-[6px] text-[11px] leading-[18px] text-[#8fd36f] shadow-[inset_0_0_0_1px_#071006]">
              <FaUserCheck size={10} />
              <span>LFG ON</span>
            </div>
            <div className="truncate text-[10px] leading-[12px] text-[#b9ad82]">
              {paused
                ? "Paused"
                : `Buffer ${formatBufferPercent(character.lfgBufferPercent)}`}
            </div>
          </div>
        ) : (
          <>
            <span className="truncate">Available</span>
            <FaUserPlus size={12} />
          </>
        )}
      </div>
      <input
        value={note}
        disabled={rowDisabled || !selected}
        maxLength={120}
        onClick={(event) => event.stopPropagation()}
        onKeyDown={(event) => {
          event.stopPropagation();
          if (event.key === "Enter") {
            event.currentTarget.blur();
          }
        }}
        onChange={(event) => onNoteChange(event.target.value)}
        onBlur={onNoteCommit}
        placeholder={selected ? "Add a note other players will see..." : ""}
        className={`col-span-3 h-[22px] border border-[#302b25] bg-[#11100f] px-[7px] ${serifText} text-[11px] text-[#d6d0bf] outline-none placeholder:text-[#756d63] focus:border-[#655b43] ${
          selected ? "" : "opacity-0"
        }`}
      />
    </div>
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
  const [activeTab, setActiveTab] = useState<"find" | "characters">("find");
  const [searchText, setSearchText] = useState("");
  const [selectedClassId, setSelectedClassId] = useState<number | null>(null);
  const [levelFilter, setLevelFilter] = useState({
    min: MIN_LEVEL,
    max: MAX_LEVEL,
  });
  const [openFilter, setOpenFilter] = useState<"class" | "level" | null>(null);
  const [inviteMessage, setInviteMessage] = useState("");
  const [pendingInviteCharacterId, setPendingInviteCharacterId] = useState<
    string | null
  >(null);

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
    refetchInterval: 20000,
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
    mutationFn: (characterId: string) => inviteGroupCandidate(characterId),
    onMutate: (characterId) => {
      setPendingInviteCharacterId(characterId);
      setInviteMessage("");
    },
    onSuccess: async (response) => {
      setInviteMessage(
        response.message ||
          response.error ||
          (response.success ? "Invitation sent." : "Unable to send invite"),
      );
      await refetch();
    },
    onError: async () => {
      setInviteMessage("Unable to reach the group service");
      await refetch();
    },
    onSettled: () => {
      setPendingInviteCharacterId(null);
    },
  });

  const currentPlayer = data?.currentPlayer;
  const members = data?.group?.members ?? [];
  const candidates = data?.lfgCandidates ?? [];
  const myCharacters = data?.myCharacters ?? [];
  const groupBreakdown = data?.group?.bonusBreakdown;
  const groupUniqueClassRate = getUniqueClassRatePercent(groupBreakdown);
  const isGrouped = currentPlayer?.isGrouped === true;
  const canEditFlags = !isGrouped;
  const currentRealm =
    currentPlayer?.realm ??
    myCharacters.find((character) => character.isCurrent)?.realm ??
    myCharacters[0]?.realm ??
    0;
  const classOptions = useMemo(
    () =>
      (CLASS_IDS_BY_REALM[currentRealm] ?? []).map((classId) => ({
        classId,
        label: getClassName(classId),
      })),
    [currentRealm],
  );
  const filteredCandidates = useMemo(() => {
    const normalizedSearch = searchText.trim().toLowerCase();

    return candidates.filter((candidate) => {
      if (selectedClassId !== null && candidate.classId !== selectedClassId) {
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
    selectedClassId,
  ]);
  const selectedClassLabel =
    selectedClassId === null ? "All Classes" : getClassName(selectedClassId);
  const levelFilterLabel =
    normalizedLevelFilter.min === MIN_LEVEL &&
    normalizedLevelFilter.max === MAX_LEVEL
      ? "Any Level"
      : `Lvl ${normalizedLevelFilter.min}-${normalizedLevelFilter.max}`;

  useEffect(() => {
    if (isGrouped && activeTab === "characters") {
      setActiveTab("find");
    }
  }, [activeTab, isGrouped]);

  useEffect(() => {
    if (
      selectedClassId !== null &&
      !classOptions.some((option) => option.classId === selectedClassId)
    ) {
      setSelectedClassId(null);
    }
  }, [classOptions, selectedClassId]);

  useEffect(() => {
    setOpenFilter(null);
  }, [activeTab]);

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

  const inviteCandidate = (candidate: GroupWindowCandidate) => {
    if (!candidate.canInvite || inviteCandidateMutation.isPending) return;

    inviteCandidateMutation.mutate(candidate.characterId);
  };

  const updateLevelFilter = (key: "min" | "max", value: string) => {
    const parsed = Number.parseInt(value, 10);
    setLevelFilter((current) => ({
      ...current,
      [key]: Number.isFinite(parsed) ? clampLevel(parsed) : current[key],
    }));
  };

  return (
    <BTUIWindow
      authStatus={authStatus}
      width={SIZE.Width}
      height={SIZE.Height}
      type={WindowType.Group}
      containerClassName={`w-[${SIZE.Width}px] h-[${SIZE.Height}px]`}
    >
      <div
        className={`h-full w-full select-none overflow-hidden border border-[#6a6256] bg-[#171717] p-[0px] ${serifText} text-[#cfc5b2] shadow-[inset_0_0_0_1px_#050505,inset_0_0_32px_rgba(0,0,0,0.92)]`}
        style={{
          backgroundImage:
            "linear-gradient(90deg, rgba(255,255,255,0.035) 0, transparent 18%, transparent 82%, rgba(0,0,0,0.36) 100%), linear-gradient(180deg,#1b1b1a,#0f0f0e)",
        }}
      >
        <div
          className="relative h-full border border-[#312d28] bg-[radial-gradient(circle_at_50%_0%,rgba(92,86,76,0.22),transparent_34%),linear-gradient(180deg,#202020,#10100f)] shadow-[inset_0_0_0_1px_#060606,inset_0_0_0_4px_rgba(0,0,0,0.22)]"
          style={{
            backgroundImage:
              "radial-gradient(circle at 13% 20%, rgba(255,255,255,0.045), transparent 18%), radial-gradient(circle at 78% 74%, rgba(255,255,255,0.032), transparent 24%), linear-gradient(180deg,#1f1e1c,#0f0e0d)",
          }}
        >
          <FrameTrim />
          <div className="pointer-events-none absolute inset-0 bg-[url('/client/btui/group-window-bg.webp')] bg-cover bg-center opacity-[0.045]" />
          <div className="pointer-events-none absolute inset-0 bg-[#111] opacity-[0.25]" />
          <div className="pointer-events-none absolute left-[8px] right-[8px] top-[6px] h-[48px] bg-[#c0b39d] opacity-[0.018]" />
          <div className="pointer-events-none absolute bottom-[8px] left-[8px] right-[8px] h-[54px] bg-[#c0b39d] opacity-[0.012]" />
          <div className="pointer-events-none absolute left-[9px] right-[9px] top-[40px] h-px bg-[#5a5146] opacity-80" />
          <div className="pointer-events-none absolute left-[9px] right-[9px] top-[43px] h-px bg-[#0c0b0a]" />
          <div className="pointer-events-none absolute left-[9px] right-[9px] top-[50px] h-px bg-[#4c463d] opacity-65" />
          <div className="pointer-events-none absolute bottom-[7px] left-[9px] right-[9px] h-px bg-[#4c463d] opacity-70" />
          <div className="absolute left-[25px] top-[9px] text-[18px] leading-[23px] text-[#a89d8c] [text-shadow:0_1px_0_#000]">
            Looking for Group
          </div>
          <button
            type="button"
            className="absolute right-[13px] top-[11px] flex h-[24px] w-[24px] items-center justify-center border border-[#4b463e] bg-[linear-gradient(180deg,#24211d,#121110)] text-[#d6d0bf] shadow-[inset_0_1px_0_rgba(255,255,255,0.07),inset_0_0_0_1px_#050505] hover:text-white"
            title="Close"
            style={{
              clipPath:
                "polygon(0 0, calc(100% - 4px) 0, 100% 4px, 100% 100%, 0 100%)",
            }}
          >
            <FaTimes size={14} />
          </button>

          <div className="absolute left-[270px] top-[18px] flex">
            <TabButton
              active={activeTab === "find"}
              onClick={() => setActiveTab("find")}
            >
              Find Group
            </TabButton>
            <TabButton
              active={activeTab === "characters"}
              disabled={isGrouped}
              onClick={() => setActiveTab("characters")}
            >
              My Characters
            </TabButton>
          </div>

          <StonePanel className="absolute left-[14px] top-[64px] h-[441px] w-[201px] p-[8px]">
            <div className="mb-[12px] px-[4px] text-left text-[12px] leading-[18px] text-[#aea493]">
              My Group{" "}
              <span className="pl-[8px] text-[#a3998b]">
                ({members.length}/{GROUP_CAPACITY})
              </span>
            </div>
            <div className="h-[300px] overflow-y-auto pr-[2px]">
              {members.map((member) => (
                <GroupMemberCard key={member.characterId} member={member} />
              ))}
            </div>
            <div className="absolute bottom-[17px] left-[11px] right-[11px] h-[82px] border border-[#332f2a] bg-[linear-gradient(180deg,#1d1b19,#151412)] px-[9px] shadow-[inset_0_1px_0_rgba(255,255,255,0.02),inset_0_0_0_1px_#080808]">
              <div className="pointer-events-none absolute left-[3px] right-[3px] top-[3px] h-px bg-[#4b453c] opacity-14" />
              <div className="pointer-events-none absolute bottom-[2px] left-[3px] right-[3px] h-px bg-black opacity-32" />
              <div className="absolute left-[9px] top-[7px] text-[11px] leading-[13px] text-[#aaa091]">
                Group XP Bonus
              </div>
              <div className="absolute left-[9px] right-[9px] top-[22px] flex h-[25px] items-end gap-[8px]">
                <div className="min-w-[66px] text-[20px] leading-[21px] text-[#448d38]">
                  +{formatPercent(data?.group?.bonusPercent)}
                </div>
                <div className="pb-[3px] text-[10px] leading-[12px] text-[#a69c8d]">
                  Base Bonus
                </div>
                {data?.group?.lfgBufferBonusPercent ? (
                  <div className="ml-auto pb-[3px] text-right text-[10px] leading-[12px] text-[#c2a557]">
                    +{formatPercent(data.group.lfgBufferBonusPercent)} LFG
                  </div>
                ) : null}
              </div>
              <div
                className="absolute bottom-[6px] left-[9px] right-[9px] grid h-[29px] grid-cols-[1fr_1fr] gap-[5px] text-[10px] leading-[12px] text-[#9a9184]"
                title={`${formatPercent(groupBreakdown?.groupSizeBonusPercent)} group size + ${groupBreakdown?.uniqueClassCount ?? 0} unique classes x ${formatPercent(groupUniqueClassRate)} = ${formatPercent(groupBreakdown?.uniqueClassBonusPercent)} class bonus; ${formatPercent(groupBreakdown?.totalBonusPercent)} total`}
              >
                <div className="border border-[#28241f] bg-[#11100f] px-[5px] py-[2px]">
                  <div className="text-[#625b51]">Size</div>
                  <div className="text-[#a1988b]">
                    {formatPercent(groupBreakdown?.groupSizeBonusPercent)}
                  </div>
                </div>
                <div className="border border-[#28241f] bg-[#11100f] px-[5px] py-[2px]">
                  <div className="truncate text-[#625b51]">
                    {groupBreakdown?.uniqueClassCount ?? 0} unique x{" "}
                    {formatPercent(groupUniqueClassRate)}
                  </div>
                  <div className="text-[#a1988b]">
                    {formatPercent(groupBreakdown?.uniqueClassBonusPercent)}
                    {" class"}
                  </div>
                </div>
              </div>
            </div>
          </StonePanel>

          <StonePanel className="absolute left-[226px] top-[64px] h-[441px] w-[625px] px-[8px] py-[8px]">
            <div className="pointer-events-none absolute left-[5px] right-[5px] top-[5px] h-[69px] bg-[#050505] opacity-[0.09]" />
            {activeTab === "find" ? (
              <>
                <div className="relative z-20 mb-[12px] flex h-[26px] items-center gap-[10px]">
                  <label className="flex h-[26px] w-[250px] items-center gap-[8px] border border-[#37332d] bg-[#0d0d0c] px-[8px] text-[#81786d] shadow-[inset_0_0_0_1px_#050505] focus-within:border-[#655b43]">
                    <FaSearch size={13} />
                    <input
                      value={searchText}
                      onChange={(event) => setSearchText(event.target.value)}
                      className={`h-full min-w-0 flex-1 bg-transparent ${serifText} text-[11px] text-[#d6d0bf] outline-none placeholder:text-[#756d63]`}
                      placeholder="Search by name or class..."
                    />
                  </label>

                  <div className="relative">
                    <FilterButton
                      label={selectedClassLabel}
                      active={selectedClassId !== null}
                      onClick={() =>
                        setOpenFilter((current) =>
                          current === "class" ? null : "class",
                        )
                      }
                    />
                    {openFilter === "class" && (
                      <div className="absolute left-0 top-[30px] z-30 max-h-[274px] w-[152px] overflow-y-auto border border-[#4a4034] bg-[#0d0c0b] p-[4px] shadow-[0_10px_22px_rgba(0,0,0,0.72),inset_0_0_0_1px_#050505]">
                        <button
                          type="button"
                          onClick={() => {
                            setSelectedClassId(null);
                            setOpenFilter(null);
                          }}
                          className={`mb-[3px] h-[23px] w-full border px-[7px] text-left ${serifText} text-[10px] ${
                            selectedClassId === null
                              ? "border-[#806b3d] bg-[#211b12] text-[#d8c389]"
                              : "border-[#2c2823] bg-[#151311] text-[#afa493] hover:border-[#5a5146]"
                          }`}
                        >
                          All Classes
                        </button>
                        {classOptions.length ? (
                          classOptions.map((option) => (
                            <button
                              key={option.classId}
                              type="button"
                              onClick={() => {
                                setSelectedClassId(option.classId);
                                setOpenFilter(null);
                              }}
                              className={`mb-[3px] h-[23px] w-full border px-[7px] text-left ${serifText} text-[10px] ${
                                selectedClassId === option.classId
                                  ? "border-[#806b3d] bg-[#211b12] text-[#d8c389]"
                                  : "border-[#2c2823] bg-[#151311] text-[#afa493] hover:border-[#5a5146] hover:text-[#d0c5b6]"
                              }`}
                            >
                              {option.label}
                            </button>
                          ))
                        ) : (
                          <div className="px-[7px] py-[6px] text-[10px] text-[#756d63]">
                            Realm unavailable
                          </div>
                        )}
                      </div>
                    )}
                  </div>

                  <div className="relative">
                    <FilterButton
                      label={levelFilterLabel}
                      active={
                        normalizedLevelFilter.min !== MIN_LEVEL ||
                        normalizedLevelFilter.max !== MAX_LEVEL
                      }
                      onClick={() =>
                        setOpenFilter((current) =>
                          current === "level" ? null : "level",
                        )
                      }
                    />
                    {openFilter === "level" && (
                      <div className="absolute left-0 top-[30px] z-30 w-[178px] border border-[#4a4034] bg-[#0d0c0b] p-[8px] shadow-[0_10px_22px_rgba(0,0,0,0.72),inset_0_0_0_1px_#050505]">
                        <div className="mb-[7px] grid grid-cols-[1fr_1fr] gap-[7px]">
                          <label className="text-[9px] text-[#8f877b]">
                            Min
                            <input
                              type="number"
                              min={MIN_LEVEL}
                              max={MAX_LEVEL}
                              value={levelFilter.min}
                              onChange={(event) =>
                                updateLevelFilter("min", event.target.value)
                              }
                              className={`mt-[3px] h-[24px] w-full border border-[#312c26] bg-[#141210] px-[5px] ${serifText} text-[11px] text-[#d6d0bf] outline-none focus:border-[#655b43]`}
                            />
                          </label>
                          <label className="text-[9px] text-[#8f877b]">
                            Max
                            <input
                              type="number"
                              min={MIN_LEVEL}
                              max={MAX_LEVEL}
                              value={levelFilter.max}
                              onChange={(event) =>
                                updateLevelFilter("max", event.target.value)
                              }
                              className={`mt-[3px] h-[24px] w-full border border-[#312c26] bg-[#141210] px-[5px] ${serifText} text-[11px] text-[#d6d0bf] outline-none focus:border-[#655b43]`}
                            />
                          </label>
                        </div>
                        <div className="flex gap-[6px]">
                          <button
                            type="button"
                            onClick={() =>
                              setLevelFilter({
                                min: MIN_LEVEL,
                                max: MAX_LEVEL,
                              })
                            }
                            className={`h-[23px] flex-1 border border-[#2c2823] bg-[#151311] ${serifText} text-[10px] text-[#afa493] hover:border-[#5a5146]`}
                          >
                            Reset
                          </button>
                          <button
                            type="button"
                            onClick={() => setOpenFilter(null)}
                            className={`h-[23px] flex-1 border border-[#5c4b2f] bg-[#211b12] ${serifText} text-[10px] text-[#d8c389] hover:border-[#806b3d]`}
                          >
                            Done
                          </button>
                        </div>
                      </div>
                    )}
                  </div>
                </div>

                <div className="relative mb-[7px] grid grid-cols-[1fr_68px_118px_64px] pl-[51px] pr-[8px] text-[12px] leading-[17px] text-[#afa493]">
                  <div className="text-left">Players Looking for Group</div>
                  <div
                    className="text-left"
                    title="LFG Buffer wait credit earned while flagged for group."
                  >
                    Buffer
                  </div>
                  <div className="flex items-center justify-center gap-[5px] whitespace-nowrap">
                    <span>XP Bonus</span>
                    <InfoHint>
                      <BonusInfoText />
                    </InfoHint>
                  </div>
                  <div className="text-center">Action</div>
                </div>

                <div className="h-[334px] space-y-[5px] overflow-y-auto pr-[3px]">
                  {isLoading ? (
                    <div className="pt-[120px] text-center text-[14px] text-[#948b7c]">
                      Searching...
                    </div>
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
                      />
                    ))
                  ) : (
                    <div className="flex h-full items-center justify-center text-[14px] text-[#948b7c]">
                      No players match these filters.
                    </div>
                  )}
                </div>
                <div
                  className={`mt-[5px] h-[16px] truncate text-[11px] ${
                    inviteMessage.includes("/send")
                      ? "text-[#c6b27b]"
                      : "text-[#a89e90]"
                  }`}
                >
                  {inviteMessage}
                </div>
              </>
            ) : (
              <>
                <div className="mb-[9px] flex items-center justify-between text-[14px] text-[#dcd4c0]">
                  <span>Flag Characters Looking for Group</span>
                  <span className="text-[#948b7c]">
                    {replaceFlagsMutation.isPending
                      ? "Saving..."
                      : `${selectedCharacterIds.length} active`}
                  </span>
                </div>
                <div className="h-[390px] space-y-[6px] overflow-y-auto pr-[3px]">
                  {myCharacters.map((character) => (
                    <CharacterFlagRow
                      key={character.characterId}
                      character={character}
                      selected={selectedSet.has(character.characterId)}
                      disabled={!canEditFlags || replaceFlagsMutation.isPending}
                      note={flagNotesByCharacterId[character.characterId] ?? ""}
                      onToggle={() => toggleCharacter(character.characterId)}
                      onNoteChange={(note) =>
                        updateFlagNote(character.characterId, note)
                      }
                      onNoteCommit={saveFlagNotes}
                    />
                  ))}
                </div>
                {flagUpdateError && (
                  <div className="absolute bottom-[13px] left-[12px] right-[12px] truncate text-[12px] text-[#c88d79]">
                    {flagUpdateError}
                  </div>
                )}
              </>
            )}
          </StonePanel>

          {activeTab === "find" && (
            <button
              type="button"
              onClick={() => void refetch()}
              className={`absolute right-[16px] top-[528px] flex h-[32px] w-[124px] items-center justify-center gap-[6px] border border-[#463f35] bg-[linear-gradient(180deg,#292620,#151311)] ${serifText} text-[12px] text-[#c9bda8] shadow-[inset_0_1px_0_rgba(255,255,255,0.055),inset_0_0_0_1px_#060606] hover:text-white`}
              title="Refresh List"
              style={{
                clipPath:
                  "polygon(0 0, calc(100% - 7px) 0, 100% 7px, 100% 100%, 0 100%)",
              }}
            >
              <FaSyncAlt
                size={11}
                className={isFetching ? "animate-spin" : ""}
              />
              {isFetching ? "Refreshing" : "Refresh List"}
            </button>
          )}
        </div>
      </div>
    </BTUIWindow>
  );
}
