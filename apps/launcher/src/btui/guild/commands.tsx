import { useMemo, useState } from "react";
import DAoCCheckbox from "../components/DAoCCheckbox";
import { BTSearchField } from "../design-system";
import { guildPanelClass } from "./ui";

type Category = "Members" | "Guild" | "Alliance";

interface GuildCommand {
  command: string;
  description: string;
  category: Category;
  /** Rank right the server checks; "Leader" is the guildmaster only. Absent: everyone. */
  needs?: string;
}

const NEEDS_LABEL: Record<string, string> = {
  Leader: "Guildmaster",
  Invite: "Invite right",
  Remove: "Remove right",
  Promote: "Promote right",
  Buff: "Buff right",
  Alli: "Alliance right",
};

// The /gc subcommands players can use, with the right each one checks on the server.
const COMMANDS: GuildCommand[] = [
  {
    command: "/gc who",
    description: "List the guild members who are online.",
    category: "Members",
  },
  {
    command: "/gc info",
    description: "Show guild points, dues, banner and claimed keep.",
    category: "Guild",
  },
  {
    command: "/gc ranks",
    description: "Show every rank with the rights it has.",
    category: "Guild",
  },
  { command: "/gc quit", description: "Leave the guild.", category: "Members" },
  {
    command: "/gc form <name>",
    description: "Form a new guild. You need a group, and it costs gold.",
    category: "Guild",
  },
  {
    command: "/gc summon",
    description: "Summon the guild banner for your group.",
    category: "Guild",
  },
  {
    command: "/gc unsummon",
    description: "Put the summoned banner away.",
    category: "Guild",
  },
  {
    command: "/gc alliance",
    description: "Show your alliance, its leader and member guilds.",
    category: "Alliance",
  },
  {
    command: "/gc invite <player>",
    description:
      "Invite a player to the guild. Uses your target if you give no name.",
    category: "Members",
    needs: "Invite",
  },
  {
    command: "/gc remove <player>",
    description: "Remove a member from the guild.",
    category: "Members",
    needs: "Remove",
  },
  {
    command: "/gc removeaccount <player>",
    description: "Remove every character on a member's account.",
    category: "Members",
    needs: "Remove",
  },
  {
    command: "/gc promote <player> <rank>",
    description: "Raise a member to a higher rank.",
    category: "Members",
    needs: "Promote",
  },
  {
    command: "/gc demote <player> <rank>",
    description: "Lower a member to a lower rank.",
    category: "Members",
    needs: "Promote",
  },
  {
    command: "/gc buff",
    description: "Choose and activate the guild buff.",
    category: "Guild",
    needs: "Buff",
  },
  {
    command: "/gc ainvite",
    description: "Invite another guild into your alliance. Target its leader.",
    category: "Alliance",
    needs: "Alli",
  },
  {
    command: "/gc acancel",
    description: "Cancel a pending alliance invitation.",
    category: "Alliance",
    needs: "Alli",
  },
  {
    command: "/gc aleader",
    description: "Pass alliance leadership to another guild.",
    category: "Alliance",
    needs: "Alli",
  },
  {
    command: "/gc motd <text>",
    description: "Set the guild message of the day.",
    category: "Guild",
    needs: "Leader",
  },
  {
    command: "/gc omotd <text>",
    description: "Set the officers' message of the day.",
    category: "Guild",
    needs: "Leader",
  },
  {
    command: "/gc amotd <text>",
    description: "Set the alliance message of the day.",
    category: "Alliance",
    needs: "Leader",
  },
  {
    command: "/gc leader <player>",
    description: "Hand leadership of the guild to another member.",
    category: "Guild",
    needs: "Leader",
  },
  {
    command: "/gc emblem",
    description: "Redesign the guild emblem. Costs gold after the first time.",
    category: "Guild",
    needs: "Leader",
  },
  {
    command: "/gc webpage <address>",
    description: "Set the guild web page.",
    category: "Guild",
    needs: "Leader",
  },
  {
    command: "/gc email <address>",
    description: "Set the guild contact e-mail.",
    category: "Guild",
    needs: "Leader",
  },
];

