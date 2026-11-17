using System;
using System.Collections.Generic;
using DOL.Database;

namespace DOL.GS
{
    /// <summary>
    /// Startup snapshot of the strongest item effects usable by a real level 35 player in Thidranki.
    /// Charges and procs have separate limits: a strong charge must not raise the proc ceiling.
    /// </summary>
    internal sealed class BolsterItemSpellCaps
    {
        internal const int PlayerLevel = 35;
        internal readonly record struct Amounts(double Damage, double Value);
        private readonly Dictionary<(eSpellType Type, bool IsCharge), Amounts> _amounts = new();

        internal BolsterItemSpellCaps() { }

        internal BolsterItemSpellCaps(IReadOnlyList<DbItemTemplate> items, IReadOnlyList<Spell> spells)
        {
            Dictionary<int, Spell> spellsById = new(spells.Count);
            for (int i = 0; i < spells.Count; i++)
            {
                Spell spell = spells[i];
                if (spell != null)
                    spellsById[spell.ID] = spell;
            }

            for (int i = 0; i < items.Count; i++)
            {
                DbItemTemplate item = items[i];
                if (item == null || GameInventoryItem.IsPotion(item))
                    continue;

                bool tincture = item.Object_Type == (int)eObjectType.AlchemyTincture;
                // Tinctures need a usable destination at their tier/level requirement. Do not let
                // unclassified Level=0/LevelRequirement=0 legacy records inflate the ceiling.
                int level = tincture ? Math.Max(item.Level, item.LevelRequirement) : item.Level;
                if (level <= 0 || level >= PlayerLevel + 10 ||
                    ItemConLevelGrid.GetConColor(ItemConLevelGrid.GetConLevel(PlayerLevel, level)) >= ConColor.Purple)
                    continue;

                if (tincture || GlobalConstants.IsWeapon(item.Object_Type) || GlobalConstants.IsArmor(item.Object_Type))
                {
                    AddSpell(item.ProcSpellID, false, spellsById);
                    AddSpell(item.ProcSpellID1, false, spellsById);
                }

                AddSpell(item.SpellID, true, spellsById);
                AddSpell(item.SpellID1, true, spellsById);
            }
        }

        internal Amounts GetAmounts(eSpellType type, bool isCharge)
        {
            _amounts.TryGetValue((type, isCharge), out Amounts amounts);
            return amounts;
        }

        private void AddSpell(int spellId, bool isCharge, Dictionary<int, Spell> spellsById, int depth = 0)
        {
            if (spellId <= 0 || depth >= 8 || !spellsById.TryGetValue(spellId, out Spell spell))
                return;

            var key = (spell.SpellType, isCharge);
            _amounts.TryGetValue(key, out Amounts previous);
            _amounts[key] = new(Math.Max(previous.Damage, spell.Damage), Math.Max(previous.Value, spell.Value));

            // Compound item charges can cast a child effect. Bound traversal also handles cyclic data.
            AddSpell(spell.SubSpellID, isCharge, spellsById, depth + 1);
        }
    }
}
