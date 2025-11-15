using System;

namespace DOL.GS
{
    /// <summary>
    /// Activity types for LFG postings
    /// </summary>
    public enum eLFGActivityType
    {
        /// <summary>
        /// Any activity type (available only for Solo postings)
        /// </summary>
        Any = 0,

        /// <summary>
        /// Realm vs Realm combat
        /// </summary>
        RvR = 1,

        /// <summary>
        /// PvE leveling and experience grinding
        /// </summary>
        PvELeveling = 2,

        /// <summary>
        /// Dragon raid encounters (Golestandt, Cuuldurach, Gjalpinulva)
        /// </summary>
        DragonRaid = 3,

        /// <summary>
        /// Darkness Falls dungeon runs
        /// </summary>
        DarknessFalls = 4,

        /// <summary>
        /// Thidranki battleground (levels 10-35)
        /// </summary>
        Thidranki = 5,

        /// <summary>
        /// Keep siege activities
        /// </summary>
        KeepSiege = 6,

        /// <summary>
        /// Relic raid activities
        /// </summary>
        RelicRaid = 7,

        /// <summary>
        /// Questing activities
        /// </summary>
        Questing = 8,

        /// <summary>
        /// Other activities not covered by specific types
        /// </summary>
        Other = 9
    }

    /// <summary>
    /// Group size options for LFG postings
    /// </summary>
    public enum eLFGGroupSize
    {
        /// <summary>
        /// Solo player looking to join a group (max 1 member)
        /// </summary>
        Solo = 1,

        /// <summary>
        /// Small group (max 4 members)
        /// </summary>
        Small = 4,

        /// <summary>
        /// Medium group (max 6 members)
        /// </summary>
        Medium = 6,

        /// <summary>
        /// Full group (max 8 members)
        /// </summary>
        Full = 8
    }

    /// <summary>
    /// Class roles for LFG postings
    /// </summary>
    public enum eLFGClassRole
    {
        /// <summary>
        /// Any class role welcome
        /// </summary>
        Any = 0,

        /// <summary>
        /// Support and healing classes
        /// </summary>
        Support = 1,

        /// <summary>
        /// Tank classes
        /// </summary>
        Tank = 2,

        /// <summary>
        /// Damage dealer classes
        /// </summary>
        DPS = 3,

        /// <summary>
        /// Speed classes (bards, skalds, minstrels)
        /// </summary>
        Speed = 4,

        /// <summary>
        /// Stealth classes (assassins, hunters, scouts, etc.)
        /// </summary>
        Stealth = 5
    }
}