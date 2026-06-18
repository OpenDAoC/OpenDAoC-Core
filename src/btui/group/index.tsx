import "../shared.css";
import "react-toastify/dist/ReactToastify.css";
import { useEffect, useMemo, useState } from "react";
import { useMutation, useQuery } from "@tanstack/react-query";
import {
  FaChevronDown,
  FaChevronLeft,
  FaChevronRight,
  FaCrown,
  FaInfoCircle,
  FaPlus,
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
import DAoCButton from "../components/DAoCButton";
import { usePlayerInfo } from "../components/PlayerInfoProvider";
import {
  getGroupWindow,
  GroupBonusBreakdown,
  GroupWindowCandidate,
  GroupWindowCharacter,
  GroupWindowMember,
  replaceGroupLfgFlags,
} from "../api/group";

const SIZE = {
  Width: 870,
  Height: 580,
};

const GROUP_DISPLAY_SLOTS = 5;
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

type ClassGlyph = {
  Icon: IconType;
  color: string;
  glow: string;
  imageSrc?: string;
};

const getClassGlyph = (classId: number): ClassGlyph => {
  switch (classId) {
    case eCharacterClass.Cleric:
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
    case eCharacterClass.Cabalist:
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
    case eCharacterClass.Armsman:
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
  const { Icon, color, glow, imageSrc } = getClassGlyph(classId);
  const iconSize = small ? 24 : 28;

  if (imageSrc) {
    return (
      <div
        className={`relative flex shrink-0 items-center justify-center overflow-hidden ${
          small ? "h-[37px] w-[37px]" : "h-[40px] w-[40px]"
        }`}
      >
        <img
          src={imageSrc}
          alt=""
          draggable={false}
          className="h-full w-full object-cover"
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

function SelectBox({ label }: { label: string }) {
  return (
    <button
      type="button"
      className={`flex h-[26px] w-[96px] items-center justify-between border border-[#39342e] bg-[linear-gradient(180deg,#1d1b19,#11100f)] px-[8px] ${serifText} text-[11px] text-[#afa493] shadow-[inset_0_1px_0_rgba(255,255,255,0.04),inset_0_0_0_1px_#080808]`}
    >
      <span>{label}</span>
      <FaChevronDown size={10} className="text-[#aaa193]" />
    </button>
  );
}

function GroupMemberCard({ member }: { member: GroupWindowMember }) {
  const bufferLabel =
    member.lfgBufferPercent >= 1
      ? "LFG 100%"
      : `LFG ${formatBufferPercent(member.lfgBufferPercent)}`;

  return (
    <div className="relative mb-[4px] grid h-[49px] grid-cols-[42px_1fr_40px] items-center gap-[5px] overflow-hidden px-[5px]">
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
        <div className="truncate text-[12px] leading-[14px] text-[#9b7442] [text-shadow:0_1px_0_#000]">
          {member.name}
        </div>
        <div className="truncate text-[9px] leading-[12px] text-[#91887b]">
          Level {member.level} {getClassName(member.classId)}
        </div>
      </div>
      <div className="relative z-10 text-right">
        <div className="flex items-center justify-end gap-[2px] text-[9px] leading-[12px] text-[#3f8537]">
          {member.isLeader && <FaCrown size={9} className="text-[#b99a45]" />}+
          {formatPercent(member.bonusContributionPercent)}
        </div>
        <div className="text-[7px] leading-[9px] text-[#8d8578]">
          {bufferLabel}
        </div>
      </div>
    </div>
  );
}

function CandidateRow({ candidate }: { candidate: GroupWindowCandidate }) {
  const tellCommand = `/send ${candidate.accountContactCharacterName} `;
  const copyTell = () => void navigator.clipboard?.writeText(tellCommand);
  const projectedBreakdown = candidate.projectedBonusBreakdown;
  const uniqueClassRate = getUniqueClassRatePercent(projectedBreakdown);
  const bonusFormula = `${formatPercent(projectedBreakdown?.groupSizeBonusPercent)} group size + ${projectedBreakdown?.uniqueClassCount ?? 0} unique classes x ${formatPercent(uniqueClassRate)} = ${formatPercent(projectedBreakdown?.uniqueClassBonusPercent)} class bonus; ${formatPercent(projectedBreakdown?.totalBonusPercent)} total bonus with you`;
  const paused = isBufferPaused(candidate.lfgBufferPausedUntil);

  return (
    <div
      className="relative grid h-[48px] grid-cols-[42px_minmax(0,1fr)_62px_108px_86px] items-center gap-[8px] border border-[#342f29] bg-[linear-gradient(180deg,#211f1d_0%,#181614_52%,#11100f_100%)] px-[6px] shadow-[inset_0_1px_0_rgba(255,255,255,0.034),inset_0_0_0_1px_#080808,0_1px_0_rgba(0,0,0,0.5)]"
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
        <div className="truncate text-[12px] leading-[14px] text-[#9b7442] [text-shadow:0_1px_0_#000]">
          {candidate.name}
        </div>
        <div className="truncate text-[10px] leading-[12px] text-[#91887b]">
          Level {candidate.level} {getClassName(candidate.classId)}
        </div>
      </div>
      <div className="text-left text-[10px] text-[#9d9385]">
        {paused
          ? "Paused"
          : `LFG ${formatBufferPercent(candidate.lfgBufferPercent)}`}
      </div>
      <div
        className="grid h-[34px] grid-cols-[34px_1fr] items-center gap-[5px] border border-[#2a2622] bg-[#11100f] px-[5px] text-left [text-shadow:0_1px_0_#000]"
        title={bonusFormula}
      >
        <div className="text-center text-[14px] leading-[16px] text-[#428b38]">
          +{formatPercent(candidate.bonusDeltaPercent)}
        </div>
        <div className="text-[8px] leading-[10px] text-[#8d8578]">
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
        onClick={copyTell}
        disabled={!candidate.canInvite}
        className={`h-[28px] border border-[#39332d] bg-[linear-gradient(180deg,#211f1c,#151412)] ${serifText} text-[11px] text-[#a49a8c] shadow-[inset_0_1px_0_rgba(255,255,255,0.018),inset_0_0_0_1px_#0a0908] hover:border-[#514940] disabled:text-[#60574d]`}
        title={`Copy ${tellCommand}`}
        style={{
          clipPath:
            "polygon(0 0, calc(100% - 6px) 0, 100% 6px, 100% 100%, 0 100%)",
        }}
      >
        {candidate.canInvite ? "Invite" : "Group Full"}
      </button>
    </div>
  );
}

function CharacterFlagRow({
  character,
  selected,
  disabled,
  onToggle,
}: {
  character: GroupWindowCharacter;
  selected: boolean;
  disabled: boolean;
  onToggle: () => void;
}) {
  const paused = isBufferPaused(character.lfgBufferPausedUntil);

  return (
    <button
      type="button"
      disabled={disabled}
      onClick={onToggle}
      className={`grid h-[50px] grid-cols-[44px_1fr_86px] items-center gap-[8px] border px-[5px] text-left shadow-[inset_0_1px_0_rgba(255,255,255,0.055),inset_0_0_0_1px_#080808] ${
        selected
          ? "border-[#655b43] bg-[#242016]"
          : "border-[#36322d] bg-[linear-gradient(180deg,#211f1c,#171615)] hover:border-[#5b554b]"
      } ${disabled ? "cursor-not-allowed opacity-45" : ""}`}
    >
      <IconTile classId={character.classId} />
      <div className="min-w-0 text-left">
        <div className="truncate text-[13px] leading-[15px] text-[#c59a4a]">
          {character.name}
          {character.isCurrent ? " (Current)" : ""}
        </div>
        <div className="truncate text-[11px] leading-[13px] text-[#bfb5a4]">
          Level {character.level} {getClassName(character.classId)}
        </div>
      </div>
      <div className="flex items-center justify-end gap-[6px] text-[11px] text-[#c8c0b0]">
        {character.isGrouped
          ? "Grouped"
          : selected
            ? paused
              ? "Paused"
              : `Buffer ${formatBufferPercent(character.lfgBufferPercent)}`
            : "Available"}
        {selected ? <FaUserCheck size={12} /> : <FaUserPlus size={12} />}
      </div>
    </button>
  );
}

export default function GroupWindow() {
  const { authStatus } = usePlayerInfo();
  const [selectedCharacterIds, setSelectedCharacterIds] = useState<string[]>(
    [],
  );
  const [note, setNote] = useState("");
  const [status, setStatus] = useState("");
  const [activeTab, setActiveTab] = useState<"find" | "characters">("find");

  const { data, isLoading, refetch, isFetching } = useQuery({
    queryKey: ["group-window"],
    queryFn: getGroupWindow,
    refetchInterval: 20000,
  });

  useEffect(() => {
    if (!data?.myCharacters) return;
    setSelectedCharacterIds(
      data.myCharacters
        .filter((character) => character.isFlaggedLfg)
        .map((character) => character.characterId),
    );
  }, [data?.myCharacters]);

  const replaceFlagsMutation = useMutation({
    mutationFn: () => replaceGroupLfgFlags(selectedCharacterIds, note),
    onSuccess: async (response) => {
      setStatus(
        response.success
          ? "LFG flags updated"
          : response.error || "Unable to update flags",
      );
      await refetch();
    },
    onError: () => setStatus("Unable to reach the group service"),
  });

  const currentPlayer = data?.currentPlayer;
  const members = data?.group?.members ?? [];
  const candidates = data?.lfgCandidates ?? [];
  const myCharacters = data?.myCharacters ?? [];
  const groupBreakdown = data?.group?.bonusBreakdown;
  const groupUniqueClassRate = getUniqueClassRatePercent(groupBreakdown);
  const isGrouped = currentPlayer?.isGrouped === true;
  const canEditFlags = !isGrouped;
  const groupDisplaySlots = Math.max(GROUP_DISPLAY_SLOTS, members.length);

  useEffect(() => {
    if (isGrouped && activeTab === "characters") {
      setActiveTab("find");
    }
  }, [activeTab, isGrouped]);

  const selectedSet = useMemo(
    () => new Set(selectedCharacterIds),
    [selectedCharacterIds],
  );

  const toggleCharacter = (characterId: string) => {
    if (!canEditFlags) return;
    setSelectedCharacterIds((current) =>
      current.includes(characterId)
        ? current.filter((id) => id !== characterId)
        : [...current, characterId],
    );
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
                ({members.length}/{groupDisplaySlots})
              </span>
            </div>
            <div className="h-[251px] overflow-y-auto pr-[2px]">
              {members.map((member) => (
                <GroupMemberCard key={member.characterId} member={member} />
              ))}
              {members.length < groupDisplaySlots && (
                <div className="relative grid h-[49px] grid-cols-[42px_1fr] items-center gap-[7px] overflow-hidden px-[5px] opacity-88">
                  <img
                    src="/client/btui/group-icons/left-invite-row-bg.webp"
                    alt=""
                    draggable={false}
                    className="pointer-events-none absolute inset-0 z-0 h-full w-full object-fill"
                  />
                  <div className="relative z-10 flex h-[34px] w-[34px] items-center justify-center text-[#8a8579]">
                    <FaPlus size={16} />
                  </div>
                  <div className="relative z-10 text-[12px] text-[#8f877b]">
                    Invite Member
                  </div>
                </div>
              )}
            </div>
            <div className="absolute bottom-[17px] left-[11px] right-[11px] h-[82px] border border-[#332f2a] bg-[linear-gradient(180deg,#1d1b19,#151412)] px-[9px] shadow-[inset_0_1px_0_rgba(255,255,255,0.02),inset_0_0_0_1px_#080808]">
              <div className="pointer-events-none absolute left-[3px] right-[3px] top-[3px] h-px bg-[#4b453c] opacity-14" />
              <div className="pointer-events-none absolute bottom-[2px] left-[3px] right-[3px] h-px bg-black opacity-32" />
              <div className="absolute left-[9px] top-[7px] text-[10px] leading-[12px] text-[#aaa091]">
                Group XP Bonus
              </div>
              <div className="absolute left-[9px] right-[9px] top-[22px] flex h-[25px] items-end gap-[8px]">
                <div className="min-w-[66px] text-[20px] leading-[21px] text-[#448d38]">
                  +{formatPercent(data?.group?.bonusPercent)}
                </div>
                <div className="pb-[3px] text-[9px] leading-[10px] text-[#968d7f]">
                  Base Bonus
                </div>
                {data?.group?.lfgBufferBonusPercent ? (
                  <div className="ml-auto pb-[3px] text-right text-[9px] leading-[10px] text-[#c2a557]">
                    +{formatPercent(data.group.lfgBufferBonusPercent)} LFG
                  </div>
                ) : null}
              </div>
              <div
                className="absolute bottom-[8px] left-[9px] right-[9px] grid h-[24px] grid-cols-[1fr_1fr] gap-[5px] text-[8px] leading-[10px] text-[#8d8578]"
                title={`${formatPercent(groupBreakdown?.groupSizeBonusPercent)} group size + ${groupBreakdown?.uniqueClassCount ?? 0} unique classes x ${formatPercent(groupUniqueClassRate)} = ${formatPercent(groupBreakdown?.uniqueClassBonusPercent)} class bonus; ${formatPercent(groupBreakdown?.totalBonusPercent)} total`}
              >
                <div className="border border-[#28241f] bg-[#11100f] px-[4px] py-[2px]">
                  <div className="text-[#625b51]">Size</div>
                  <div className="text-[#a1988b]">
                    {formatPercent(groupBreakdown?.groupSizeBonusPercent)}
                  </div>
                </div>
                <div className="border border-[#28241f] bg-[#11100f] px-[4px] py-[2px]">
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
                <div className="relative mb-[12px] flex h-[26px] items-center gap-[10px]">
                  <div className="flex h-[26px] w-[210px] items-center gap-[8px] border border-[#37332d] bg-[#0d0d0c] px-[8px] text-[#81786d] shadow-[inset_0_0_0_1px_#050505]">
                    <FaSearch size={13} />
                    <span className="text-[10px] text-[#756d63]">
                      Search by name or class...
                    </span>
                  </div>
                  <SelectBox label="All Classes" />
                  <SelectBox label="Any Level" />
                  <div className="ml-auto flex items-center gap-[6px] whitespace-nowrap text-[8px] text-[#a89e8f]">
                    <span className="h-[14px] w-[14px] border border-[#6d665c] bg-[#0f0f0e] shadow-[inset_0_0_0_1px_#050505]" />
                    Groups with space
                  </div>
                </div>

                <div className="relative mb-[7px] grid grid-cols-[1fr_62px_108px_86px] pl-[50px] pr-[8px] text-[11px] leading-[16px] text-[#afa493]">
                  <div className="text-left">Players Looking for Group</div>
                  <div />
                  <div
                    className="flex items-center justify-center gap-[5px] whitespace-nowrap"
                    title="Shows the XP bonus this character adds to your current group. Formula: group size bonus plus class variety bonus."
                  >
                    <span>XP Bonus</span>
                    <FaInfoCircle size={10} className="text-[#8f877b]" />
                  </div>
                  <div />
                </div>

                <div className="h-[308px] space-y-[4px] overflow-y-auto pr-[3px]">
                  {isLoading ? (
                    <div className="pt-[120px] text-center text-[13px] text-[#948b7c]">
                      Searching...
                    </div>
                  ) : candidates.length ? (
                    candidates.map((candidate) => (
                      <CandidateRow
                        key={candidate.characterId}
                        candidate={candidate}
                      />
                    ))
                  ) : (
                    <div className="flex h-full items-center justify-center text-[13px] text-[#948b7c]">
                      No players looking for group in range.
                    </div>
                  )}
                </div>
              </>
            ) : (
              <>
                <div className="mb-[9px] flex items-center justify-between text-[13px] text-[#dcd4c0]">
                  <span>Flag Characters Looking for Group</span>
                  <span className="text-[#948b7c]">
                    {selectedCharacterIds.length} active
                  </span>
                </div>
                <div className="h-[311px] space-y-[6px] overflow-y-auto pr-[3px]">
                  {myCharacters.map((character) => (
                    <CharacterFlagRow
                      key={character.characterId}
                      character={character}
                      selected={selectedSet.has(character.characterId)}
                      disabled={!canEditFlags}
                      onToggle={() => toggleCharacter(character.characterId)}
                    />
                  ))}
                </div>
                <div className="absolute bottom-[12px] left-[10px] right-[10px] grid grid-cols-[1fr_112px] gap-[10px]">
                  <textarea
                    value={note}
                    onChange={(event) =>
                      setNote(event.target.value.slice(0, 120))
                    }
                    className="h-[50px] resize-none border border-[#3d3933] bg-[#101010] px-[8px] py-[6px] text-[12px] text-[#d6d0bf] outline-none placeholder:text-[#8f877b]"
                    placeholder="Optional note..."
                  />
                  <div>
                    <DAoCButton
                      onClick={() => replaceFlagsMutation.mutate()}
                      disabled={!canEditFlags || replaceFlagsMutation.isPending}
                      type="ingame"
                      className="h-[30px] w-full text-[12px]"
                    >
                      Save LFG
                    </DAoCButton>
                    <div className="mt-[5px] truncate text-[10px] text-[#948b7c]">
                      {isGrouped
                        ? "Disabled while grouped"
                        : status || "Solo only"}
                    </div>
                  </div>
                </div>
              </>
            )}
          </StonePanel>

          {activeTab === "find" && (
            <>
              <div className="absolute left-[406px] top-[530px] flex gap-[7px]">
                {[
                  <FaChevronLeft size={12} />,
                  "1",
                  "2",
                  "3",
                  <FaChevronRight size={12} />,
                ].map((item, index) => (
                  <button
                    key={index}
                    className={`h-[29px] w-[29px] border border-[#39332d] bg-[linear-gradient(180deg,#211f1c,#151412)] text-[12px] shadow-[inset_0_0_0_1px_#0a0908] ${
                      index === 1 ? "text-[#b8ad9b]" : "text-[#6f675d]"
                    }`}
                  >
                    {item}
                  </button>
                ))}
              </div>
              <button
                type="button"
                onClick={() => void refetch()}
                className={`absolute right-[16px] top-[528px] flex h-[32px] w-[124px] items-center justify-center border border-[#463f35] bg-[linear-gradient(180deg,#292620,#151311)] ${serifText} text-[12px] text-[#c9bda8] shadow-[inset_0_1px_0_rgba(255,255,255,0.055),inset_0_0_0_1px_#060606] hover:text-white`}
                title="Refresh List"
                style={{
                  clipPath:
                    "polygon(0 0, calc(100% - 7px) 0, 100% 7px, 100% 100%, 0 100%)",
                }}
              >
                {isFetching ? "Refreshing" : "Refresh List"}
              </button>
            </>
          )}

          <button
            className={`absolute left-[17px] top-[528px] flex h-[32px] w-[116px] items-center justify-center border border-[#463f35] bg-[linear-gradient(180deg,#292620,#151311)] ${serifText} text-[12px] text-[#c9bda8] shadow-[inset_0_1px_0_rgba(255,255,255,0.055),inset_0_0_0_1px_#060606] hover:text-white`}
            title="Leave Group"
            style={{
              clipPath:
                "polygon(0 0, calc(100% - 7px) 0, 100% 7px, 100% 100%, 0 100%)",
            }}
          >
            Leave Group
          </button>
          <div className="absolute left-[146px] top-[536px] flex items-center gap-[7px] text-[10px] text-[#c7bda9]">
            <img
              src="/client/btui/group-checkbox-reference.webp"
              alt=""
              draggable={false}
              className="h-[14px] w-[14px]"
            />
            <span className="whitespace-nowrap">Auto Accept Invites</span>
          </div>
        </div>
      </div>
    </BTUIWindow>
  );
}
