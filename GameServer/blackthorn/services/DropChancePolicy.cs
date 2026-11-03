using System;
using System.Collections.Generic;
using DOL.AI.Brain;
using DOL.Database;
using DOL.Events;
using DOL.Logging;

namespace DOL.GS
{
    /// <summary>
    /// The item side of the <see cref="EStandingBonus.DropChance"/> realm standing bonus: a lift to
    /// the drop rate of the collectables players farm deliberately. The same bonus also raises the
    /// chance a monster drops from its gear set at all, which the set loot generator applies to its
    /// own roll; only the collectables are recognised here, by id rather than by name because the
    /// check runs for every loot template row of every kill:
    ///
    /// <list type="bullet">
    /// <item>the Darkness Falls seal currencies, all seven ids, taken from
    /// <see cref="DarknessFallsSeals"/> so the tier equivalences cannot drift;</item>
    /// <item>the alchemy ingredient drops, the whole <c>alchemyCRAFTING_MATERIAL</c> package;</item>
    /// <item>the remains housing trophies, marked <c>remains_trophies</c> by the migration that
    /// accompanies this, since nothing on their template distinguishes them otherwise.</item>
    /// </list>
    ///
    /// The bonus is a percentage of the chance the item already had, not a flat addition, because
    /// the base chances span the whole range: an ancient alchemy material sits at 3 to 15 while a
    /// diamond seal averages 43 and reaches 100. A flat point would be invisible on one and
    /// enormous on the other. It is capped in absolute terms as well, at
    /// <see cref="MaximumBoostedChance"/> percent, so the bonus lifts the items that are actually
    /// hard to get and leaves the common ones alone: an item already at or above the cap is
    /// untouched, and one below it can be carried up to the cap but no further.
    ///
    /// Only the strongest holder among the players the kill rewards counts, so a group does not
    /// compound several copies of the bonus.
    /// </summary>
    public static class DropChancePolicy
    {
        /// <summary>
        /// Ceiling, in percent, that the bonus may carry a drop chance to. A chance already at or
        /// above this is left exactly as it was rather than being pulled down to it.
        /// </summary>
        public const double MaximumBoostedChance = 40.0;

        public const string AlchemyPackageId = "alchemyCRAFTING_MATERIAL";
        public const string RemainsPackageId = "remains_trophies";

        private static readonly Logger Log = LoggerManager.Create(typeof(DropChancePolicy));
        private static readonly object LoadLock = new();

        // Every id the bonus applies to, and the remains subset on its own. Both are built once at
        // startup and only ever read afterwards, so the loot path never queries or allocates.
        private static volatile HashSet<string> _boostedIds;
        private static volatile HashSet<string> _remainsIds;

        [GameServerStartedEvent]
        public static void OnServerStarted(DOLEvent e, object sender, EventArgs args)
        {
            Initialize();
        }

        public static void Initialize()
        {
            if (_boostedIds != null)
                return;

            lock (LoadLock)
            {
                if (_boostedIds != null)
                    return;

                HashSet<string> remains = new(StringComparer.OrdinalIgnoreCase);
                HashSet<string> boosted = new(StringComparer.OrdinalIgnoreCase);

                IReadOnlyList<string> sealIds = DarknessFallsSeals.AllIds;

                for (int index = 0; index < sealIds.Count; index++)
                    boosted.Add(sealIds[index]);

                int sealCount = boosted.Count;

                foreach (DbItemTemplate item in GameServer.Database.SelectObjects<DbItemTemplate>(
                    DB.Column("PackageID").IsIn(new[] { AlchemyPackageId, RemainsPackageId })))
                {
                    boosted.Add(item.Id_nb);

                    if (string.Equals(item.PackageID, RemainsPackageId, StringComparison.OrdinalIgnoreCase))
                        remains.Add(item.Id_nb);
                }

                _remainsIds = remains;
                _boostedIds = boosted;

                Log.Info($"Drop Chance standing bonus covers {boosted.Count} items ({sealCount} seals, {remains.Count} remains trophies).");
            }
        }

        /// <summary>True for an item the bonus lifts at all. A single set probe; safe to call per loot row.</summary>
        public static bool IsBoostedItem(string idNb)
        {
            HashSet<string> boosted = _boostedIds;
            return boosted != null && idNb != null && boosted.Contains(idNb);
        }

        /// <summary>
        /// True for a remains trophy. Separate from <see cref="IsBoostedItem"/> because remains are
        /// nearly all carried by the set loot generator, which has no per item chance to raise and
        /// so needs its own bonus roll.
        /// </summary>
        public static bool IsRemainsTrophy(string idNb)
        {
            HashSet<string> remains = _remainsIds;
            return remains != null && idNb != null && remains.Contains(idNb);
        }

        /// <summary>
        /// The strongest bonus held by anyone the kill rewards, or
        /// <see cref="RealmStandingBonusMgr.NoBonus"/> when nobody holds it. Answered as
        /// <see cref="RealmStandingBonusMgr.NoBonus"/> before the item set has loaded, so the loot
        /// path is safe to call during startup.
        /// </summary>
        public static double GetHighestMultiplier(GameNPC mob)
        {
            if (_boostedIds == null)
                return RealmStandingBonusMgr.NoBonus;

            return RealmStandingBonusMgr.GetHighestForKill(mob, EStandingBonus.DropChance);
        }

        /// <summary>
        /// The chance an item drops at once the bonus is applied, in percent. The raised chance is
        /// held to <see cref="MaximumBoostedChance"/>, and an item that already sits at or above
        /// that is handed back untouched rather than being dragged down to it.
        /// </summary>
        public static double ApplyToChance(double baseChance, double multiplier)
        {
            if (baseChance <= 0.0 || multiplier <= RealmStandingBonusMgr.NoBonus || baseChance >= MaximumBoostedChance)
                return baseChance;

            double boosted = baseChance * multiplier;
            return boosted > MaximumBoostedChance ? MaximumBoostedChance : boosted;
        }

        /// <summary>
        /// The probability, as a fraction, of the extra roll a remains trophy gets from the set loot
        /// generator. That generator throws the per row chance away and instead gates the whole set
        /// on one roll, then picks <paramref name="dropCount"/> items out of
        /// <paramref name="eligibleItemCount"/>, so a trophy's real chance is the product of the two
        /// and the bonus is the share of that the multiplier adds. Sets run large, the biggest
        /// carrying sixty items, so this stays genuinely small, which is the point.
        /// </summary>
        public static double GetSetBonusRollChance(double setGateChancePercent, int dropCount, int eligibleItemCount, double multiplier)
        {
            if (setGateChancePercent <= 0.0 || dropCount <= 0 || eligibleItemCount <= 0 || multiplier <= RealmStandingBonusMgr.NoBonus)
                return 0.0;

            double gate = setGateChancePercent > 100.0 ? 1.0 : setGateChancePercent / 100.0;
            double share = dropCount >= eligibleItemCount ? 1.0 : dropCount / (double) eligibleItemCount;

            return gate * share * (multiplier - RealmStandingBonusMgr.NoBonus);
        }
    }
}
