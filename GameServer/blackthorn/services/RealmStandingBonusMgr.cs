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
        internal StandingBonusTable(double[] values, bool[] isAmount, int[] tiers)
        {
            Values = values;
            IsAmount = isAmount;
            Tiers = tiers;
        }

        /// <summary>Magnitude per bonus. 0.0 means not held; 1.0 means held with no magnitude.</summary>
        public double[] Values { get; }

        /// <summary>Per bonus, true when its value is a literal amount rather than a multiplier.</summary>
        public bool[] IsAmount { get; }

        /// <summary>Step unlock reached per bonus, 0 when the bonus has no tiers or is not held.</summary>
        public int[] Tiers { get; }

        public static StandingBonusTable Empty { get; } = new(
            new double[(int)EStandingBonus.Count],
            new bool[(int)EStandingBonus.Count],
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
        /// Whether the player has sworn to the realm they are currently playing. A bonus that asks
        /// this is one the oath is part of the price of, rather than one a flexible account may hold
        /// across all three realms.
        /// </summary>
        public static bool IsSwornToCurrentRealm(GamePlayer player)
        {
            return player is BTPlayer btPlayer && btPlayer.RealmStanding?.IsSwornTo(player.Realm) == true;
        }

        /// <summary>
        /// Whether the player currently has the given bonus, and at what magnitude. A switch style
        /// bonus reports 1.0; a scaling bonus reports its value at the player's current rank, so
        /// 1.15 is 15% more. A bonus that relics scale is reported as the realm's relics make it.
        /// </summary>
        public static bool IsEligibleFor(GamePlayer player, EStandingBonus bonus, out double value)
        {
            value = NoBonus;

            if (!IsResolvable(bonus))
                return false;

            eRealm realm = player?.Realm ?? eRealm.None;
            return TryReadValue(GetTable(player, (int)realm), bonus, realm, out value);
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

            return TryReadValue(GetTable(accountName, (int)realm), bonus, realm, out value);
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
                if (!TryReadValue(state.GetBonusTable(candidate), bonus, (eRealm)candidate, out value))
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

                    if (!IsRewardParticipant(player, mob))
                        continue;

                    if (IsEligibleFor(player: player, bonus: bonus, value: out double held) && held > highest)
                        highest = held;
                }
            }

            return highest;
        }

        /// <summary>
        /// Percentage points of experience the newcomer top up is worth, as a share of the kill.
        /// It rides on <see cref="EStandingBonus.GroupExperienceGain"/> rather than standing on its
        /// own, so a kill only ever sees it when somebody sharing that kill holds the bonus.
        /// </summary>
        public const double NewcomerExperienceBonus = 0.10;

        /// <summary>
        /// The multiplier realm standing puts on the kill experience this player is being paid, or
        /// <see cref="NoBonus"/> when nothing applies. It is the strongest
        /// <see cref="EStandingBonus.GroupExperienceGain"/> held by anyone the kill rewards, which
        /// is what carries the bonus to a whole group off one holder and pays a solo player their
        /// own, plus <see cref="NewcomerExperienceBonus"/> when the kill is shared and somebody
        /// sharing it has yet to bring any character on their account to level 50.
        ///
        /// Both halves come out of a single walk of the earner list, because this runs once per
        /// player per kill.
        /// </summary>
        public static double GetKillExperienceMultiplier(GamePlayer player, GameNPC mob)
        {
            if (!IsResolvable(EStandingBonus.GroupExperienceGain))
                return NoBonus;

            // Nothing to walk, so the kill pays whatever this player holds on their own.
            if (mob == null)
            {
                return IsEligibleFor(player: player, bonus: EStandingBonus.GroupExperienceGain, value: out double own)
                    ? own
                    : NoBonus;
            }

            double highest = NoBonus;
            bool anyNewcomer = false;

            // A pet earns for its owner, so one player can appear on the list several times. Only
            // whether a second person shares the kill matters, so holding the first earner is
            // enough to tell a solo player with a pet from a real group.
            GamePlayer firstEarner = null;
            bool shared = false;

            lock (mob.XpGainersLock)
            {
                foreach (GameObject gainer in mob.XPGainers.Keys)
                {
                    GamePlayer earner = ResolveRewardedPlayer(gainer);

                    if (!IsRewardParticipant(earner, mob))
                        continue;

                    if (firstEarner == null)
                        firstEarner = earner;
                    else if (earner != firstEarner)
                        shared = true;

                    if (!anyNewcomer && HasNoLevelFiftyOnAccount(earner))
                        anyNewcomer = true;

                    if (IsEligibleFor(player: earner, bonus: EStandingBonus.GroupExperienceGain, value: out double held) && held > highest)
                        highest = held;
                }
            }

            if (highest <= NoBonus)
                return NoBonus;

            return shared && anyNewcomer ? highest + NewcomerExperienceBonus : highest;
        }

        /// <summary>
        /// Whether the kill pays this player at all: a damage contributor still active and in
        /// experience range. A group or battlegroup member who was absent or idle is not one, so
        /// they can neither lend a bonus to the kill nor count towards it.
        /// </summary>
        private static bool IsRewardParticipant(GamePlayer player, GameNPC mob)
        {
            return player != null
                && player.ObjectState is GameObject.eObjectState.Active
                && player.IsWithinRadius(mob, WorldMgr.MAX_EXPFORKILL_DISTANCE);
        }

        /// <summary>
        /// Whether nobody on this player's account has reached level 50 in any realm. The account's
        /// characters are loaded at login and held in memory, so this asks the database nothing; the
        /// character being played is read from the player, whose row may not have been saved since
        /// they last levelled.
        /// </summary>
        private static bool HasNoLevelFiftyOnAccount(GamePlayer player)
        {
            if (player.Level >= 50)
                return false;

            Database.DbCoreCharacter[] characters = player.Client?.Account?.Characters;

            if (characters == null)
                return true;

            for (int index = 0; index < characters.Length; index++)
            {
                if (characters[index] != null && characters[index].Level >= 50)
                    return false;
            }

            return true;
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

        private static bool TryReadValue(StandingBonusTable table, EStandingBonus bonus, eRealm realm, out double value)
        {
            value = NoBonus;

            if (table == null)
                return false;

            double stored = table.Values[(int)bonus];

            // Zero is the "not held" sentinel; it is never a legitimate multiplier.
            if (stored == 0.0)
                return false;

            value = RealmStandingCatalog.IsRelicScaled(bonus)
                ? ApplyRelicFactor(value: stored, isAmount: table.IsAmount[(int)bonus], factor: RelicMgr.GetStandingFactor(realm))
                : stored;

            return true;
        }

        /// <summary>
        /// A standing value as the realm's relics make it. A multiplier moves by its distance from no
        /// change and an amount moves literally, so a factor of 1.2 turns 15% into 18% and 3 points
        /// into 3.6. Only call this for a bonus <see cref="RealmStandingCatalog.IsRelicScaled"/> names.
        /// </summary>
        public static double ApplyRelicFactor(double value, bool isAmount, double factor)
        {
            return isAmount
                ? RelicBonusPolicy.ScaleAmount(value: value, factor: factor)
                : RelicBonusPolicy.ScaleMultiplier(value: value, factor: factor);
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
        /// <param name="isSworn">Whether this is the account's sworn realm; grants loyalist membership.</param>
        public static StandingBonusTable BuildBonusTable(int rank, IReadOnlyList<EStandingBonus> choiceByRank, bool isSworn = false)
        {
            int highestRank = Math.Min(rank, RealmStandingCatalog.MaxRank);
            List<(StandingBonusGrant Grant, int GrantRank)> grants = new();

            // The oath itself grants channel membership, independently of earned ranks or choices.
            if (isSworn)
                grants.Add((StandingBonusGrant.Switch(EStandingBonus.StandingChannel), 0));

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

            return new StandingBonusTable(values, isAmount, tiers);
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
