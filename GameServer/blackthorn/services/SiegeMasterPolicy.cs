using System;

namespace DOL.GS
{
    /// <summary>
    /// The <see cref="EStandingBonus.SiegeMaster"/> realm standing bonus: a siege ram swings faster
    /// and a keep structure is repaired faster, and every repair pays contribution points on top of
    /// what the repair already earned.
    ///
    /// An oath is what makes it grow. Unsworn it stays at the figure the catalog grants at rank 1,
    /// however far up the ladder the holder is; sworn it climbs with every rank above the one that
    /// granted it, reaching half again as fast at the top, and a repair pays double contribution.
    /// </summary>
    public static class SiegeMasterPolicy
    {
        /// <summary>Contribution points a repair pays a holder, and double that for a sworn one.</summary>
        public const int RepairContributionPoints = 1;

        /// <summary>
        /// The share taken off a ram swing or a repair, where 0.15 is 15% quicker and 0 is no
        /// change. Sworn, this is whatever the bonus is worth at the holder's rank; unsworn it is
        /// held at the rank 1 figure.
        /// </summary>
        public static double GetSpeedBonus(GamePlayer player)
        {
            if (!RealmStandingBonusMgr.IsEligibleFor(player: player, bonus: EStandingBonus.SiegeMaster, value: out double held))
                return 0.0;

            if (RealmStandingBonusMgr.IsSwornToCurrentRealm(player))
                return held - RealmStandingBonusMgr.NoBonus;

            return GetUnswornSpeedBonus(relicFactor: RelicMgr.GetStandingFactor(player.Realm));
        }

        /// <summary>
        /// The delay after the bonus, in whatever unit it was given in. A delay never falls below a
        /// single unit, so a rounding cannot turn an action instant.
        /// </summary>
        public static int ApplyToDelay(GamePlayer player, int delay)
        {
            if (delay <= 0)
                return delay;

            double bonus = GetSpeedBonus(player);

            if (bonus <= 0.0)
                return delay;

            return Math.Max(1, (int) Math.Round(delay * (1.0 - bonus), MidpointRounding.AwayFromZero));
        }

        /// <summary>
        /// Contribution points a repair pays this player on top of what the repair already earned:
        /// one for a holder, two for a sworn one, and nothing for anyone else.
        /// </summary>
        public static int GetRepairContribution(GamePlayer player)
        {
            if (!RealmStandingBonusMgr.IsEligibleFor(player: player, bonus: EStandingBonus.SiegeMaster, value: out _))
                return 0;

            return RealmStandingBonusMgr.IsSwornToCurrentRealm(player)
                ? RepairContributionPoints * 2
                : RepairContributionPoints;
        }

        /// <summary>
        /// What the bonus is worth without an oath, read from the rank that grants it so the figure
        /// lives in the catalog beside every other number rather than being written twice, and
        /// scaled by the realm's relics like the sworn figure is.
        /// </summary>
        public static double GetUnswornSpeedBonus(double relicFactor)
        {
            return RealmStandingCatalog.TryGetChoice(SiegeMasterRank, EStandingBonus.SiegeMaster, out StandingBonusGrant grant)
                ? RelicBonusPolicy.ScaleMultiplier(value: grant.BaseValue, factor: relicFactor) - RealmStandingBonusMgr.NoBonus
                : 0.0;
        }

        private const int SiegeMasterRank = 1;
    }
}
