import abilityData from "../../data/ability_data.json";
import spellData from "../../data/spell_data.json";
import type { StatusEffect } from "../api/statusEffects";
import { seLog } from "./log";

/** One row of the server's exported spell table. */
export interface SpellInfo {
  tooltipId: number;
  spellId: number;
  icon: number;
  name: string;
  description: string;
  spellType: string;
  level: number;
  powerCost: number;
  costType: string;
  castTime: number;
  isInstant: boolean;
  range: number;
  radius: number;
  duration: number;
  recastDelay: number;
  frequency: number;
  concentration: number;
  damageType: string;
  target: string;
  isFocus: boolean;
  isPulsing: boolean;
}

/**
 * What is known about an effect beyond the icon and countdown the server sends.
 *
 * Plain data on purpose: it is emitted to the tooltip overlay, which is another
 * webview, so nothing here may be anything but JSON.
 */
export interface EffectInfo {
  /** Abilities carry a description and nothing else worth tabulating. */
  kind: "spell" | "ability";
  name: string;
  description: string;
  spell?: SpellInfo;
  /** The spell answered to the effect's own name rather than merely sharing its
   *  tooltip id. A spell that only shares the id is a guess: it is kept for the
   *  icon, which has nothing better to go on, but nothing it says about itself
   *  is put on screen. */
  matchedByName?: boolean;
  /** The player is protected from this rather than carrying it — an immunity
   *  timer or a disabled effect. A property of this one instance, not of the
   *  spell, so it is stamped on after the tables have been consulted. */
  immune?: boolean;
}

interface AbilityRow {
  name: string;
  description: string;
  icon: number;
}

const SPELLS = spellData as SpellInfo[];

/**
 * What an effect's `Tip` can land on.
 *
 * A tooltip id is not unique — a spell has one of its own and others may point
 * at the same one to reuse its text — and the server's own index drops the
 * duplicates as it loads. The export is a flat array precisely so they survive,
 * so nothing is dropped here either: every candidate is kept and the choice is
 * made per effect, where the name the server is already showing can settle it.
 *
 * A spell exported with no tooltip id is delved by its icon instead, which is
 * the fallback the server applies before it sends `Tip` — so it is indexed
 * under that, never under a shared zero. Explicit ids are indexed first, which
 * leaves them ahead of the icon-derived entries they collide with.
 */
const SPELLS_BY_TOOLTIP_ID = new Map<number, SpellInfo[]>();
const indexSpell = (key: number, spell: SpellInfo) => {
  if (!key) return;
  const candidates = SPELLS_BY_TOOLTIP_ID.get(key);
  if (candidates) candidates.push(spell);
  else SPELLS_BY_TOOLTIP_ID.set(key, [spell]);
};
for (const spell of SPELLS) {
  if (spell.tooltipId) indexSpell(spell.tooltipId, spell);
}
for (const spell of SPELLS) {
  if (!spell.tooltipId) indexSpell(spell.icon, spell);
}

// Abilities have no tooltip id, so the icon is all there is to match on. Icon 0
// means "no icon" rather than an icon numbered zero, and would otherwise claim
// every effect whose spell wasn't found.
const ABILITIES_BY_ICON = new Map<number, AbilityRow[]>();
for (const ability of (abilityData as { abilities: AbilityRow[] }).abilities) {
  if (!ability.icon) continue;
  const candidates = ABILITIES_BY_ICON.get(ability.icon);
  if (candidates) candidates.push(ability);
  else ABILITIES_BY_ICON.set(ability.icon, [ability]);
}

// The server logs how many duplicate tooltip ids it dropped as it loaded its
// own index; this is the same count seen from the other end, kept for comparing
// the two after a re-export.
seLog("effectInfo", "spell and ability index built", {
  spells: SPELLS.length,
  tooltipKeys: SPELLS_BY_TOOLTIP_ID.size,
  ambiguousKeys: [...SPELLS_BY_TOOLTIP_ID.values()].filter(
    (candidates) => candidates.length > 1,
  ).length,
  // No tooltip id and no icon to fall back to: nothing can ever reach these.
  unreachableSpells: SPELLS.filter((spell) => !spell.tooltipId && !spell.icon)
    .length,
  abilityIcons: ABILITIES_BY_ICON.size,
});

const normalise = (name: string) => name.trim().toLowerCase();

