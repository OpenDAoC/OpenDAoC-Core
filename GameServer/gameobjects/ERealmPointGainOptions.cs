using System;

namespace DOL.GS
{
    /// <summary>
    /// How a realm point award is to be treated on its way in, for the cases the
    /// <c>modify</c> flag does not cover. That flag only decides the server rate, the zone bonus
    /// and the realm point property; the relic bonus and the rested bonus are applied to every
    /// award regardless, which is what these options exist to change.
    /// </summary>
    [Flags]
    public enum ERealmPointGainOptions
    {
        /// <summary>An ordinary award.</summary>
        None = 0,

        /// <summary>
        /// Realm Point Sharing may divert part of this award to another of the player's characters.
        /// Only an enemy player kill sets it, so nothing else is ever shared.
        /// </summary>
        ShareEligible = 1,

        /// <summary>
        /// Pay exactly what was asked for: no relic bonus, and no rested bonus, which also means the
        /// player's rested buffer is not drained. For points that were already paid their bonuses
        /// somewhere else and are only being handed over here.
        /// </summary>
        Flat = 2
    }
}
