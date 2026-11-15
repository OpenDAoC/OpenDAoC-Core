import { eObjectType, eProperty, getPropertiesForRealm } from "../../util";
import { calculateBonusTypeUtility } from "../craftorder/craftData";
import { getSelectableSkillProps } from "../templatebuilder/ClassData";
import {
  ACUITY_EXCLUDED_CLASS_IDS,
  classBenefitsFromQuickness,
  classUsesPower,
  getClassManaStat,
} from "../templatebuilder/shared";

// Client mirror of KeepReforgeService's stat rules on the server. The server
// still validates every order; these keep the UI from offering what it rejects.

export const REFORGE_DEFAULT_ITEM_LEVEL = 50;

export interface ReforgeBonus {
  type: number;
  value: number;
}

/** The item as it was before reforging: what the stat budget and line count
 *  are measured against, and what un-reforging restores. */
export interface ReforgeBase {
  id_nb?: string;
  name?: string;
  // The level the reforge rules cap lines by.
  level?: number;
  // The base itself came from a keep forge, so restoring it keeps that mark.
  reforged?: boolean;
  utility: number;
  bonuses: ReforgeBonus[];
}

export function isStatProperty(property: number) {
  return (
    (property >= eProperty.Stat_First && property <= eProperty.Stat_Last) ||
    property === eProperty.Acuity
  );
}

export function isCategoryAllSkillsProperty(property: number) {
  return (
    property === eProperty.AllMagicSkills ||
    property === eProperty.AllMeleeWeaponSkills ||
    property === eProperty.AllDualWieldingSkills ||
    property === eProperty.AllArcherySkills
  );
}

export function isUnsupportedKeepReforgeProperty(property: number) {
  return (
    property === eProperty.Skill_EtherealShriek ||
    property === eProperty.Skill_PhantasmalWail ||
    property === eProperty.Skill_SpectralForce ||
    property === eProperty.Skill_SpectralGuard ||
    property === eProperty.Skill_Cursing ||
    property === eProperty.Skill_Hexing ||
    property === eProperty.Skill_Witchcraft ||
    property === eProperty.Focus_EtherealShriek ||
    property === eProperty.Focus_PhantasmalWail ||
    property === eProperty.Focus_SpectralForce ||
    property === eProperty.Focus_Cursing ||
    property === eProperty.Focus_Hexing ||
    property === eProperty.Focus_Witchcraft
  );
}

/** Properties a reforge may freely pick. All Skills is left out: it can only
 *  stay on an item that already had it (see canReforgeProperty). */
export function isKeepReforgeProperty(property: number) {
  if (isUnsupportedKeepReforgeProperty(property)) return false;

  return (
    isStatProperty(property) ||
    property === eProperty.MaxMana ||
    property === eProperty.MaxHealth ||
    (property >= eProperty.Resist_First && property <= eProperty.Resist_Last) ||
    (property >= eProperty.Skill_First && property <= eProperty.Skill_Last) ||
    isCategoryAllSkillsProperty(property)
  );
}

/** Every property the server accepts on a reforged line. */
export function canReforgeProperty(property: number) {
  return isKeepReforgeProperty(property) || property === eProperty.AllSkills;
}

/** All-skill bonuses that may only be kept, never added or raised. */
export function isCappedToOriginalAllSkillProperty(property: number) {
  return (
    property === eProperty.AllSkills ||
    property === eProperty.AllMagicSkills ||
    property === eProperty.AllMeleeWeaponSkills ||
    property === eProperty.AllArcherySkills
  );
}

export function isReforgeableObjectType(objectType: number) {
  return (
    (objectType >= 1 && objectType <= 28) ||
    objectType === eObjectType.Shield ||
    (objectType >= 32 && objectType <= 38) ||
    objectType === eObjectType.Instrument
  );
}

/** Reforged here (it carries its original) or by a keep forge in game (the
 *  server flags it from the forge's marker). */
export function isReforgedItem(
  item: { reforged?: boolean; reforgeBase?: ReforgeBase } | null | undefined,
) {
  return !!item && (!!item.reforgeBase || !!item.reforged);
}

/** The name a keep forge gives what it reforges. */
export function getReforgedItemName(name: string) {
  const trimmed = name.trim();
  if (!trimmed) return "Reforged Item";
  return /^reforged /i.test(trimmed) ? trimmed : `Reforged ${trimmed}`;
}

export function getReforgeLinesUtility(lines: Iterable<ReforgeBonus>) {
  let total = 0;
  for (const line of lines)
    total += calculateBonusTypeUtility(line.type, line.value);
  return total;
}

// .NET's Math.Round rounds halves to the even neighbour (22.5 -> 22), where
// Math.round would give 23.
function roundHalfToEven(value: number) {
  const floor = Math.floor(value);
  const fraction = value - floor;
  if (fraction !== 0.5) return Math.round(value);
  return floor % 2 === 0 ? floor : floor + 1;
}

