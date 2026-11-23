import { useMemo, type ReactNode } from "react";
import { BTTooltip } from "../design-system";
import type { CharacterSheet, CharacterSheetBonus, CharacterSheetFormula } from "./useCharacterSheet";
import FormulaTooltip from "./FormulaTooltip";

const SECTION_CLASS = "ysabeauBold text-base text-btgold";

// The order groups are shown in; anything else follows.
const GROUP_ORDER = [
  "Health, power and armour",
  "Cap increases",
  "Magic",
  "Skills",
  "Focus",
  "Other",
];

function Header({ children, right }: { children: ReactNode; right?: ReactNode }) {
  return (
    <div className="mb-[6px] flex h-[28px] shrink-0 items-center justify-between border-b border-neutral-700/55 px-[2px]">
      <span className={`${SECTION_CLASS} truncate`}>{children}</span>
      {right ? <span className="shrink-0 text-[13px] text-neutral-400">{right}</span> : null}
    </div>
  );
}

/** Takes no ref or mouse handlers: inside a BTTooltip it needs a wrapping element. */
function Row({ name, value, tone }: { name: string; value: ReactNode; tone?: string }) {
  return (
    <div className="grid h-[22px] grid-cols-[minmax(0,1fr)_auto] items-center gap-x-2 px-[2px] text-left text-sm hover:bg-neutral-800/50">
      <span className="truncate text-neutral-300">{name}</span>
      <span className={`text-right text-[15px] ${tone ?? "text-white"}`}>{value}</span>
    </div>
  );
}

const pct = (v: number | undefined, digits = 0) =>
  v == null ? "-" : `${digits ? v.toFixed(digits) : Math.round(v)}%`;

/** Every combat number the sheet carries, in one column. */
function CombatColumn({ sheet }: { sheet: CharacterSheet | null }) {
  const c = sheet?.combat;
  if (!c) return <div className="px-[2px] py-2 text-sm text-neutral-500">Loading...</div>;
  // [combat field, label, shown value]; the field also keys the row's formula tooltip.
  // No melee/style/spell damage or spell range: those are ToA item bonuses Blackthorn does not use.
  const rows: [string, string, ReactNode][] = [
    ["maxHealth", "Hit points", c.maxHealth],
    ["maxMana", "Power", c.maxMana],
    ["maxEndurance", "Endurance", c.maxEndurance],
    ["armorFactor", "Armour factor", c.armorFactor],
    ["weaponSkill", "Weapon skill", c.weaponSkill || "-"],
    ["weaponDamage", "Weapon damage", c.weaponDamage ? c.weaponDamage.toFixed(1) : "-"],
    ["meleeSpeed", "Swing speed", c.meleeSpeed ? `${c.meleeSpeed.toFixed(1)}s` : "-"],
    ["meleeHaste", "Melee haste", pct(c.meleeHaste, 1)],
    ["critMelee", "Melee critical", pct(c.critMelee)],
    ["evade", "Evade (base)", pct(c.evade, 1)],
    ["parry", "Parry (base)", pct(c.parry, 1)],
    ["block", "Block (base)", pct(c.block, 1)],
    ["castSpeed", "Casting speed", pct(c.castSpeed, 1)],
    ["critSpell", "Spell critical", pct(c.critSpell)],
    ["critHeal", "Heal critical", pct(c.critHeal)],
  ];
  return (
    <>
      {rows.map(([key, name, value]) => (
        <FormulaRow key={key} name={name} value={value} formula={sheet?.combatFormulas?.[key]} />
      ))}
      {c.constitutionLost > 0 && (
        <Row name="Constitution lost" value={c.constitutionLost} tone="text-yellow-300" />
      )}
    </>
  );
}

const signed = (v: number) => (v > 0 ? `+${v}` : `${v}`);

/** A combat row, with how its number is worked out in a tooltip when the server sent it. */
function FormulaRow({ name, value, formula }: { name: string; value: ReactNode; formula?: CharacterSheetFormula }) {
  const row = <Row name={name} value={value} />;
  if (!formula) return row;
  return (
    <BTTooltip placement="right" tooltip={<FormulaTooltip name={name} value={value} formula={formula} />}>
      <div>{row}</div>
    </BTTooltip>
  );
}