/** Ability names are templates — "Stag %n" is "Stag 3" once the server has
 *  filled in the level — so they are matched on what comes before the
 *  placeholder rather than on the whole string. */
const abilityNameMatches = (ability: AbilityRow, effectName: string) => {
  const stem = normalise(ability.name.split("%")[0]);
  return stem.length > 0 && normalise(effectName).startsWith(stem);
};

/** The spell that owns the tooltip id, the others having only borrowed it to
 *  reuse its text. */
const pickSpell = (candidates: SpellInfo[]) =>
  candidates.find((spell) => spell.spellId === spell.tooltipId) ??
  candidates[0];

const pickAbility = (candidates: AbilityRow[], effect: StatusEffect) => {
  if (candidates.length === 1) return candidates[0];
  return (
    candidates.find((ability) => abilityNameMatches(ability, effect.Name)) ??
    candidates[0]
  );
};

const asSpell = (spell: SpellInfo): EffectInfo => ({
  kind: "spell",
  name: spell.name,
  description: spell.description,
  spell,
  matchedByName: true,
});

/**
 * A spell that shares the effect's tooltip id and nothing else, which is not
 * enough to say it is the effect's spell — Rested arrives as tip 520, and spell
 * 520 is an unrelated Disintegrating Cloud.
 *
 * It is kept, because the icon may yet need something to fall back on, but the
 * effect keeps its own name and none of the spell's text is shown: the client
 * delves Rested as nothing but "Rested", and so do we.
 */
const asGuessedSpell = (
  spell: SpellInfo,
  effect: StatusEffect,
): EffectInfo => ({
  kind: "spell",
  name: effect.Name,
  description: "",
  spell,
  matchedByName: false,
});

// The server's name is kept rather than the file's: it is the one with the
// ability's level already filled into the template.
const asAbility = (ability: AbilityRow, effect: StatusEffect): EffectInfo => ({
  kind: "ability",
  name: effect.Name,
  description: ability.description,
});

/**
 * What to put in an effect's tooltip.
 *
 * `Tip` is the delve key, so the spell table answers first — including for a
 * spell with no tooltip id of its own, which the server has already resolved to
 * its icon by the time it reaches us. What is left is a class ability: not a
 * spell, with no tooltip id at either end, so the icon is all there is to go on.
 *
 * The awkward case is an effect whose `Tip` is just its `Icon` again, which is
 * what an ability looks like — "Hidden" arrives as tip 403, icon 403, and spell
 * 403 is an unrelated Bolstering Gust. It is not a reliable tell on its own,
 * since 2429 spells also carry a tooltip id equal to their icon. So the name
 * decides first: a spell whose name is the one the server is already showing is
 * taken outright, and only when nothing in the spell table answers to that name
 * does a matching icon in the ability table get to claim the effect.
 */
export const lookupEffectInfo = (effect: StatusEffect): EffectInfo | null => {
  const info = resolveEffectInfo(effect) ?? asUnknownEffect(effect);
  return info && { ...info, immune: effect.Imm };
};

/**
 * An effect neither table answers for. The server's own name is all there is to
 * say about it, but it is said in the same tooltip as everything else: the
 * alternative was the browser's native hover text, which is drawn in a style of
 * its own and — being a native popup over a surface sized to its content — made
 * the window itself move.
 */
const asUnknownEffect = (effect: StatusEffect): EffectInfo | null =>
  effect.Name.trim()
    ? {
        kind: "spell",
        name: effect.Name,
        description: "",
        matchedByName: false,
      }
    : null;

const resolveEffectInfo = (effect: StatusEffect): EffectInfo | null => {
  const spellCandidates = SPELLS_BY_TOOLTIP_ID.get(effect.Tip) ?? [];

  const named = spellCandidates.find(
    (spell) => normalise(spell.name) === normalise(effect.Name),
  );
  if (named) return asSpell(named);

  const abilityCandidates = ABILITIES_BY_ICON.get(effect.Icon) ?? [];
  if (effect.Tip === effect.Icon && abilityCandidates.length) {
    return asAbility(pickAbility(abilityCandidates, effect), effect);
  }

  if (spellCandidates.length) {
    return asGuessedSpell(pickSpell(spellCandidates), effect);
  }
  if (abilityCandidates.length) {
    return asAbility(pickAbility(abilityCandidates, effect), effect);
  }

  return null;
};
