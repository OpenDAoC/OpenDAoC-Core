import { useEffect, useMemo, useState } from "react";
import { toast } from "react-toastify";
import {
  GuildMemberSummary,
  GuildRankInfo,
  updateGuildRank,
} from "../api/guild";
import { BTTextButton } from "../design-system";
import { guildPanelClass, SectionTitle } from "./ui";

/** Every right a guild rank can hold, grouped as the editor shows them. */
export const RANK_RIGHT_GROUPS: Array<{
  name: string;
  rights: Array<{ key: string; label: string; description: string }>;
}> = [
  {
    name: "Chat",
    rights: [
      {
        key: "GcHear",
        label: "Hear guild chat",
        description: "See messages sent to the whole guild.",
      },
      {
        key: "GcSpeak",
        label: "Speak in guild chat",
        description: "Send messages to the whole guild.",
      },
      {
        key: "OcHear",
        label: "Hear officer chat",
        description: "See the officers' channel.",
      },
      {
        key: "OcSpeak",
        label: "Speak in officer chat",
        description: "Post in the officers' channel.",
      },
      {
        key: "AcHear",
        label: "Hear alliance chat",
        description: "See messages sent to the alliance.",
      },
      {
        key: "AcSpeak",
        label: "Speak in alliance chat",
        description: "Post to the alliance.",
      },
    ],
  },
  {
    name: "Members",
    rights: [
      {
        key: "Invite",
        label: "Invite players",
        description: "Ask players to join the guild.",
      },
      {
        key: "SelfInvite",
        label: "Self invite",
        description: "The SelfInvite right as the server defines it.",
      },
      {
        key: "Promote",
        label: "Promote and demote",
        description: "Change the rank of members below them.",
      },
      {
        key: "Remove",
        label: "Remove members",
        description: "Kick members from the guild.",
      },
    ],
  },
  {
    name: "Guild",
    rights: [
      {
        key: "View",
        label: "View member details",
        description: "See where online members are in the roster.",
      },
      {
        key: "Emblem",
        label: "Change the emblem",
        description: "Redesign the guild emblem.",
      },
      {
        key: "Alli",
        label: "Manage the alliance",
        description: "Invite guilds and handle alliance leadership.",
      },
      {
        key: "Buff",
        label: "Use the guild buff",
        description: "Choose and activate the guild buff.",
      },
    ],
  },
  {
    name: "Keeps and wealth",
    rights: [
      {
        key: "Claim",
        label: "Claim keeps",
        description: "Claim a keep for the guild.",
      },
      {
        key: "Upgrade",
        label: "Upgrade keeps",
        description: "Spend guild resources on keep upgrades.",
      },
      {
        key: "Release",
        label: "Release keeps",
        description: "Give a claimed keep back.",
      },
      {
        key: "Dues",
        label: "Set guild dues",
        description: "Change the share of loot paid as dues.",
      },
      {
        key: "Withdraw",
        label: "Withdraw from the guild bank",
        description: "Take money from the guild treasury.",
      },
    ],
  },
];

const ALL_RIGHTS = RANK_RIGHT_GROUPS.flatMap((group) =>
  group.rights.map((right) => right.key),
);

// Older servers only send display labels; map them back to right keys.
const LABEL_TO_RIGHT: Record<string, string> = {
  "Hear Guild": "GcHear",
  "Speak Guild": "GcSpeak",
  "Hear Officer": "OcHear",
  "Speak Officer": "OcSpeak",
  "Hear Alliance": "AcHear",
  "Speak Alliance": "AcSpeak",
  Invite: "Invite",
  Promote: "Promote",
  Remove: "Remove",
  Emblem: "Emblem",
  "View Info": "View",
  Claim: "Claim",
  Upgrade: "Upgrade",
  Release: "Release",
  Buff: "Buff",
  Dues: "Dues",
  Withdraw: "Withdraw",
  Alliance: "Alli",
};

