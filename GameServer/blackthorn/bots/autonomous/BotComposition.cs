using System;
using System.Collections.Generic;
using System.Linq;

namespace DOL.GS.Bots
{
    /// <summary>Picks classes for an autonomous party the way players would build one. Pure.</summary>
    public static class BotComposition
    {
        /// <summary>
        /// Classes for a party of <paramref name="size"/>, leader first. Groups of three or more get a
        /// tank and a healer (a second healer from six), the rest damage, mostly casters: at least half
        /// the damage slots, and casters are twice as likely as melee or archers for the others. Solos
        /// and duos are any mix of classes that can fight alone, so no pure healers.
        /// </summary>
        public static List<eCharacterClass> Compose(int size, IReadOnlyList<eCharacterClass> classes, Func<eCharacterClass, BotRole> roleOf, Func<int, int> random)
        {
            List<eCharacterClass> Of(params BotRole[] roles) => classes.Where(c => roles.Contains(roleOf(c))).ToList();
            eCharacterClass Pick(List<eCharacterClass> from) => from[random(from.Count)];

            List<eCharacterClass> tanks = Of(BotRole.Tank);
            List<eCharacterClass> healers = Of(BotRole.Healer);
            List<eCharacterClass> casters = Of(BotRole.Caster);
            List<eCharacterClass> melee = Of(BotRole.Melee);
            List<eCharacterClass> archers = Of(BotRole.Archer);
            List<eCharacterClass> damage = Of(BotRole.Melee, BotRole.Caster, BotRole.Archer);
            List<eCharacterClass> fighters = Of(BotRole.Tank, BotRole.Melee, BotRole.Caster, BotRole.Archer);

            List<eCharacterClass> party = new();
            if (size < 3)
            {
                for (int i = 0; i < size; i++)
                    party.Add(Pick(fighters.Count > 0 ? fighters : classes.ToList()));
                return party;
            }

            party.Add(Pick(tanks.Count > 0 ? tanks : fighters));
            if (healers.Count > 0)
                party.Add(Pick(healers));
            if (size >= 6 && healers.Count > 0)
                party.Add(Pick(healers));
            int damageSlots = size - party.Count;
            int sureCasters = casters.Count > 0 ? (damageSlots + 1) / 2 : 0;
            for (int i = 0; i < sureCasters; i++)
                party.Add(Pick(casters));
            while (party.Count < size)
            {
                // Weighted by role, not by class, so the many melee classes don't crowd casters out.
                List<eCharacterClass> from = random(4) switch
                {
                    0 or 1 => casters,
                    2 => melee,
                    _ => archers
                };
                party.Add(Pick(from.Count > 0 ? from : damage.Count > 0 ? damage : fighters));
            }
            return party;
        }

        /// <summary>Classes that fight through pets bots can't use yet.</summary>
        public static bool NeedsUnsupportedPets(eCharacterClass characterClass) =>
            characterClass is eCharacterClass.Necromancer or eCharacterClass.Animist;

        public static BotPartyKind KindFor(int size) => size switch
        {
            1 => BotPartyKind.Solo,
            2 => BotPartyKind.Duo,
            _ => BotPartyKind.Group
        };
    }
}