/** A bonus row: the amount that counts, its cap and how far over or under it in a tooltip. */
function BonusRow({ bonus }: { bonus: CharacterSheetBonus }) {
  const capped = bonus.cap > 0;
  const over = capped && bonus.value > bonus.cap;
  const full = capped && bonus.value === bonus.cap;
  // Show what counts: anything past the cap does nothing, so it is not added to the number.
  const counted = capped ? Math.min(bonus.value, bonus.cap) : bonus.value;
  const row = (
    <Row
      name={bonus.name}
      value={signed(counted)}
      tone={over ? "text-yellow-300" : full ? "text-btgold" : "text-white"}
    />
  );
  if (!capped) return row;
  return (
    <BTTooltip
      placement="left"
      tooltip={
        <div className="text-[13px] leading-5">
          <div className="ysabeauBold text-white">{bonus.name}</div>
          <div>Items {signed(counted)} (cap {bonus.cap})</div>
          {over ? (
            <div className="text-yellow-300">{bonus.value - bonus.cap} more on items is over the cap and does nothing</div>
          ) : full ? (
            <div className="text-btgold">At the cap</div>
          ) : (
            <div>{bonus.cap - bonus.value} below the cap</div>
          )}
        </div>
      }
    >
      <div>{row}</div>
    </BTTooltip>
  );
}

/**
 * The full combat summary, and every magic bonus the worn items add up to, set
 * against the cap the server holds it to. Stats and resists stay on the
 * Equipment tab.
 */
export default function BonusesTab({ sheet }: { sheet: CharacterSheet | null }) {
  const groups = useMemo(() => {
    const byGroup = new Map<string, CharacterSheetBonus[]>();
    for (const bonus of sheet?.bonuses ?? []) {
      const list = byGroup.get(bonus.group) ?? [];
      list.push(bonus);
      byGroup.set(bonus.group, list);
    }
    const rank = (g: string) => {
      const i = GROUP_ORDER.indexOf(g);
      return i < 0 ? GROUP_ORDER.length : i;
    };
    return [...byGroup.entries()]
      .sort(([a], [b]) => rank(a) - rank(b) || a.localeCompare(b))
      .map(([title, list]) => ({ title, list: list.sort((a, b) => a.name.localeCompare(b.name)) }));
  }, [sheet?.bonuses]);

  // Two columns of bonus groups, balanced by row count.
  const columns = useMemo(() => {
    const cols: (typeof groups)[] = [[], []];
    const size = [0, 0];
    for (const group of groups) {
      const i = size[0] <= size[1] ? 0 : 1;
      cols[i].push(group);
      size[i] += group.list.length + 2;
    }
    return cols;
  }, [groups]);

  const overCap = (sheet?.bonuses ?? []).filter((b) => b.cap > 0 && b.value > b.cap).length;

  return (
    <div className="flex h-full min-h-0 gap-[16px]">
      <div className="flex w-[300px] shrink-0 flex-col">
        <Header>Combat</Header>
        <div className="min-h-0 flex-1 overflow-y-auto pr-1" style={{ scrollbarGutter: "stable" }}>
          <CombatColumn sheet={sheet} />
        </div>
      </div>
      <div className="flex min-w-0 flex-1 flex-col">
        <Header right={overCap ? <span className="text-yellow-300">{overCap} over cap</span> : null}>
          Item bonuses
        </Header>
        {sheet && groups.length === 0 && (
          <div className="px-[2px] py-2 text-left text-sm text-neutral-500">
            Your worn items add no bonuses beyond stats and resists.
          </div>
        )}
        <div className="flex min-h-0 flex-1 gap-[16px] overflow-y-auto pr-1" style={{ scrollbarGutter: "stable" }}>
          {columns.map((col, i) => (
            <div key={i} className="min-w-0 flex-1">
              {col.map((group) => (
                <div key={group.title} className="mb-[8px]">
                  <div className="px-[2px] pb-[2px] pt-[4px] text-left text-[13px] uppercase text-neutral-400">
                    {group.title}
                  </div>
                  {group.list.map((bonus) => (
                    <BonusRow key={bonus.key} bonus={bonus} />
                  ))}
                </div>
              ))}
            </div>
          ))}
        </div>
        {groups.length > 0 && (
          <div className="mt-[6px] shrink-0 text-left text-[13px] text-neutral-500">
            Gold: at the cap. Yellow: over the cap, the extra does nothing. Hover a bonus for its cap.
          </div>
        )}
      </div>
    </div>
  );
}