export const rightsOf = (rank?: GuildRankInfo): Record<string, boolean> => {
  const rights: Record<string, boolean> = {};
  ALL_RIGHTS.forEach((key) => {
    rights[key] = rank?.level === 0;
  });
  if (rank?.rights) {
    Object.entries(rank.rights).forEach(([key, value]) => {
      rights[key] = value;
    });
  } else {
    (rank?.permissions ?? []).forEach((label) => {
      const key = LABEL_TO_RIGHT[label];
      if (key) rights[key] = true;
    });
  }
  return rights;
};

interface Props {
  ranks: GuildRankInfo[];
  members: GuildMemberSummary[];
  canEdit: boolean;
  onSaved: () => Promise<unknown>;
}

/** Ranks tab: pick a rank, rename it, and switch its rights on and off. */
export default function GuildRanks({
  ranks,
  members,
  canEdit,
  onSaved,
}: Props) {
  const [selectedLevel, setSelectedLevel] = useState(
    ranks.find((rank) => rank.level > 0)?.level ?? 0,
  );
  const selected =
    ranks.find((rank) => rank.level === selectedLevel) ?? ranks[0];
  const [title, setTitle] = useState(selected?.title ?? "");
  const [rights, setRights] = useState(() => rightsOf(selected));
  const [saving, setSaving] = useState(false);

  // A new selection, or fresh data after a save, resets the draft.
  useEffect(() => {
    setTitle(selected?.title ?? "");
    setRights(rightsOf(selected));
  }, [selected]);

  const memberCounts = useMemo(() => {
    const counts: Record<number, number> = {};
    members.forEach((member) => {
      const level = member.rankLevel ?? -1;
      counts[level] = (counts[level] ?? 0) + 1;
    });
    return counts;
  }, [members]);

  if (!selected) {
    return (
      <div className="flex flex-1 items-center justify-center text-sm text-neutral-400">
        The server did not send this guild's ranks.
      </div>
    );
  }

  const locked = selected.level === 0;
  const editable = canEdit && !locked;
  const saved = rightsOf(selected);
  const dirty =
    title.trim() !== (selected.title ?? "") ||
    ALL_RIGHTS.some((key) => rights[key] !== saved[key]);

  const save = async () => {
    setSaving(true);
    try {
      const response: any = await updateGuildRank(
        selected.level,
        title.trim(),
        rights,
      );
      if (!response?.success) {
        throw new Error(response?.error || "Could not save the rank.");
      }
      toast.success(`${title.trim() || selected.title} saved.`);
      await onSaved();
    } catch (error) {
      toast.error(
        error instanceof Error ? error.message : "Could not save the rank.",
      );
    } finally {
      setSaving(false);
    }
  };

  return (
    <div className="flex min-h-0 flex-1 gap-3 px-3">
      <section
        className={`${guildPanelClass} flex w-[290px] shrink-0 flex-col`}
      >
        <div className="bt-border-b flex items-center justify-between px-4 pb-[10px] pt-[14px]">
          <SectionTitle>Guild Ranks</SectionTitle>
          <span className="text-[13px] text-neutral-500">
            {canEdit ? "Select a rank to edit" : "Read only"}
          </span>
        </div>
        <div className="min-h-0 flex-1 overflow-y-auto">
          {ranks.map((rank) => {
            const count = memberCounts[rank.level] ?? 0;
            const held = ALL_RIGHTS.filter((key) => rightsOf(rank)[key]).length;
            const isSelected = rank.level === selected.level;
            return (
              <button
                key={rank.level}
                type="button"
                aria-pressed={isSelected}
                onClick={() => setSelectedLevel(rank.level)}
                className={`flex w-full items-center gap-[10px] border-b border-neutral-700/35 px-3 py-[9px] text-left hover:bg-white/5 ${
                  isSelected
                    ? "bg-[#d9b770]/10 shadow-[inset_0_0_0_1px_rgba(217,183,112,0.55)]"
                    : ""
                }`}
              >
                <span className="ysabeauBold w-[22px] text-[15px] text-neutral-500">
                  {rank.level}
                </span>
                <span className="flex min-w-0 flex-1 flex-col gap-px">
                  <span className="ysabeauBold truncate text-[15px] text-[#e8dcc4]">
                    {rank.title}
                  </span>
                  <span className="text-[13px] text-neutral-500">
                    {count === 1 ? "1 member" : `${count} members`} · {held} of{" "}
                    {ALL_RIGHTS.length} rights
                  </span>
                </span>
              </button>
            );
          })}
        </div>
      </section>

      <section className={`${guildPanelClass} flex min-w-0 flex-1 flex-col`}>
        <div className="bt-border-b flex items-end gap-[14px] px-4 pb-3 pt-[14px]">
          <div className="flex flex-1 flex-col gap-[6px]">
            <label
              htmlFor="guild-rank-title"
              className="text-[13px] text-neutral-400"
            >
              Rank {selected.level} name
            </label>
            <input
              id="guild-rank-title"
              className="bt-field w-full"
              maxLength={24}
              disabled={!editable}
              value={title}
              onChange={(event) => setTitle(event.target.value)}
            />
          </div>
          {canEdit && (
            <>
              <span
                className={`whitespace-nowrap pb-[10px] text-sm ${dirty ? "text-amber-400" : "text-neutral-500"}`}
              >
                {dirty ? "Unsaved changes" : "All changes saved"}
              </span>
              <BTTextButton
                disabled={!dirty || saving}
                onClick={() => {
                  setTitle(selected.title ?? "");
                  setRights(rightsOf(selected));
                }}
              >
                Revert
              </BTTextButton>
              <BTTextButton
                colorScheme="yellow"
                disabled={!dirty || saving}
                onClick={() => void save()}
              >
                Save Changes
              </BTTextButton>
            </>
          )}
        </div>
        <div className="grid min-h-0 flex-1 grid-cols-2 content-start gap-x-7 overflow-y-auto px-4 pb-3 pt-1">
          {(locked || !canEdit) && (
            <div className="col-span-2 mt-2 border border-[#d9b770]/40 bg-[#d9b770]/5 px-3 py-[9px] text-sm text-[#e5d3a6]">
              {locked
                ? "The Guildmaster rank always has every right and cannot be changed."
                : "Only the Guildmaster can change ranks. You can see what each rank is allowed to do."}
            </div>
          )}
          {RANK_RIGHT_GROUPS.map((group) => (
            <div key={group.name} className="mt-[10px] flex flex-col">
              <span className="ysabeauBold pb-[2px] pt-[6px] text-[15px] text-[#d9b770]">
                {group.name}
              </span>
              {group.rights.map((right) => {
                const on = Boolean(rights[right.key]);
                return (
                  <div
                    key={right.key}
                    className="flex items-center justify-between gap-[14px] border-b border-neutral-700/30 py-2"
                  >
                    <span className="flex flex-col gap-px">
                      <span className="text-sm text-[#f2efe8]">
                        {right.label}
                      </span>
                      <span className="text-[13px] leading-[1.3] text-neutral-500">
                        {right.description}
                      </span>
                    </span>
                    <button
                      type="button"
                      role="switch"
                      aria-checked={on}
                      aria-label={right.label}
                      disabled={!editable}
                      onClick={() =>
                        setRights((current) => ({
                          ...current,
                          [right.key]: !on,
                        }))
                      }
                      className={`relative h-[20px] w-[38px] shrink-0 border ${
                        on
                          ? "border-[#d9b770]/80 bg-[#d9b770]/20"
                          : "border-neutral-500/90 bg-black/50"
                      } ${editable ? "cursor-pointer" : "cursor-default opacity-60"}`}
                    >
                      <span
                        className={`absolute top-[2px] h-[14px] w-[14px] ${
                          on
                            ? "left-[20px] bg-[#f1d08a]"
                            : "left-[2px] bg-[#7a756f]"
                        }`}
                      />
                    </button>
                  </div>
                );
              })}
            </div>
          ))}
        </div>
      </section>
    </div>
  );
}
