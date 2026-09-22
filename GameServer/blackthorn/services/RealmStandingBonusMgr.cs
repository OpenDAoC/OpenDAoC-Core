using System;
using System.Collections.Generic;

namespace DOL.GS
{
    /// <summary>
    /// The resolved bonuses for one realm. Both arrays are built together and published as one
    /// object, so a reader never sees a magnitude from one rebuild beside a tier from another.
    /// </summary>
    public sealed class StandingBonusTable
    {
        internal StandingBonusTable(double[] values, int[] tiers)
        {
            Values = values;
            Tiers = tiers;
        }

        /// <summary>Magnitude per bonus. 0.0 means not held; 1.0 means held with no magnitude.</summary>
        public double[] Values { get; }

        /// <summary>Step unlock reached per bonus, 0 when the bonus has no tiers or is not held.</summary>
        public int[] Tiers { get; }

        public static StandingBonusTable Empty { get; } = new(
            new double[(int)EStandingBonus.Count],
            new int[(int)EStandingBonus.Count]);
    }

    /// <summary>
    /// The one place the rest of the codebase asks whether a player has a realm standing bonus.
    /// A call site reads as a single legible line wherever a reward or a rule is being decided:
    /// <code>
    /// if (RealmStandingBonusMgr.IsEligibleFor(player: this, bonus: EStandingBonus.CraftingSpeed, value: out double standingBonus))
    ///     duration = (int) (duration / standingBonus);
    /// </code>
    /// Bonuses that unlock in steps rather than scaling are read with <see cref="GetBonusTier(GamePlayer, EStandingBonus)"/>.
    /// Resolution is a field read plus an array index. It never touches the database.
    /// </summary>
    public static class RealmStandingBonusMgr
    {
        /// <summary>Returned when a bonus does not apply, so a caller may multiply unconditionally.</summary>
        public const double NoBonus = 1.0;

        /// <summary>
        /// Whether the player currently has the given bonus, and at what magnitude. A switch style
        /// bonus reports 1.0; a scaling bonus reports its value at the player's current rank, so
        /// 1.15 is 15% more.
        /// </summary>
        public static bool IsEligibleFor(GamePlayer player, EStandingBonus bonus, out double value)
        {
            value = NoBonus;

            if (!IsResolvable(bonus))
                return false;

            return TryReadValue(GetTable(player, (int)(player?.Realm ?? eRealm.None)), bonus, out value);
        }

        /// <summary>
        /// Account scoped variant for code that runs without a player in world, such as the forum
        /// single sign on route or the character select screen.
        /// </summary>
        public static bool IsEligibleFor(string accountName, eRealm realm, EStandingBonus bonus, out double value)
        {
            value = NoBonus;

            if (!IsResolvable(bonus))
                return false;

            return TryReadValue(GetTable(accountName, (int)realm), bonus, out value);
        }

        /// <summary>
        /// How far a step unlock has opened for this player: 0 when the bonus is not held, otherwise
        /// the tier reached. A caller asks for the step it cares about:
        /// <code>
        /// if (RealmStandingBonusMgr.GetBonusTier(player, EStandingBonus.BossActivityTracker) >= 2)
        ///     includeSecondZone = true;
        /// </code>
        /// </summary>
        public static int GetBonusTier(GamePlayer player, EStandingBonus bonus)
        {
            if (!IsResolvable(bonus))
                return 0;

            return ReadTier(GetTable(player, (int)(player?.Realm ?? eRealm.None)), bonus);
        }

        /// <summary>Account scoped variant of <see cref="GetBonusTier(GamePlayer, EStandingBonus)"/>.</summary>
        public static int GetBonusTier(string accountName, eRealm realm, EStandingBonus bonus)
        {
            if (!IsResolvable(bonus))
                return 0;

            return ReadTier(GetTable(accountName, (int)realm), bonus);
        }

        /// <summary>
        /// Finds a realm in which the account holds the given bonus. Bonuses are per realm, so this
        /// serves code that cares that a player has one somewhere rather than in a specific realm.
        /// </summary>
        public static bool TryGetBonusRealm(string accountName, EStandingBonus bonus, out eRealm realm, out double value)
        {
            realm = eRealm.None;
            value = NoBonus;

            if (!IsResolvable(bonus))
                return false;

            RealmStandingState state = RealmStandingService.GetState(accountName);

            if (state == null)
                return false;

            for (int candidate = 1; candidate < RealmStandingState.RealmSlots; candidate++)
            {
                if (!TryReadValue(state.GetBonusTable(candidate), bonus, out value))
                    continue;

                realm = (eRealm)candidate;
                return true;
            }

            value = NoBonus;
            return false;
        }

        /// <summary>
        /// The strongest value of a bonus held by anyone a kill rewards, or <see cref="NoBonus"/>
        /// when nobody holds it. Reward participants are the damage contributors still active and
        /// in experience range, which is the set the kill pays experience and loot rights to, so a
        /// group or battlegroup member who was absent or idle cannot lend their bonus to it.
        ///
        /// This is how a kill reward bonus answers "only the strongest applies": several holders in
        /// one group never compound.
        /// </summary>
        public static double GetHighestForKill(GameNPC mob, EStandingBonus bonus)
        {
            if (mob == null || !IsResolvable(bonus))
                return NoBonus;

            double highest = NoBonus;

            lock (mob.XpGainersLock)
            {
                foreach (GameObject gainer in mob.XPGainers.Keys)
                {
                    GamePlayer player = ResolveRewardedPlayer(gainer);

                    if (player == null
                        || player.ObjectState is not GameObject.eObjectState.Active
                        || !player.IsWithinRadius(mob, WorldMgr.MAX_EXPFORKILL_DISTANCE))
                    {
                        continue;
                    }

                    if (IsEligibleFor(player: player, bonus: bonus, value: out double held) && held > highest)
                        highest = held;
                }
            }

            return highest;
        }

