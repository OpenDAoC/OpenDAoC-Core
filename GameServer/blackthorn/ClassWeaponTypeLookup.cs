using System.Collections.Generic;

namespace DOL.GS
{
    /// <summary>
    /// Membership in the static loot-generator weapon lists. Equipment checks still apply
    /// their own rules, including main-hand Left Axe proficiency and shield size.
    /// </summary>
    internal static class ClassWeaponTypeLookup
    {
        // Both enums are byte-backed. Four words cover every possible object type without
        // exposing shared mutable lists or imposing a 64-type limit on future loot entries.
        private const int EnumValues = byte.MaxValue + 1;
        private const int WordsPerClass = EnumValues / 64;
        private static readonly ulong[] _masks = Build();

        internal static bool Contains(eRealm realm, eCharacterClass characterClass, eObjectType weaponType)
        {
            int realmIndex = (int)realm - 1;
            if ((uint)realmIndex >= 3)
                return false;

            int value = (int)weaponType;
            int offset = (realmIndex * EnumValues + (int)characterClass) * WordsPerClass;
            return (_masks[offset + value / 64] & (1UL << (value % 64))) != 0;
        }

        private static ulong[] Build()
        {
            ulong[] masks = new ulong[3 * EnumValues * WordsPerClass];
            for (int realm = 1; realm <= 3; realm++)
            {
                for (int classValue = 0; classValue < EnumValues; classValue++)
                {
                    eCharacterClass characterClass = (eCharacterClass)classValue;
                    List<eObjectType> types = realm switch
                    {
                        1 => GeneratedUniqueItem.GetAlbionWeaponTypes(characterClass),
                        2 => GeneratedUniqueItem.GetMidgardWeaponTypes(characterClass),
                        _ => GeneratedUniqueItem.GetHiberniaWeaponTypes(characterClass)
                    };
                    int offset = ((realm - 1) * EnumValues + classValue) * WordsPerClass;
                    for (int i = 0; i < types.Count; i++)
                    {
                        int value = (int)types[i];
                        masks[offset + value / 64] |= 1UL << (value % 64);
                    }
                }
            }
            return masks;
        }
    }
}