export function getReforgeLineCap(property: number, itemLevel?: number) {
  // Like the server, a known level is clamped to 1-50 (so 0 counts as 1);
  // only an unknown level falls back to 50.
  const known = itemLevel != null && Number.isFinite(Number(itemLevel));
  const level = Math.min(
    REFORGE_DEFAULT_ITEM_LEVEL,
    Math.max(
      1,
      known ? Math.trunc(Number(itemLevel)) : REFORGE_DEFAULT_ITEM_LEVEL,
    ),
  );
  if (isStatProperty(property)) {
    return Math.min(75, Math.max(3, roundHalfToEven(level * 1.5)));
  }
  if (property >= eProperty.Resist_First && property <= eProperty.Resist_Last) {
    return Math.min(26, Math.max(1, Math.ceil(level / 2)));
  }
  if (
    (property >= eProperty.Skill_First && property <= eProperty.Skill_Last) ||
    isCategoryAllSkillsProperty(property)
  ) {
    return Math.min(11, Math.max(1, Math.ceil(level / 5)));
  }
  if (property === eProperty.MaxHealth)
    return Math.min(200, Math.max(4, level * 4));
  if (property === eProperty.MaxMana) return Math.min(50, Math.max(1, level));
  return 1;
}

/** Focus lines: worth no utility, so a reforge leaves them on the item as
 *  they are. */
export function isKeptReforgeProperty(property: number) {
  return (
    (property >= eProperty.Focus_Darkness &&
      property <= eProperty.Focus_Arboreal) ||
    (property >= eProperty.Focus_EtherealShriek &&
      property <= eProperty.Focus_Witchcraft) ||
    property === eProperty.AllFocusLevels
  );
}

/** The bonuses a reforge works with — kept lines (see getKeptReforgeLines)
 *  carry over unchanged, and anything else is dropped from the item. */
export function getReforgeLines(bonuses: Iterable<ReforgeBonus>) {
  const lines: ReforgeBonus[] = [];
  for (const bonus of bonuses) {
    if (bonus.value > 0 && canReforgeProperty(bonus.type)) lines.push(bonus);
  }
  return lines;
}

/** The bonuses a reforge carries over to the reforged item unchanged. */
export function getKeptReforgeLines(bonuses: Iterable<ReforgeBonus>) {
  const lines: ReforgeBonus[] = [];
  for (const bonus of bonuses) {
    if (bonus.value > 0 && isKeptReforgeProperty(bonus.type)) lines.push(bonus);
  }
  return lines;
}

export function getReforgeUtilityBudget(base: ReforgeBase) {
  return Math.max(
    base.utility || 0,
    getReforgeLinesUtility(getReforgeLines(base.bonuses)),
  );
}

function getOriginalValue(base: ReforgeBase, property: number) {
  let total = 0;
  for (const line of getReforgeLines(base.bonuses)) {
    if (line.type === property) total += line.value;
  }
  return total;
}

/** Whether `property` may appear on the reforged item at all. */
export function canReforgeLineTo(base: ReforgeBase, property: number) {
  if (!canReforgeProperty(property)) return false;
  return (
    !isCappedToOriginalAllSkillProperty(property) ||
    getOriginalValue(base, property) > 0
  );
}

/** New choices are useful to the player and legal on this original item.
 * Existing foreign bonuses are labelled separately by the editor. */
export function getReforgePropertyOptions(
  realm: number,
  classId: number,
  base: ReforgeBase,
) {
  const skills = getSelectableSkillProps(classId);
  const manaStat = getClassManaStat(classId);
  return getPropertiesForRealm(realm)
    .filter(({ name: property }) => {
      if (!canReforgeLineTo(base, property)) return false;
      if (!skills) return true; // Character information has not arrived yet.
      if (property >= eProperty.Intelligence && property <= eProperty.Charisma)
        return property === manaStat;
      if (property === eProperty.Acuity)
        return manaStat !== null && !ACUITY_EXCLUDED_CLASS_IDS.has(classId);
      if (property === eProperty.MaxMana) return classUsesPower(classId);
      if (property === eProperty.Quickness)
        return classBenefitsFromQuickness(classId);
      if (
        (property >= eProperty.Skill_First &&
          property <= eProperty.Skill_Last) ||
        isCategoryAllSkillsProperty(property) ||
        property === eProperty.AllSkills
      )
        return skills.has(property);
      return true;
    })
    .sort((a, b) => a.value.localeCompare(b.value));
}

/** Match the server's aggregate original-value cap even if a draft has
 * duplicate rows. Utility remains editable through the panel's budget meter. */
export function getReforgeEditorLineCap(
  base: ReforgeBase,
  property: number,
  itemLevel: number | undefined,
  otherLines: Iterable<ReforgeBonus> = [],
) {
  let cap = getReforgeLineCap(property, itemLevel);
  let otherValue = 0;
  for (const line of otherLines) {
    if (line.type === property) otherValue += Math.max(0, line.value);
  }
  if (isCappedToOriginalAllSkillProperty(property))
    cap = Math.min(cap, getOriginalValue(base, property));
  return Math.max(0, cap - otherValue);
}

/** The highest value a line of `property` may take, given the item's level,
 *  its original all-skill values, and the utility the other lines spend. */
export function getReforgeLineMax(
  base: ReforgeBase,
  property: number,
  itemLevel: number | undefined,
  otherLines: Iterable<ReforgeBonus>,
) {
  let max = getReforgeLineCap(property, itemLevel);
  if (isCappedToOriginalAllSkillProperty(property))
    max = Math.min(max, getOriginalValue(base, property));

  const perPoint = calculateBonusTypeUtility(property, 1);
  if (perPoint > 0) {
    const remaining =
      getReforgeUtilityBudget(base) - getReforgeLinesUtility(otherLines);
    max = Math.min(max, Math.floor((remaining + 0.01) / perPoint));
  }
  return Math.max(0, max);
}
