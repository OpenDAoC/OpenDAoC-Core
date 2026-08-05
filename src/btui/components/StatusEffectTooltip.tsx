import type { EffectInfo, SpellInfo } from "../statuseffects/effectInfo";

const formatSeconds = (seconds: number) => {
  const total = Math.round(seconds);
  if (total <= 0) return "0s";

  const hours = Math.floor(total / 3600);
  const minutes = Math.floor((total % 3600) / 60);
  const rest = total % 60;

  return [
    hours ? `${hours}h` : null,
    minutes ? `${minutes}m` : null,
    rest ? `${rest}s` : null,
  ]
    .filter(Boolean)
    .join(" ");
};

// Sub-second values are real here — pulse frequencies go down to half a second
// — so this keeps a decimal where `formatSeconds` would round it away.
const formatMilliseconds = (ms: number) => `${Number((ms / 1000).toFixed(1))}s`;

// A negative cost is a share of the pool rather than a flat amount.
const formatCost = (spell: SpellInfo) => {
  const amount =
    spell.powerCost < 0 ? `${Math.abs(spell.powerCost)}%` : spell.powerCost;
  return `${amount} ${spell.costType}`.trim();
};

/** The fields of a spell worth putting on screen, in the order they are shown.
 *  A field with a `show` is left out entirely when it has nothing to say —
 *  most spells do not pulse, hold concentration or have a radius, and a column
 *  of zeroes only buries the handful of numbers that matter. */
const SPELL_FIELDS: Array<{
  label: string;
  show?: (spell: SpellInfo) => boolean;
  value: (spell: SpellInfo) => string;
}> = [
  { label: "Level", value: (spell) => String(spell.level) },
  {
    label: "Cost",
    // A concentration buff is paid for and held in concentration, so a zero
    // here is what it doesn't cost rather than what it does.
    show: (spell) => spell.powerCost !== 0 || spell.concentration <= 0,
    value: formatCost,
  },
  {
    label: "Cast time",
    // The instant flag says the same thing as a zero cast time, and reads the
    // way the game's own delve does.
    value: (spell) =>
      spell.isInstant ? "Instant" : `${(spell.castTime / 1000).toFixed(1)}s`,
  },
  {
    label: "Duration",
    // Likewise: a concentration buff lasts as long as it is held, so it has no
    // duration of its own to state.
    show: (spell) => spell.duration > 0 || spell.concentration <= 0,
    value: (spell) => formatSeconds(spell.duration),
  },
  {
    label: "Concentration",
    show: (spell) => spell.concentration > 0,
    value: (spell) => String(spell.concentration),
  },
  {
    label: "Recast",
    show: (spell) => spell.recastDelay > 0,
    value: (spell) => formatSeconds(spell.recastDelay),
  },
  {
    label: "Range",
    show: (spell) => spell.range > 0,
    value: (spell) => String(spell.range),
  },
  {
    label: "Radius",
    show: (spell) => spell.radius > 0,
    value: (spell) => String(spell.radius),
  },
  {
    label: "Frequency",
    show: (spell) => spell.frequency > 0,
    value: (spell) => formatMilliseconds(spell.frequency),
  },
  {
    label: "Damage type",
    // Essence is what the server fills in when a spell does no damage of any
    // particular kind, so it says nothing about the spell.
    show: (spell) =>
      Boolean(spell.damageType) && spell.damageType.toLowerCase() !== "essence",
    value: (spell) => spell.damageType,
  },
  { label: "Target", value: (spell) => spell.target || "—" },
  { label: "Focus", show: (spell) => spell.isFocus, value: () => "Yes" },
  { label: "Pulsing", show: (spell) => spell.isPulsing, value: () => "Yes" },
];

/** The ids the spell is known by, which are very often the same number said
 *  three times — a spell delved by its own id, its icon standing in for a
 *  tooltip it doesn't have. Only the ones that say something new are kept, in
 *  the order they are listed here, so a spell whose ids all agree reads as a
 *  single "Tooltip 1234". */
const formatSpellIds = (spell: SpellInfo) => {
  const entries: Array<[string, number]> = [
    ["Tooltip", spell.tooltipId],
    ["Spell", spell.spellId],
    ["Icon", spell.icon],
  ];

  const seen = new Set<number>();
  const distinct: string[] = [];
  for (const [label, id] of entries) {
    if (seen.has(id)) continue;
    seen.add(id);
    distinct.push(`${label} ${id}`);
  }

  return distinct.join(" · ");
};

export default function StatusEffectTooltip({ info }: { info: EffectInfo }) {
  // A spell the effect was only guessed onto is there for the icon's sake. Its
  // numbers are not this effect's numbers, so they are left off and the tooltip
  // is the bare name — which is all the client itself shows for these.
  const spell = info.matchedByName ? info.spell : undefined;

  return (
    <div
      className="pointer-events-none text-left text-[13px] text-neutral-100"
      style={{
        background: "rgba(10,10,10,0.97)",
        border: "1px solid rgba(76,72,68,0.72)",
        boxShadow: "0 8px 18px rgba(0,0,0,0.75)",
        minWidth: 192,
        maxWidth: 340,
      }}
    >
      <div className="border-b border-[#4a4540]/50 px-2 py-[3px] text-[14px] font-bold leading-tight text-btgold">
        {info.name}
      </div>

      {/* What the icon is doing there at all: the countdown on it is how long
          the protection lasts, not how long the effect has left to run. */}
      {info.immune && (
        <div className="border-b border-[#4a4540]/50 bg-[#3a1414]/70 px-2 py-[3px] text-[12px] font-semibold leading-tight text-[#f0908a]">
          Protected from this effect
        </div>
      )}

      {info.description && (
        <div className="px-2 py-1 leading-snug text-neutral-200">
          {info.description}
        </div>
      )}

      {spell && (
        <>
          {/* One field per line, so what a value sits under stays the same
              whichever of the optional fields a given spell drops. */}
          <div className="border-t border-neutral-800/70 px-2 py-1">
            {SPELL_FIELDS.filter((field) => field.show?.(spell) ?? true).map(
              (field) => (
                <div
                  key={field.label}
                  className="flex justify-between gap-4 leading-tight text-neutral-400"
                >
                  <span>{field.label}</span>
                  <span className="text-btgold">{field.value(spell)}</span>
                </div>
              ),
            )}
          </div>

          <div className="border-t border-neutral-800/70 px-2 py-[2px] text-[11px] leading-tight text-neutral-500">
            {formatSpellIds(spell)}
          </div>
        </>
      )}
    </div>
  );
}