        /// <summary>A pet earns for its owner, so the owner's bonus is the one the kill sees.</summary>
        private static GamePlayer ResolveRewardedPlayer(GameObject gainer)
        {
            if (gainer is GamePlayer player)
                return player;

            return gainer is GameNPC npc && npc.Brain is AI.Brain.IControlledBrain controlled ? controlled.GetPlayerOwner() : null;
        }

        private static bool IsResolvable(EStandingBonus bonus)
        {
            return bonus != EStandingBonus.None
                && bonus != EStandingBonus.Count
                && RealmStandingService.IsEnabled;
        }

        private static StandingBonusTable GetTable(GamePlayer player, int realm)
        {
            return player is BTPlayer btPlayer ? btPlayer.RealmStanding?.GetBonusTable(realm) : null;
        }

        private static StandingBonusTable GetTable(string accountName, int realm)
        {
            return RealmStandingService.GetState(accountName)?.GetBonusTable(realm);
        }

        private static bool TryReadValue(StandingBonusTable table, EStandingBonus bonus, out double value)
        {
            value = NoBonus;

            if (table == null)
                return false;

            double stored = table.Values[(int)bonus];

            // Zero is the "not held" sentinel; it is never a legitimate multiplier.
            if (stored == 0.0)
                return false;

            value = stored;
            return true;
        }

        private static int ReadTier(StandingBonusTable table, EStandingBonus bonus)
        {
            return table == null ? 0 : table.Tiers[(int)bonus];
        }

        /// <summary>
        /// Builds the bonus lookup for one realm. Automatic bonuses accumulate across every rank up

        /// <summary>
        /// Builds the bonus lookup for one realm from the catalog. Automatic bonuses accumulate
        /// across every rank up to the current one, and the player's stored choice for each rank is
        /// layered on top.
        /// </summary>
        /// <param name="rank">The realm's current rank.</param>
        /// <param name="choiceByRank">Chosen bonus indexed by rank; index 0 is unused.</param>
        public static StandingBonusTable BuildBonusTable(int rank, IReadOnlyList<EStandingBonus> choiceByRank)
        {
            int highestRank = Math.Min(rank, RealmStandingCatalog.MaxRank);
            List<(StandingBonusGrant Grant, int GrantRank)> grants = new();

            for (int grantRank = 1; grantRank <= highestRank; grantRank++)
            {
                IReadOnlyList<StandingBonusGrant> automatic = RealmStandingCatalog.GetAutomatic(grantRank);

                for (int index = 0; index < automatic.Count; index++)
                    grants.Add((automatic[index], grantRank));

                if (choiceByRank == null || grantRank >= choiceByRank.Count)
                    continue;

                EStandingBonus chosen = choiceByRank[grantRank];

                if (chosen != EStandingBonus.None && RealmStandingCatalog.TryGetChoice(grantRank, chosen, out StandingBonusGrant grant))
                    grants.Add((grant, grantRank));
            }

            return BuildBonusTable(grants, highestRank);
        }

        /// <summary>
        /// Resolves a set of grants into the lookup a player reads. Each grant is first resolved to
        /// what it is worth at <paramref name="currentRank"/>, so a scaling bonus taken early has
        /// already grown by the time it is read.
        ///
        /// Two grants of the same bonus add: multiplier percentages sum, so 13% and 10% make 23%,
        /// and amounts sum literally. Tiers take the highest.
        /// </summary>
        public static StandingBonusTable BuildBonusTable(IReadOnlyList<(StandingBonusGrant Grant, int GrantRank)> grants, int currentRank)
        {
            int bonusCount = (int)EStandingBonus.Count;
            double[] accumulated = new double[bonusCount];
            bool[] held = new bool[bonusCount];
            bool[] isAmount = new bool[bonusCount];
            int[] tiers = new int[bonusCount];

            for (int index = 0; grants != null && index < grants.Count; index++)
                ApplyGrant(grants[index].Grant, grants[index].GrantRank, currentRank, accumulated, held, isAmount, tiers);

            double[] values = new double[bonusCount];

            for (int index = 0; index < bonusCount; index++)
            {
                if (!held[index])
                    continue;

                // An amount is published literally; a multiplier is published as 1.0 plus its share.
                values[index] = isAmount[index] ? accumulated[index] : 1.0 + accumulated[index];
            }

            return new StandingBonusTable(values, tiers);
        }

        private static void ApplyGrant(StandingBonusGrant grant, int grantRank, int currentRank, double[] accumulated, bool[] held, bool[] isAmount, int[] tiers)
        {
            if (grant.Bonus == EStandingBonus.None || grant.Bonus == EStandingBonus.Count)
                return;

            int index = (int)grant.Bonus;
            held[index] = true;

            if (grant.IsTiered)
            {
                int tier = grant.GetTierAtRank(currentRank);

                if (tier > tiers[index])
                    tiers[index] = tier;

                return;
            }

            double value = grant.GetValueAtRank(grantRank, currentRank);

            if (grant.IsAmount)
            {
                isAmount[index] = true;
                accumulated[index] += value;
                return;
            }

            // Percentages add, so the grant contributes only its share above no-change.
            accumulated[index] += value - 1.0;
        }
    }
}
