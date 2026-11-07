import { useEffect, useMemo, useState } from "react";
import { BTSearchField, BTTooltip } from "../design-system";
import { httpGet } from "../../http/http";
import {
  getSequenceEditorData,
  type SequenceEditorSkill,
} from "../api/macroEditor";
import { iconSprite, type IconKind } from "../../icons";
import type { IconVersion } from "../../util";
import { useCharacterChange } from "../hooks/useCharacterChange";

const SECTION_CLASS = "ysabeauBold text-base text-btgold";

type DelveKind = "style" | "spell" | "ability";

// Delve text, fetched on first hover and kept for the window's life.
const delveCache = new Map<string, Promise<{ name?: string; lines: string[] } | null>>();
function readDelve(kind: DelveKind, skill: SequenceEditorSkill) {
  const key = `${kind}:${skill.id}:${skill.lineKey ?? ""}`;
  let entry = delveCache.get(key);
  if (!entry) {
    const line = kind === "spell" && skill.lineKey ? `&line=${encodeURIComponent(skill.lineKey)}` : "";
    entry = httpGet(`skill-delve?kind=${kind}&id=${skill.id}${line}`)
      .then((r: any) => (r?.success ? { name: r.name, lines: (r.lines ?? []) as string[] } : null))
      .catch(() => null);
    delveCache.set(key, entry);
    void entry.then((value) => { if (!value) delveCache.delete(key); });
  }
  return entry;
}

/** The game's own delve text for a skill, as its Styles / Spells / Abilities pages show it. */
function SkillDelve({ kind, skill }: { kind: DelveKind; skill: SequenceEditorSkill }) {
  const [delve, setDelve] = useState<{ name?: string; lines: string[] } | null | undefined>(undefined);
  useEffect(() => {
    let live = true;
    void readDelve(kind, skill).then((value) => { if (live) setDelve(value); });
    return () => { live = false; };
  }, [kind, skill]);
  // Drop the blank lines the packet text uses as spacers at the ends.
  const lines = (delve?.lines ?? []).map((l) => l.trimEnd());
  while (lines.length && !lines[0].trim()) lines.shift();
  while (lines.length && !lines[lines.length - 1].trim()) lines.pop();
  return (
    <div className="max-w-[340px] text-left">
      <div className="ysabeauBold text-[14px] text-white">{skill.name}</div>
      {delve === undefined && <div className="text-neutral-500">Loading...</div>}
      {delve === null && <div className="text-neutral-500">No information.</div>}
      {lines.map((line, i) => (line.trim() ? <div key={i}>{line}</div> : <div key={i} className="h-[6px]" />))}
    </div>
  );
}

interface Group {
  key: string;
  title: string;
  /** The spec the group's skills train under (their category), for its level. */
  spec?: string;
  skills: SequenceEditorSkill[];
}

/** Groups in first-seen order, each sorted by level then name. */
function groupBy(skills: SequenceEditorSkill[], titleOf: (s: SequenceEditorSkill) => string): Group[] {
  const groups = new Map<string, Group>();
  for (const skill of skills) {
    const title = titleOf(skill) || "Other";
    let group = groups.get(title);
    if (!group) {
      group = { key: title, title, spec: skill.category, skills: [] };
      groups.set(title, group);
    }
    group.skills.push(skill);
  }
  for (const group of groups.values())
    group.skills.sort((a, b) => a.level - b.level || a.name.localeCompare(b.name));
  return [...groups.values()];
}

function SkillRow({
  skill,
  kind,
  delveKind,
  iconVersion,
}: {
  skill: SequenceEditorSkill;
  kind: IconKind;
  delveKind: DelveKind;
  iconVersion: IconVersion;
}) {
  const sprite = iconSprite(skill.iconKind ?? kind, skill.icon, 24, iconVersion);
  return (
    <BTTooltip placement="right" tooltip={<SkillDelve kind={delveKind} skill={skill} />}>
    <div className="flex h-[28px] items-center gap-2 px-[2px] text-left text-sm hover:bg-neutral-800/50">
      <div
        className="h-[24px] w-[24px] shrink-0 border border-neutral-700/90 bg-black/70"
        style={sprite ? { background: sprite.background } : undefined}
      />
      <span className="min-w-0 flex-1 truncate text-neutral-200">{skill.name}</span>
      <span className="w-[28px] shrink-0 text-right text-[13px] text-neutral-500">
        {skill.level > 0 ? skill.level : ""}
      </span>
    </div>
    </BTTooltip>
  );
}

