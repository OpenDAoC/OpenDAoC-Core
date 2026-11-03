using System;
using System.Collections.Generic;

namespace DOL.GS
{
    /// <summary>One bonus option, as shown by /standing and by the launcher window.</summary>
    public sealed class RealmStandingBonusDto
    {
        public int bonusId { get; set; }
        public string bonus { get; set; }
        public string name { get; set; }

        /// <summary>Magnitude at the rank that grants it, before any per rank scaling.</summary>
        public double value { get; set; }

        /// <summary>Added to the magnitude for each rank held above the granting rank; 0 does not scale.</summary>
        public double perRankStep { get; set; }

        /// <summary>Ceiling for a scaling magnitude, or 0 when uncapped.</summary>
        public double maxValue { get; set; }

        /// <summary>Ranks at which each step unlock opens, or null for a bonus with no tiers.</summary>
        public int[] tierRanks { get; set; }

        public bool isSwitch { get; set; }
        public bool isScaling { get; set; }
        public bool isTiered { get; set; }

        /// <summary>What the grant is worth to this player right now, once scaling is applied.</summary>
        public double currentValue { get; set; }

        /// <summary>The step unlock this player has reached, 0 when not held or not tiered.</summary>
        public int currentTier { get; set; }

        /// <summary>Compact label for a chip or a list, e.g. "Bounty Point Gain +6%".</summary>
        public string shortLabel { get; set; }

        /// <summary>A full sentence in the unit the bonus is actually counted in.</summary>
        public string description { get; set; }

        /// <summary>False for a bonus that is declared but does nothing yet.</summary>
        public bool implemented { get; set; }
    }

    /// <summary>A rank with the bonuses it grants and the choice the player made there.</summary>
    public sealed class RealmStandingRankDto
    {
        public int rank { get; set; }
        public string name { get; set; }

        /// <summary>Null on a player facing build, which never shows a point total.</summary>
        public int? cumulativePoints { get; set; }
        public bool earned { get; set; }
        public int chosenBonusId { get; set; }
        public string chosenBonus { get; set; }

        /// <summary>Coin a change of this rank's choice costs, so the launcher can price the button.</summary>
        public long changeCost { get; set; }

        /// <summary>A change already bought here and not yet spent. A second one cannot be bought.</summary>
        public bool changeCredit { get; set; }

        /// <summary>Whether buying a change here is possible right now, ignoring what the player can afford.</summary>
        public bool canBuyChange { get; set; }
        public List<RealmStandingBonusDto> automatic { get; set; } = new();
        public List<RealmStandingBonusDto> choices { get; set; } = new();
    }

    /// <summary>Standing in one realm.</summary>
    public sealed class RealmStandingRealmDto
    {
        public int realm { get; set; }
        public string realmName { get; set; }
        public int rank { get; set; }
        public string rankName { get; set; }

        /// <summary>Null on a player facing build; <see cref="progressPercent"/> carries it instead.</summary>
        public int? standingPoints { get; set; }
        public int maxReachableRank { get; set; }
        public int nextRank { get; set; }
        public int? nextRankPoints { get; set; }
        public int? pointsToNextRank { get; set; }

        /// <summary>How far into the current rank's window the score sits, 0-100.</summary>
        public int progressPercent { get; set; }

        /// <summary>Times the account did something that earns standing here today, capped attempts included.</summary>
        public int todayActions { get; set; }
        public bool pendingDecision { get; set; }
        public bool isSworn { get; set; }

        /// <summary>Standing points this realm may bank in a day, as its relics set it right now.</summary>
        public int dailyCap { get; set; }

        /// <summary>What the realm's relics make its standing bonuses worth right now, where 1.0 is unchanged.</summary>
        public double relicFactor { get; set; } = 1.0;

        public List<RealmStandingRankDto> ranks { get; set; } = new();
    }

    /// <summary>Everything a player or the launcher needs to render realm standing.</summary>
    public sealed class RealmStandingStatusDto
    {
        public bool enabled { get; set; }
        public string accountName { get; set; }
        public int characterRealm { get; set; }
        public int swornRealm { get; set; }
        public string swornRealmName { get; set; }
        public DateTime? swornAt { get; set; }
        public DateTime? canSwearAgainAt { get; set; }

        /// <summary>Which standing the account holds, as <see cref="EStandingMode"/>.</summary>
        public int mode { get; set; }
        public string modeName { get; set; }

        /// <summary>When the standing settles, gating both the next mode change and the next oath.</summary>
        public DateTime? canChangeModeAt { get; set; }

        /// <summary>Whether this standing picks its own rank bonuses, or only takes the automatic ones.</summary>
        public bool canChooseBonuses { get; set; }

        /// <summary>
        /// How long this account waits, after going into RvR in one realm, before it may go into
        /// RvR in another.
        /// </summary>
        public int rvrTimerMinutes { get; set; }

        /// <summary>The same wait under each standing, so a window can price a change either way.</summary>
        public int neutralRvrTimerMinutes { get; set; }
        public int flexibleRvrTimerMinutes { get; set; }

        /// <summary>Days a standing change locks the standing for.</summary>
        public int modeCooldownDays { get; set; }
        /// <summary>Null on a player facing build; the overflow band below carries it instead.</summary>
        public int? overflowPoints { get; set; }
        public int overflowRealm { get; set; }

        /// <summary>Which band the overflow total falls in, as <see cref="EStandingOverflowTier"/>.</summary>
        public int overflowTier { get; set; }
        public string overflowLabel { get; set; }
        public string overflowDescription { get; set; }
        public int? pendingPoints { get; set; }
        public int earnDayStreak { get; set; }
        public int qualifyDays { get; set; }

        /// <summary>
        /// The daily cap of the realm the character is playing, as its relics set it right now, or
        /// the server's base cap when there is no character. Each realm carries its own as well.
        /// </summary>
        public int dailyCap { get; set; }
        public int? todayPoints { get; set; }
        public int unswornMaxRank { get; set; }
        public int maxRank { get; set; }
        public List<RealmStandingRealmDto> realms { get; set; } = new();
    }
}
