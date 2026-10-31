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
        /// tank and a healer (a second healer from six), the rest damage; solos and duos are any mix
        /// of classes that can fight alone, so no pure healers.
        /// </summary>
        public static List<eCharacterClass> Compose(int size, IReadOnlyList<eCharacterClass> classes, Func<eCharacterClass, BotRole> roleOf, Func<int, int> random)
        {
            List<eCharacterClass> Of(params BotRole[] roles) => classes.Where(c => roles.Contains(roleOf(c))).ToList();
            eCharacterClass Pick(List<eCharacterClass> from) => from[random(from.Count)];

            List<eCharacterClass> tanks = Of(BotRole.Tank);
            List<eCharacterClass> healers = Of(BotRole.Healer);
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
            while (party.Count < size)
                party.Add(Pick(damage.Count > 0 ? damage : fighters));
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