function Column({
  title,
  groups,
  kind,
  delveKind,
  iconVersion,
  empty,
  specLevels,
}: {
  title: string;
  groups: Group[];
  kind: IconKind;
  delveKind: DelveKind;
  iconVersion: IconVersion;
  empty: string;
  specLevels?: Map<string, number>;
}) {
  const count = groups.reduce((n, g) => n + g.skills.length, 0);
  return (
    <div className="flex min-h-0 min-w-0 flex-1 flex-col">
      <div className="mb-[6px] flex h-[28px] shrink-0 items-center justify-between border-b border-neutral-700/55 px-[2px]">
        <span className={SECTION_CLASS}>{title}</span>
        <span className="text-[13px] text-neutral-400">{count}</span>
      </div>
      <div className="min-h-0 flex-1 overflow-y-auto pr-1" style={{ scrollbarGutter: "stable" }}>
        {count === 0 && <div className="px-[2px] py-2 text-left text-sm text-neutral-500">{empty}</div>}
        {groups.map((group) => (
          <div key={group.key} className="mb-[8px]">
            {groups.length > 1 && (
              <div className="flex px-[2px] pb-[2px] pt-[4px] text-left text-[13px] uppercase text-neutral-400">
                <span className="min-w-0 flex-1 truncate">{group.title}</span>
                {(() => {
                  const level =
                    specLevels?.get((group.spec ?? "").toLowerCase()) ?? specLevels?.get(group.title.toLowerCase());
                  return level != null ? <span className="shrink-0 normal-case text-neutral-300">spec {level}</span> : null;
                })()}
              </div>
            )}
            {group.skills.map((skill) => (
              <SkillRow key={`${group.key}:${skill.id}`} skill={skill} kind={kind} delveKind={delveKind} iconVersion={iconVersion} />
            ))}
          </div>
        ))}
      </div>
    </div>
  );
}

/** Styles, spells and abilities the character can use, as the game's own Styles / Spells / Abilities pages list them. */
export default function SkillsTab({
  iconVersion,
  specs,
}: {
  iconVersion: IconVersion;
  /** Trained specialisations (the character sheet's), shown on the group headers. */
  specs?: { key: string; name: string; level: number }[];
}) {
  // Groups are titled by spec key (styles) or spell line name; either can match a spec.
  const specLevels = useMemo(() => {
    const map = new Map<string, number>();
    for (const spec of specs ?? []) {
      map.set(spec.key.toLowerCase(), spec.level);
      map.set(spec.name.toLowerCase(), spec.level);
    }
    return map;
  }, [specs]);
  const [data, setData] = useState<{
    styles: SequenceEditorSkill[];
    spells: SequenceEditorSkill[];
    abilities: SequenceEditorSkill[];
  } | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [query, setQuery] = useState("");

  const load = () => {
    getSequenceEditorData()
      .then((response) => {
        if (response?.success === false) setError(response.error ?? "Could not read your skills.");
        else {
          setError(null);
          setData({
            styles: response.styles ?? [],
            spells: response.spells ?? [],
            abilities: response.abilities ?? [],
          });
        }
      })
      .catch(() => setError("Could not read your skills."));
  };

  useEffect(load, []);
  useCharacterChange(load);

  const q = query.trim().toLowerCase();
  const match = (s: SequenceEditorSkill) =>
    !q || s.name.toLowerCase().includes(q) || (s.lineName ?? s.category ?? "").toLowerCase().includes(q);

  const groups = useMemo(() => {
    const filter = (list: SequenceEditorSkill[] | undefined) => (list ?? []).filter(match);
    return {
      styles: groupBy(filter(data?.styles), (s) => s.category ?? ""),
      spells: groupBy(filter(data?.spells), (s) => s.lineName ?? s.category ?? ""),
      abilities: groupBy(filter(data?.abilities), () => "Abilities"),
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [data, q]);

  return (
    <div className="flex h-full min-h-0 flex-col">
      <div className="mb-[8px] flex shrink-0 items-center gap-2">
        <BTSearchField
          containerClassName="w-[300px]"
          className="h-[30px] text-sm"
          placeholder="Search styles, spells and abilities"
          value={query}
          onChange={(event) => setQuery(event.target.value)}
          onKeyDown={(event) => {
            if (event.key === "Escape") setQuery("");
          }}
        />
        {error && <span className="text-[13px] text-yellow-300">{error}</span>}
      </div>
      <div className="flex min-h-0 flex-1 gap-[16px]">
        <Column title="Styles" groups={groups.styles} kind="style" delveKind="style" specLevels={specLevels} iconVersion={iconVersion} empty={data ? "No styles." : "Loading..."} />
        <Column title="Spells" groups={groups.spells} kind="spell" delveKind="spell" specLevels={specLevels} iconVersion={iconVersion} empty={data ? "No spells." : "Loading..."} />
        <Column title="Abilities" groups={groups.abilities} kind="icon" delveKind="ability" iconVersion={iconVersion} empty={data ? "No abilities." : "Loading..."} />
      </div>
    </div>
  );
}