const CATEGORIES: Array<"All" | Category> = [
  "All",
  "Members",
  "Guild",
  "Alliance",
];

interface Props {
  isLeader: boolean;
  /** The viewer's own rank rights, by server key. */
  rights: Record<string, boolean>;
}

/** Commands tab: every /gc command, filterable to the ones this rank can use. */
export default function GuildCommands({ isLeader, rights }: Props) {
  const [query, setQuery] = useState("");
  const [category, setCategory] = useState<"All" | Category>("All");
  const [onlyMine, setOnlyMine] = useState(true);

  const canUse = (command: GuildCommand) =>
    !command.needs ||
    isLeader ||
    (command.needs !== "Leader" && Boolean(rights[command.needs]));

  const rows = useMemo(() => {
    const q = query.trim().toLowerCase();
    return COMMANDS.filter(
      (command) =>
        (!onlyMine || canUse(command)) &&
        (category === "All" || command.category === category) &&
        (!q ||
          command.command.toLowerCase().includes(q) ||
          command.description.toLowerCase().includes(q)),
    );
    // canUse depends only on isLeader and rights.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [query, category, onlyMine, isLeader, rights]);

  return (
    <div className="flex min-h-0 flex-1 flex-col gap-2 px-3">
      <div className="flex items-center gap-[10px]">
        <BTSearchField
          containerClassName="w-[240px]"
          placeholder="Search commands"
          aria-label="Search commands"
          value={query}
          onChange={(event) => setQuery(event.target.value)}
        />
        <div
          className="flex gap-[6px]"
          role="group"
          aria-label="Command category"
        >
          {CATEGORIES.map((item) => (
            <button
              key={item}
              type="button"
              aria-pressed={category === item}
              onClick={() => setCategory(item)}
              className={`h-[26px] whitespace-nowrap border px-[10px] text-[13px] ${
                category === item
                  ? "border-[#d9b770]/70 bg-[#d9b770]/10 text-[#f1d08a]"
                  : "border-neutral-600/80 bg-black/35 text-[#cfc6ba] hover:text-white"
              }`}
            >
              {item}
            </button>
          ))}
        </div>
        <div className="ml-auto">
          <DAoCCheckbox checked={onlyMine} onToggled={setOnlyMine}>
            <div className="whitespace-nowrap">Only commands I can use</div>
          </DAoCCheckbox>
        </div>
      </div>
      <div className={`${guildPanelClass} flex min-h-0 flex-1 flex-col`}>
        <div className="bt-border-b grid h-[32px] shrink-0 grid-cols-[290px_1fr_130px] items-center gap-[14px] px-[14px] text-[13px] text-neutral-400">
          <span>Command</span>
          <span>What it does</span>
          <span>Needs</span>
        </div>
        <div className="min-h-0 flex-1 overflow-y-auto">
          {rows.map((command) => (
            <div
              key={command.command}
              className="grid min-h-[36px] grid-cols-[290px_1fr_130px] items-center gap-[14px] border-b border-neutral-700/30 px-[14px] py-[6px]"
            >
              <span className="font-mono text-[13px] text-[#f1d08a]">
                {command.command}
              </span>
              <span className="text-sm leading-[1.35] text-neutral-100">
                {command.description}
              </span>
              <span
                className={`text-[13px] ${
                  !command.needs
                    ? "text-neutral-500"
                    : canUse(command)
                      ? "text-[#d9b770]"
                      : "text-[#e3a9a2]"
                }`}
              >
                {command.needs ? NEEDS_LABEL[command.needs] : "Everyone"}
              </span>
            </div>
          ))}
          {rows.length === 0 && (
            <div className="p-9 text-center text-sm text-neutral-500">
              No commands match.
            </div>
          )}
        </div>
      </div>
      <span className="text-[13px] text-neutral-500">
        Type these in chat. Fill in the parts in angle brackets; with a player
        targeted, many commands use your target.
      </span>
    </div>
  );
}
