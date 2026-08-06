import { eInventorySlot, eObjectType } from "../../util";
import classWeaponSlots from "../../data/class_weapon_slots.json";

/**
 * What each class may wield, per hand, straight from the server's loot
 * generator table (`class_weapon_slots.json`). Keyed by the numeric ids, which
 * match our enums exactly — only two names differ (the server's `Fired` is our
 * `Bow`, its `RecurveBow` our `RecurvedBow`).
 *
 * A class the table doesn't cover, or one that falls through to the server's
 * default branch, maps to nothing: callers treat that as "no data" and leave
 * their lists unfiltered rather than showing an empty one.
 *
 * Kept apart from craftData so windows that only need to know which hands a
 * class fills don't pull in the multi-megabyte crafting recipe tables.
 */
export const CLASS_WEAPONS_BY_SLOT = new Map<
  number,
  Map<number, Set<number>>
>();
const CLASS_SHIELD_SIZES = new Map<number, Set<number>>();
for (const entry of Object.values(
  (classWeaponSlots as any).classes ?? {},
) as any[]) {
  if (entry.usesDefault || entry.id == null) continue;
  const bySlot = new Map<number, Set<number>>();
  const addType = (slotId: number, objectTypeId: number) => {
    const types = bySlot.get(slotId) ?? new Set<number>();
    types.add(objectTypeId);
    bySlot.set(slotId, types);
  };
  for (const weapon of entry.weapons ?? []) {
    if (weapon.slotId == null || weapon.objectTypeId == null) continue;
    addType(weapon.slotId, weapon.objectTypeId);
  }
  // The weapons list is what the loot generator rolls, which leaves a shield
  // off several classes that may still equip one — the shield block is the
  // entitlement, and ordering follows entitlement.
  if (entry.shield?.canUse && entry.shield.usableSizes?.length > 0) {
    CLASS_SHIELD_SIZES.set(entry.id, new Set<number>(entry.shield.usableSizes));
    addType(eInventorySlot.LeftHandWeapon, eObjectType.Shield);
  }
  // Instruments carry item_type 12 and the table only lists them as ranged, but
  // a Bard or Minstrel equips one in either the two-handed or the ranged hand,
  // so the class that gets one gets both hands for it.
  if (
    bySlot.get(eInventorySlot.DistanceWeapon)?.has(eObjectType.Instrument) ||
    bySlot.get(eInventorySlot.TwoHandWeapon)?.has(eObjectType.Instrument)
  ) {
    addType(eInventorySlot.DistanceWeapon, eObjectType.Instrument);
    addType(eInventorySlot.TwoHandWeapon, eObjectType.Instrument);
  }
  if (bySlot.size > 0) CLASS_WEAPONS_BY_SLOT.set(entry.id, bySlot);
}

/** The shield sizes a class may equip, or null when it may not equip one. */
export const getClassShieldSizes = (classId: number): Set<number> | null =>
  CLASS_SHIELD_SIZES.get(classId) ?? null;

/** The weapon slots a class equips at all, or null when the table has no entry. */
export const getClassWeaponSlots = (
  classId: number,
): Set<eInventorySlot> | null => {
  const bySlot = CLASS_WEAPONS_BY_SLOT.get(classId);
  return bySlot ? new Set(bySlot.keys()) : null;
};

/** The weapon object types a class can put in one slot, or null when unknown. */
export const getClassWeaponObjectTypes = (
  classId: number,
  slot: eInventorySlot,
): Set<number> | null => CLASS_WEAPONS_BY_SLOT.get(classId)?.get(slot) ?? null;
