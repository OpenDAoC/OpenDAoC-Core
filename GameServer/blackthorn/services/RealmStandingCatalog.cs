using System;
using System.Collections.Generic;

namespace DOL.GS
{
    /// <summary>
    /// Every bonus realm standing can grant. Systems all over the codebase ask about these through
    /// <see cref="RealmStandingBonusMgr.IsEligibleFor(GamePlayer, EStandingBonus, out double)"/> for
    /// magnitudes and amounts, and <see cref="RealmStandingBonusMgr.GetBonusTier(GamePlayer, EStandingBonus)"/>
    /// for step unlocks, which is what makes a standing check obvious wherever it appears.
    ///
    /// Members marked "not implemented" are declared so the catalog and the launcher can show them,
    /// but nothing reads them yet. Never renumber an existing member: the value is persisted in
    /// realm_standing_choice.BonusId.
    /// </summary>
    public enum EStandingBonus
    {
        None = 0,

        // Rank 8
        /// <summary>Percentage points added to the base proc chance of the player's weapons.</summary>
        WeaponProcChance = 1,
        /// <summary>Lets a crafter cut the glow off an item they own into a tradeable pattern.</summary>
        GlowExtraction = 2,
        /// <summary>Multiplier on the chance a monster drops equippable gear at all.</summary>
        GearDropIncrease = 3,
        /// <summary>Opens a set of titles the player may wear, one wording per realm.</summary>
        Title = 4,

        // Rank 7
        /// <summary>Percentage points added to the proc chance of the player's armor.</summary>
        ArmorProcChance = 5,
        /// <summary>Lets a crafter cut the appearance off an item they own into a tradeable pattern.</summary>
        SkinExtraction = 6,
        /// <summary>Doubles the size of the rested buffer the player can hold.</summary>
        RestedIncrease = 7,
        /// <summary>Opens the second page of the account vault.</summary>
        AccountVault = 8,

        // Rank 6
        /// <summary>Potion buffs with over five minutes left survive releasing from an RvR death.</summary>
        NeverWasteADrop = 9,
        /// <summary>Percentage points added to the chance a craft comes out a masterpiece.</summary>
        MasterpieceChance = 10,
        /// <summary>Multiplier on how long a keep reforge takes; below 1.0 is faster.</summary>
        ReforgeDuration = 26,
        /// <summary>Unlocks the realm standing chat channel and the forum standing group.</summary>
        StandingChannel = 12,

        // Rank 5
        /// <summary>How battered a keep may be and still be reinforced, as a percentage of structure health.</summary>
        KeepPorting = 13,
        /// <summary>Unlocks the summon spells for a merchant, a vault keeper and an account vault keeper.</summary>
        SummonNpc = 14,
        /// <summary>Multiplier on the drop chance of seals, alchemy ingredients and remains trophies.</summary>
        OtherDropChance = 15,
        /// <summary>Unlocks buying zone tomes for Veil Dust from the tome merchants.</summary>
        TomeMerchant = 16,

        // Rank 4
        /// <summary>Multiplier on realm points earned from player kills only.</summary>
        PlayerKillRealmPoints = 17,
        /// <summary>Unlocks /autotrinket, which turns salvaged materials into trinkets automatically.</summary>
        AutoTrinket = 18,
        /// <summary>Step unlock: each step opens another set of world bosses to /bosscheck.</summary>
        BossCheck = 19,
        TBD = 20,   // not implemented

        // Rank 3
        /// <summary>Step unlock: examining an enemy player reports their group size, then their class.</summary>
        EnemyExamine = 21,
        /// <summary>Total frontier resources of each kind the player may carry, as an absolute count.</summary>
        ResourceCarryCap = 22,
        /// <summary>Extra multiples added to the First Kill experience bonus.</summary>
        FirstKillBonus = 23,
        /// <summary>Unlocks /customise, which resets the stats the character was created with.</summary>
        UnlockStatRespec = 33,

        // Rank 2
        /// <summary>Multiplier on what siege merchants charge; below 1.0 is cheaper.</summary>
        SiegeDiscount = 25,
        /// <summary>Step unlock: each step widens how far a merchant may be and still sell to the crafting window.</summary>
        CraftBuyDistance = 34,
        /// <summary>Extra minutes the campfire rest buff lasts once the player walks away from the fire.</summary>
        TinderboxDuration = 27,
        /// <summary>Step unlock: the first step opens /spec with two saved specs, the second a third.</summary>
        UnlockSpecSwap = 28,

        // Rank 1
        /// <summary>Multiplier on bounty points earned.</summary>
        BountyPointGain = 29,
        /// <summary>Multiplier on crafting speed.</summary>
        CraftingSpeed = 30,
        /// <summary>Multiplier on kill experience for every member of the player's group.</summary>
        GroupExperienceGain = 31,
        /// <summary>Step unlock: a paid horse route is ridden 25% faster, then 50% faster.</summary>
        HorseRouteSpeed = 24,

        // 11 and 32 are retired. 11 was a resource drop chance bonus and 32 a /buff unlock, both
        // dropped as bonuses. Both are free to reuse because they were retired before any player
        // held them. An id is only ever reusable on that condition: a bonus is granted purely from
        // the (rank, bonus id) pairs stored in DBRealmStandingChoice, so a stale row for a retired
        // id would silently grant whoever once picked it whatever bonus takes the id next. Confirm
        // no choice row references an id before reusing it.
        //
        // 9 was the charge value bonus and now belongs to NeverWasteADrop, a deliberate exception:
        // the retired bonus sat in the same rank 6 slot, so a row that picked it simply holds the
        // bonus that replaced it.

        /// <summary>Sentinel used to size the per realm bonus lookup arrays. Keep last and above every value in use.</summary>
        Count = 35
    }

    /// <summary>
    /// What a player did to earn standing points. A source limited to so many payouts a day holds a
    /// counter in <c>DBRealmStandingDaily.SourceCounts</c>, and the milestone sources are claimed
    /// once for the life of the account and recorded in <c>realm_standing_milestone</c>. A source
    /// with neither pays every time it fires, bounded only by whatever the source itself is.
    /// </summary>
    public enum EStandingSource
    {
        None = 0,

        // 1 and 2 are retired. They were a point for playing at all and a point for grouping, both
        // dropped as sources. Free for reuse.

        /// <summary>
        /// Grouped with an account this one has never grouped with before. Deduplicated for the life
        /// of the account by <c>realm_standing_contact</c> rather than by any daily limit, so a day
        /// spent meeting ten new people pays ten points.
        /// </summary>
        NewContact = 3,

        /// <summary>Staff grant. Never deduplicated, never masked.</summary>
        Admin = 4,

        /// <summary>Enhanced an item belonging to another account.</summary>
        EnhanceForOther = 5,

        /// <summary>Another account finished the quality assessment of an item this account crafted.</summary>
        CraftedItemAssessed = 6,

        /// <summary>Fulfilled a craft order placed by another account.</summary>
        CraftOrderForOther = 7,

        /// <summary>Deposited frontier resources into another account's keep reforge order.</summary>
        ReforgeContribution = 8,

        /// <summary>Discovered every exploration point in one zone.</summary>
        ZoneExploration = 9,

        /// <summary>Killed every named on one zone's roster.</summary>
        ZoneNamedKills = 10,

        /// <summary>A character on this account reached level 50.</summary>
        Level50 = 11,

        /// <summary>A character on this account reached realm rank 5.</summary>
        RealmRank5 = 12,

        /// <summary>Shared in the kill of Grand Summoner Govannon.</summary>
        GovannonKill = 13,

        /// <summary>Shared in the kill of Legion.</summary>
        LegionKill = 14,

        /// <summary>Shared in the kill of Golestandt, the Albion dragon.</summary>
        GolestandtKill = 15,

        /// <summary>Shared in the kill of Gjalpinulva, the Midgard dragon.</summary>
        GjalpinulvaKill = 16,

        /// <summary>Shared in the kill of Cuuldurach, the Hibernia dragon.</summary>
        CuuldurachKill = 17,

        /// <summary>Took a supply camp for the realm.</summary>
        SupplyCampCapture = 18,

        /// <summary>Took a scouting post for the realm.</summary>
        ScoutCampCapture = 19,

        /// <summary>Helped hold a keep whose siege broke off without it changing hands.</summary>
        KeepDefense = 20,

        /// <summary>Shared in the capture of a keep for the realm.</summary>
        KeepCapture = 21,

        /// <summary>Shared in mounting an enemy realm's relic.</summary>
        RelicCapture = 22,

        /// <summary>Shared in winning back a relic of the realm's own that an enemy had taken.</summary>
        RelicRestored = 23,

        /// <summary>Shared in the kill of the Green Knight, the Albion classic epic.</summary>
        GreenKnightKill = 24,

        /// <summary>Shared in the kill of the Glacier Giant, the Midgard classic epic.</summary>
        GlacierGiantKill = 25,

        /// <summary>Shared in the kill of Evern, the Hibernia classic epic.</summary>
        EvernKill = 26
    }

    /// <summary>
    /// The bosses whose death pays realm standing, keyed by the mob's identifier. Anyone the kill
    /// counts as a reward participant for is paid, so the lookup runs once per NPC death and must
    /// stay a single probe.
    /// </summary>
    public static class RealmStandingKills
    {
        private static readonly Dictionary<string, EStandingSource> SourceByMobId = new(StringComparer.OrdinalIgnoreCase)
        {
            ["1e7798d7-0ecb-4543-a852-f2b49479d05b"] = EStandingSource.GovannonKill,
            ["9d58f76f-ac4b-4681-b576-fe674d2cb61c"] = EStandingSource.LegionKill,
            ["a693373e-86f5-4df8-af8c-d86266d5ac89"] = EStandingSource.GolestandtKill,
            ["702fe166-e34a-49da-a811-81d71e223cf3"] = EStandingSource.GjalpinulvaKill,
            ["100030567"] = EStandingSource.CuuldurachKill,
            ["1d8c83b4-507d-43a8-bde3-e34a79e48dff"] = EStandingSource.GreenKnightKill,
            ["453216da-01b9-4121-9aab-36a688e33ecb"] = EStandingSource.GlacierGiantKill,
            ["4f065817-767f-44fd-8aff-216a34ee7012"] = EStandingSource.EvernKill
        };

        /// <summary>The source a dead mob pays, or None for the overwhelming majority that pay nothing.</summary>
        public static EStandingSource GetKillSource(string mobId)
        {
            if (string.IsNullOrEmpty(mobId))
                return EStandingSource.None;

            return SourceByMobId.TryGetValue(mobId, out EStandingSource source) ? source : EStandingSource.None;
        }
    }

    /// <summary>
    /// One bonus as it is handed out at a rank. A grant takes one of four shapes:
    ///
    /// <list type="bullet">
    /// <item>a switch, held or not held, with no magnitude;</item>
    /// <item>a multiplier, where 1.06 means 6% more, optionally growing by <see cref="PerRankStep"/>
    /// for every rank the player holds above the rank that granted it and optionally capped;</item>
    /// <item>an amount, where the number is read literally: 3 masterpiece percentage points, a carry
    /// cap of 10, 5 extra minutes. Amounts may scale and cap the same way;</item>
    /// <item>a step unlock, whose tier rises as the ranks named by <see cref="TierRanks"/> are
    /// reached, read back through <c>GetBonusTier</c> rather than as a magnitude.</item>
    /// </list>
    ///
    /// Use the static factories rather than building one by hand; they name the shape.
    /// </summary>
    public readonly struct StandingBonusGrant
    {
        private StandingBonusGrant(EStandingBonus bonus, double baseValue, double perRankStep, double maxValue, bool isAmount, int[] tierRanks)
        {
            Bonus = bonus;
            BaseValue = baseValue;
            PerRankStep = perRankStep;
            MaxValue = maxValue;
            IsAmount = isAmount;
            TierRanks = tierRanks;
        }

        public EStandingBonus Bonus { get; }

        /// <summary>
        /// Value at the rank that grants it. For a multiplier 1.0 means no change and 1.06 means 6%
        /// more; for an amount the number is whatever the consuming system counts in.
        /// </summary>
        public double BaseValue { get; }

        /// <summary>Added to the value for every rank held above the granting rank. 0 does not grow.</summary>
        public double PerRankStep { get; }

        /// <summary>Ceiling for a growing value. 0 leaves it uncapped.</summary>
        public double MaxValue { get; }

        /// <summary>True when the value is a literal amount rather than a multiplier.</summary>
        public bool IsAmount { get; }

        /// <summary>Ranks at which each successive tier opens, lowest first. Null for a bonus with no tiers.</summary>
        public int[] TierRanks { get; }

        public bool IsScaling => PerRankStep != 0.0;

        public bool IsTiered => TierRanks != null && TierRanks.Length > 0;

        /// <summary>A bonus that is simply held or not held, with no magnitude and no tiers.</summary>
        public static StandingBonusGrant Switch(EStandingBonus bonus)
        {
            return new StandingBonusGrant(bonus, 1.0, 0.0, 0.0, false, null);
        }

        /// <summary>A fixed multiplier that does not change as the player rises.</summary>
        public static StandingBonusGrant Flat(EStandingBonus bonus, double value)
        {
            return new StandingBonusGrant(bonus, value, 0.0, 0.0, false, null);
        }

        /// <summary>
        /// A multiplier that grows with rank. <paramref name="perRankStep"/> is added for each rank
        /// held above the granting rank, so 1.06 with a step of 0.02 is 6% at the rank it is taken
        /// and 12% three ranks later.
        /// </summary>
        public static StandingBonusGrant Scaling(EStandingBonus bonus, double baseValue, double perRankStep, double maxValue = 0.0)
        {
            return new StandingBonusGrant(bonus, baseValue, perRankStep, maxValue, false, null);
        }

        /// <summary>
        /// A literal amount, read by the consuming system in whatever it counts: percentage points,
        /// item counts, minutes. Scales and caps like a multiplier when given a step.
        /// </summary>
        public static StandingBonusGrant Amount(EStandingBonus bonus, double baseAmount, double perRankStep = 0.0, double maxAmount = 0.0)
        {
            return new StandingBonusGrant(bonus, baseAmount, perRankStep, maxAmount, true, null);
        }

        /// <summary>
        /// A step unlock. Tier 1 opens at the first rank listed, tier 2 at the second, and so on, so
        /// the spacing can be irregular. Read it with <c>GetBonusTier</c>.
        /// </summary>
        public static StandingBonusGrant Tiered(EStandingBonus bonus, params int[] tierRanks)
        {
            return new StandingBonusGrant(bonus, 1.0, 0.0, 0.0, false, tierRanks ?? Array.Empty<int>());
        }

        /// <summary>The value this grant is worth to a player at <paramref name="currentRank"/>.</summary>
        public double GetValueAtRank(int grantRank, int currentRank)
        {
            if (!IsScaling)
                return BaseValue;

            int ranksAbove = Math.Max(0, currentRank - grantRank);
            double value = BaseValue + (PerRankStep * ranksAbove);

            if (MaxValue > 0.0)
            {
                // A reduction caps downward, everything else caps upward.
                if (PerRankStep < 0.0 ? value < MaxValue : value > MaxValue)
                    return MaxValue;
            }

            return value;
        }

        /// <summary>The tier this grant has opened at <paramref name="currentRank"/>, or 0 for none.</summary>
        public int GetTierAtRank(int currentRank)
        {
            if (!IsTiered)
                return 0;

            int tier = 0;

            for (int index = 0; index < TierRanks.Length; index++)
            {
                if (currentRank < TierRanks[index])
                    break;

                tier = index + 1;
            }

            return tier;
        }
    }

    /// <summary>
    /// A rank, the running point total that reaches it, the bonuses it hands over automatically and
    /// the bonuses the player picks between. Automatic is an array because a rank may carry none,
    /// one, or several unconditional bonuses.
    /// </summary>
    public sealed class StandingRankDefinition
    {
        public StandingRankDefinition(int rank, string name, int cumulativePoints, StandingBonusGrant[] automatic, StandingBonusGrant[] choices)
        {
            Rank = rank;
            Name = name;
            CumulativePoints = cumulativePoints;
            Automatic = automatic ?? Array.Empty<StandingBonusGrant>();
            Choices = choices ?? Array.Empty<StandingBonusGrant>();
        }

        public int Rank { get; }
        public string Name { get; }
        public int CumulativePoints { get; }
        public StandingBonusGrant[] Automatic { get; }
        public StandingBonusGrant[] Choices { get; }
    }

    /// <summary>
    /// The static rank and bonus table. Kept in code rather than the database so that resolving a
    /// bonus never touches SQL and so the compiler catches a bonus that no longer exists.
    /// </summary>
    public static class RealmStandingCatalog
    {
        public const int MaxRank = 8;
        public const int UnswornMaxRank = 4;

        private static readonly StandingBonusGrant[] NoGrants = Array.Empty<StandingBonusGrant>();

        // Index equals rank. Entry 0 is the unranked placeholder so a rank can index this directly.
        // The thresholds are paced against the daily cap of 10 points, so a player who earns the cap
        // every day reaches rank 1 in 5 days, rank 4 in 34, and rank 8 in 90. These are the launch
        // numbers and are ignored entirely while BetaRankPacing below is set.
        private static readonly StandingRankDefinition[] Ranks =
        {
            new StandingRankDefinition(0, "Unproven", 0, NoGrants, NoGrants),

            // The three rank 1 choices grow by a step a rank and reach their caps exactly at rank 8.
            new StandingRankDefinition(1, "I", 50,
                // A quarter faster at the rank it is granted, half again as fast from rank 5.
                new[] { StandingBonusGrant.Tiered(EStandingBonus.HorseRouteSpeed, 1, 5) },
                new[]
                {
                    StandingBonusGrant.Scaling(EStandingBonus.BountyPointGain, 1.06, 0.02, maxValue: 1.20),
                    StandingBonusGrant.Scaling(EStandingBonus.CraftingSpeed, 1.15, 0.05, maxValue: 1.50),
                    StandingBonusGrant.Scaling(EStandingBonus.GroupExperienceGain, 1.08, 0.01, maxValue: 1.15)
                }),

            new StandingRankDefinition(2, "II", 130,
                // Two saved specs at the rank it is granted, a third from rank 5.
                new[] { StandingBonusGrant.Tiered(EStandingBonus.UnlockSpecSwap, 2, 5) },
                new[]
                {
                    StandingBonusGrant.Flat(EStandingBonus.SiegeDiscount, 0.75),
                    // 500 further at the rank it is taken, 1000 further from rank 5.
                    StandingBonusGrant.Tiered(EStandingBonus.CraftBuyDistance, 2, 5),
                    StandingBonusGrant.Amount(EStandingBonus.TinderboxDuration, 7, perRankStep: 3, maxAmount: 25)
                }),

            new StandingRankDefinition(3, "III", 230,
                new[] { StandingBonusGrant.Switch(EStandingBonus.UnlockStatRespec) },
                new[]
                {
                    // Step 1 opens at the rank it is taken, step 2 only at the top of the ladder.
                    StandingBonusGrant.Tiered(EStandingBonus.EnemyExamine, 3, 8),
                    // An absolute cap, not a delta: the player may carry this many of each resource.
                    StandingBonusGrant.Amount(EStandingBonus.ResourceCarryCap, 10),
                    StandingBonusGrant.Amount(EStandingBonus.FirstKillBonus, 2)
                }),

            new StandingRankDefinition(4, "IV", 340,
                new[] { StandingBonusGrant.Switch(EStandingBonus.TBD) },
                new[]
                {
                    StandingBonusGrant.Flat(EStandingBonus.PlayerKillRealmPoints, 1.03),
                    StandingBonusGrant.Switch(EStandingBonus.AutoTrinket),
                    // The dragons at the rank it is taken, Darkness Falls at 6, Summoner's Hall at 8.
                    StandingBonusGrant.Tiered(EStandingBonus.BossCheck, 4, 6, 8)
                }),

            new StandingRankDefinition(5, "V", 460,
                new[] { StandingBonusGrant.Switch(EStandingBonus.TomeMerchant) },
                new[]
                {
                    // A threshold that falls rather than a number that rises: 80% at the rank it is
                    // taken, and 10 points lower a rank down to 50% at the top of the ladder.
                    StandingBonusGrant.Amount(EStandingBonus.KeepPorting, 80, perRankStep: -10, maxAmount: 50),
                    StandingBonusGrant.Switch(EStandingBonus.SummonNpc),
                    // A share of the chance the drop already had, so it lifts a rare drop and a
                    // common one by the same proportion. Reaches its cap exactly at rank 8.
                    StandingBonusGrant.Scaling(EStandingBonus.OtherDropChance, 1.05, 0.05, maxValue: 1.20)
                }),

            new StandingRankDefinition(6, "VI", 590,
                new[] { StandingBonusGrant.Switch(EStandingBonus.StandingChannel) },
                new[]
                {
                    StandingBonusGrant.Switch(EStandingBonus.NeverWasteADrop),
                    // Percentage points on top of the base masterpiece chance.
                    StandingBonusGrant.Amount(EStandingBonus.MasterpieceChance, 3),
                    StandingBonusGrant.Flat(EStandingBonus.ReforgeDuration, 0.75)
                }),

            new StandingRankDefinition(7, "VII", 740,
                new[] { StandingBonusGrant.Switch(EStandingBonus.AccountVault) },
                new[]
                {
                    StandingBonusGrant.Amount(EStandingBonus.ArmorProcChance, 1),
                    StandingBonusGrant.Switch(EStandingBonus.SkinExtraction),
                    StandingBonusGrant.Switch(EStandingBonus.RestedIncrease)
                }),

            new StandingRankDefinition(8, "VIII", 900,
                new[] { StandingBonusGrant.Switch(EStandingBonus.Title) },
                new[]
                {
                    StandingBonusGrant.Amount(EStandingBonus.WeaponProcChance, 1),
                    StandingBonusGrant.Switch(EStandingBonus.GlowExtraction),
                    // Granted at the top rank, so there is nothing above it to scale into.
                    StandingBonusGrant.Flat(EStandingBonus.GearDropIncrease, 1.20)
                })
        };

        public static IReadOnlyList<StandingRankDefinition> AllRanks => Ranks;

        public static StandingRankDefinition GetRank(int rank)
        {
            if (rank < 0)
                rank = 0;
            else if (rank > MaxRank)
                rank = MaxRank;

            return Ranks[rank];
        }

        /// <summary>
        /// Beta pacing. While this is true every rank costs one earning day at the daily cap of 10
        /// instead of the launch ladder's ninety days, so a tester can walk the whole ladder in a
        /// week and a half. Set it to false to restore the CumulativePoints written on each rank
        /// above; nothing else has to change, and no other number is duplicated here.
        /// </summary>
        public const bool BetaRankPacing = true;

        /// <summary>Index equals rank, ten points a rank, used only while <see cref="BetaRankPacing"/> is set.</summary>
        private static readonly int[] BetaThresholds = { 0, 10, 20, 30, 40, 50, 60, 70, 80 };

        /// <summary>Running point total that reaches the given rank.</summary>
        public static int GetThreshold(int rank)
        {
            if (!BetaRankPacing)
                return GetRank(rank).CumulativePoints;

            return BetaThresholds[Math.Clamp(rank, 0, MaxRank)];
        }

        public static string GetRankName(int rank)
        {
            return GetRank(rank).Name;
        }

        /// <summary>
        /// What it costs in coin to buy back the choice made at one rank. Indexed by rank, so entry
        /// 0 is the unranked placeholder. A higher rank's bonuses are worth more, so changing one
        /// costs more, and the price is steep enough that a re-pick stays a considered purchase
        /// rather than a way to swap loadouts between fights.
        /// </summary>
        private static readonly long[] ChoiceChangeCosts =
        {
            0,
            Money.GetMoney(0, 0, 500, 0, 0),
            Money.GetMoney(0, 0, 500, 0, 0),
            Money.GetMoney(0, 0, 750, 0, 0),
            Money.GetMoney(0, 0, 750, 0, 0),
            Money.GetMoney(0, 1, 0, 0, 0),
            Money.GetMoney(0, 1, 0, 0, 0),
            Money.GetMoney(0, 1, 500, 0, 0),
            Money.GetMoney(0, 2, 0, 0, 0)
        };

        /// <summary>The coin a change of the bonus chosen at this rank costs, or 0 for no such rank.</summary>
        public static long GetChoiceChangeCost(int rank)
        {
            return rank < 1 || rank >= ChoiceChangeCosts.Length ? 0 : ChoiceChangeCosts[rank];
        }

        /// <summary>The highest rank a point total reaches, ignoring pending decisions and oaths.</summary>
        public static int GetRankForPoints(int points)
        {
            int rank = 0;

            for (int index = 1; index <= MaxRank; index++)
            {
                if (points < GetThreshold(index))
                    break;

                rank = index;
            }

            return rank;
        }

        public static IReadOnlyList<StandingBonusGrant> GetAutomatic(int rank)
        {
            return GetRank(rank).Automatic;
        }

        public static IReadOnlyList<StandingBonusGrant> GetChoices(int rank)
        {
            return GetRank(rank).Choices;
        }

        public static bool HasChoices(int rank)
        {
            return GetRank(rank).Choices.Length > 0;
        }

        /// <summary>True when the bonus is one of the options offered at that rank.</summary>
        public static bool TryGetChoice(int rank, EStandingBonus bonus, out StandingBonusGrant grant)
        {
            StandingBonusGrant[] choices = GetRank(rank).Choices;

            for (int index = 0; index < choices.Length; index++)
            {
                if (choices[index].Bonus == bonus)
                {
                    grant = choices[index];
                    return true;
                }
            }

            grant = default;
            return false;
        }

        /// <summary>
        /// Resolves a bonus from a command argument. Accepts the enum name, the 1 based option
        /// number within the rank, and the raw enum value, so both players and the launcher can
        /// address a choice conveniently.
        /// </summary>
        public static bool TryParseBonus(string text, int rank, out EStandingBonus bonus)
        {
            bonus = EStandingBonus.None;

            if (string.IsNullOrWhiteSpace(text))
                return false;

            string trimmed = text.Trim();
            StandingBonusGrant[] choices = GetRank(rank).Choices;

            if (int.TryParse(trimmed, out int number))
            {
                if (number >= 1 && number <= choices.Length)
                {
                    bonus = choices[number - 1].Bonus;
                    return true;
                }

                if (Enum.IsDefined(typeof(EStandingBonus), number) && number != (int)EStandingBonus.Count)
                {
                    bonus = (EStandingBonus)number;
                    return true;
                }

                return false;
            }

            return Enum.TryParse(trimmed, ignoreCase: true, out bonus)
                && bonus != EStandingBonus.None
                && bonus != EStandingBonus.Count;
        }

        /// <summary>Player facing name for a bonus, used by commands and the launcher window.</summary>
        public static string GetBonusName(EStandingBonus bonus)
        {
            return bonus switch
            {
                EStandingBonus.WeaponProcChance => "Weapon Proc Chance",
                EStandingBonus.GlowExtraction => "Glow Extraction",
                EStandingBonus.GearDropIncrease => "Gear Drop Increase",
                EStandingBonus.Title => "Sovereign Title",
                EStandingBonus.ArmorProcChance => "Armor Proc Chance",
                EStandingBonus.SkinExtraction => "Skin Extraction",
                EStandingBonus.RestedIncrease => "Rested XP Increase",
                EStandingBonus.AccountVault => "Extra Account Vault",
                EStandingBonus.NeverWasteADrop => "Never Waste a Drop",
                EStandingBonus.MasterpieceChance => "Masterpiece Chance",
                EStandingBonus.StandingChannel => "Standing Chat",
                EStandingBonus.KeepPorting => "Keep Porting",
                EStandingBonus.SummonNpc => "Summon NPC",
                EStandingBonus.OtherDropChance => "Other Drop Chance",
                EStandingBonus.TomeMerchant => "Tome Merchant",
                EStandingBonus.PlayerKillRealmPoints => "Realm Points",
                EStandingBonus.AutoTrinket => "Auto Trinket",
                EStandingBonus.BossCheck => "Boss Check",
                EStandingBonus.TBD => "To be decided",
                EStandingBonus.EnemyExamine => "Enemy Examine",
                EStandingBonus.ResourceCarryCap => "Frontier Resource Cap",
                EStandingBonus.FirstKillBonus => "First Kill Bonus",
                EStandingBonus.HorseRouteSpeed => "Horse Route Speed",
                EStandingBonus.SiegeDiscount => "Siege Discount",
                EStandingBonus.ReforgeDuration => "Reforge Duration",
                EStandingBonus.CraftBuyDistance => "Craft Buy Distance",
                EStandingBonus.TinderboxDuration => "Campfire Duration",
                EStandingBonus.UnlockSpecSwap => "Spec Swap Unlock",
                EStandingBonus.UnlockStatRespec => "Stat Respec",
                EStandingBonus.BountyPointGain => "Bounty Points",
                EStandingBonus.CraftingSpeed => "Crafting Speed",
                EStandingBonus.GroupExperienceGain => "Group XP Gain",
                _ => bonus.ToString()
            };
        }

        /// <summary>
        /// Whether the bonus actually does something yet. The rest are declared so the catalog and
        /// the launcher can show the whole ladder, but nothing reads them.
        /// </summary>
        public static bool IsImplemented(EStandingBonus bonus)
        {
            return bonus is EStandingBonus.Title
                or EStandingBonus.GlowExtraction
                or EStandingBonus.SkinExtraction
                or EStandingBonus.NeverWasteADrop
                or EStandingBonus.EnemyExamine
                or EStandingBonus.BossCheck
                or EStandingBonus.WeaponProcChance
                or EStandingBonus.ArmorProcChance
                or EStandingBonus.MasterpieceChance
                or EStandingBonus.StandingChannel
                or EStandingBonus.PlayerKillRealmPoints
                or EStandingBonus.TomeMerchant
                or EStandingBonus.ResourceCarryCap
                or EStandingBonus.FirstKillBonus
                or EStandingBonus.HorseRouteSpeed
                or EStandingBonus.SiegeDiscount
                or EStandingBonus.ReforgeDuration
                or EStandingBonus.CraftBuyDistance
                or EStandingBonus.TinderboxDuration
                or EStandingBonus.UnlockSpecSwap
                or EStandingBonus.UnlockStatRespec
                or EStandingBonus.RestedIncrease
                or EStandingBonus.AccountVault
                or EStandingBonus.BountyPointGain
                or EStandingBonus.CraftingSpeed
                or EStandingBonus.GroupExperienceGain
                or EStandingBonus.OtherDropChance
                or EStandingBonus.GearDropIncrease
                or EStandingBonus.SummonNpc
                or EStandingBonus.AutoTrinket
                or EStandingBonus.KeepPorting;
        }

        /// <summary>
        /// A compact label for a chip, a table cell, or a list of options where the reader can see
        /// several at once. "Bounty Point Gain +6%".
        /// </summary>
        public static string GetShortLabel(StandingBonusGrant grant)
        {
            return GetShortLabel(grant, grant.BaseValue);
        }

        /// <summary>Compact label at a specific value, for a bonus the player already holds.</summary>
        public static string GetShortLabel(StandingBonusGrant grant, double value)
        {
            if (grant.IsTiered || IsSwitchBonus(grant.Bonus))
                return GetBonusName(grant.Bonus);

            return $"{GetBonusName(grant.Bonus)} {FormatValue(grant, value)}";
        }

        /// <summary>
        /// A full sentence describing what the bonus does, as the catalog offers it. Each bonus has
        /// its own wording because a single template gets the awkward ones wrong: a reduction reads
        /// backwards, an absolute cap is not a delta, and percentage points are not a multiplier.
        /// </summary>
        public static string DescribeGrant(StandingBonusGrant grant)
        {
            return BuildSentence(grant, grant.BaseValue, asCatalogOffer: true);
        }

        /// <summary>
        /// A full sentence describing what a grant is actually worth to a player who took it at
        /// <paramref name="grantRank"/> and now holds <paramref name="currentRank"/>.
        /// </summary>
        public static string DescribeGrantAtRank(StandingBonusGrant grant, int grantRank, int currentRank)
        {
            if (grant.IsTiered)
                return DescribeTier(grant, grant.GetTierAtRank(currentRank));

            return BuildSentence(grant, grant.GetValueAtRank(grantRank, currentRank), asCatalogOffer: false);
        }

        private static string BuildSentence(StandingBonusGrant grant, double value, bool asCatalogOffer)
        {
            if (grant.IsTiered)
                return DescribeTier(grant, 1);

            if (!IsImplemented(grant.Bonus))
                return $"{GetBonusName(grant.Bonus)}. This bonus is not active yet.";

            if (IsSwitchBonus(grant.Bonus))
                return GetUnlockSentence(grant.Bonus);

            if (grant.Bonus is EStandingBonus.KeepPorting)
                return GetKeepPortingSentence(grant, value, asCatalogOffer);

            string sentence = string.Format(GetEffectTemplate(grant.Bonus), FormatMagnitude(grant, value));

            if (grant.IsScaling)
            {
                if (asCatalogOffer)
                    sentence += $", plus {FormatStepMagnitude(grant)} per additional rank{DescribeCeiling(grant)}";
                else if (grant.MaxValue <= 0.0 || value < grant.MaxValue)
                    sentence += $". It grows {FormatStepMagnitude(grant)} per rank{DescribeCeiling(grant)}";
            }

            sentence += ".";

            string caveat = GetCaveat(grant.Bonus);
            return caveat == null ? sentence : $"{sentence} {caveat}";
        }

        /// <summary>
        /// Keep porting lowers a bar rather than raising a number, so the effect template and the
        /// growth clause both read backwards for it. The bar is the structure health a besieged
        /// keep must hold for a reinforcement to be allowed through.
        /// </summary>
        private static string GetKeepPortingSentence(StandingBonusGrant grant, double value, bool asCatalogOffer)
        {
            string sentence = $"Lets you reinforce a keep under siege whose walls and doors are still at {value:0.#}% health, where others are turned back below {Keeps.AbstractGameKeep.DefaultSiegeStructureHealthPercent}%";

            if (asCatalogOffer)
                sentence += $", and {FormatStepMagnitude(grant)} lower per additional rank, down to {grant.MaxValue:0.#}%";
            else if (value > grant.MaxValue)
                sentence += $". The bar falls {FormatStepMagnitude(grant)} per rank, down to {grant.MaxValue:0.#}%";

            sentence += ".";

            return $"{sentence} A keep is only counted besieged once five of its guards have fallen in the attack, whatever your standing.";
        }

        private static string DescribeCeiling(StandingBonusGrant grant)
        {
            return grant.MaxValue > 0.0 ? $", up to {FormatMagnitude(grant, grant.MaxValue)}" : string.Empty;
        }

        private static string DescribeTier(StandingBonusGrant grant, int tier)
        {
            int reached = Math.Clamp(tier, 0, grant.TierRanks.Length);
            string worded = GetTierSentence(grant.Bonus, reached);

            if (worded != null)
                return worded;

            string ranks = string.Join(", ", grant.TierRanks);
            return $"{GetBonusName(grant.Bonus)}, at step {reached} of {grant.TierRanks.Length}. It widens at ranks {ranks}.";
        }

        /// <summary>
        /// How much faster a paid horse route is ridden at a step of <see cref="EStandingBonus.HorseRouteSpeed"/>.
        /// The steps are a jump rather than a climb, so the multiplier lives here rather than in a
        /// grant value, and 1.0 leaves the ride at the stable master's own speed.
        /// </summary>
        public static double GetHorseRouteSpeedMultiplier(int tier)
        {
            return tier switch
            {
                >= 2 => 1.50,
                1 => 1.25,
                _ => 1.0
            };
        }

        /// <summary>
        /// How much further than the base radius a merchant may stand and still sell to the
        /// crafting window at a step of <see cref="EStandingBonus.CraftBuyDistance"/>. The steps are
        /// a jump rather than a climb, so the distance lives here rather than in a grant value, and
        /// 0 leaves the search at the radius everyone else gets.
        /// </summary>
        public static int GetCraftBuyDistanceBonus(int tier)
        {
            return tier switch
            {
                >= 2 => 1000,
                1 => 500,
                _ => 0
            };
        }

        /// <summary>
        /// What a step unlock does at the step it has reached. A step unlock changes what a system
        /// says or shows rather than moving a number, so each one needs its own wording. Null falls
        /// back to the generic step sentence.
        /// </summary>
        private static string GetTierSentence(EStandingBonus bonus, int tier)
        {
            if (bonus is EStandingBonus.EnemyExamine)
            {
                return tier >= 2
                    ? "Examining an enemy player also tells you their class and how many of their group are with them."
                    : "Examining an enemy player also tells you how many of their group are with them. At rank 8 it names their class as well.";
            }

            if (bonus is EStandingBonus.BossCheck)
            {
                string bosses = tier switch
                {
                    >= 3 => "your realm's dragon, Darkness Falls and Summoner's Hall",
                    2 => "your realm's dragon and Darkness Falls (plus Summoner's Hall at rank 8)",
                    _ => "your realm's dragon (plus Darkness Falls at rank 6, and Summoner's Hall at rank 8)"
                };

                return $"Lets /bosscheck tell you whether the world bosses of {bosses} are alive.";
            }

            if (bonus is EStandingBonus.HorseRouteSpeed)
            {
                return tier >= 2
                    ? "Makes a horse route you have paid for 50% faster."
                    : "Makes a horse route you have paid for 25% faster, and 50% faster from rank 5.";
            }

            if (bonus is EStandingBonus.UnlockSpecSwap)
            {
                return tier >= 2
                    ? "Unlocks /spec, which swaps between three saved specs."
                    : "Unlocks /spec, which swaps between two saved specs, and a third saved spec from rank 5.";
            }

            if (bonus is EStandingBonus.CraftBuyDistance)
            {
                return tier >= 2
                    ? "Lets the crafting window buy materials from a merchant 1000 further away than it otherwise reaches."
                    : "Lets the crafting window buy materials from a merchant 500 further away than it otherwise reaches, and 1000 further from rank 5.";
            }

            return null;
        }

        /// <summary>The core effect, with a single placeholder for the magnitude.</summary>
        private static string GetEffectTemplate(EStandingBonus bonus)
        {
            return bonus switch
            {
                EStandingBonus.WeaponProcChance => "Increases the base proc chance of your weapons by {0} percentage points",
                EStandingBonus.ArmorProcChance => "Increases the proc chance of your armor by {0} percentage points",
                EStandingBonus.MasterpieceChance => "Increases your chance to craft a masterpiece by {0} percentage points",
                EStandingBonus.PlayerKillRealmPoints => "Increases the realm points you earn from player kills by {0}",
                EStandingBonus.ResourceCarryCap => "Lets you carry {0} of each frontier resource at a time",
                EStandingBonus.FirstKillBonus => "Increases the First Kill experience bonus by {0}x",
                EStandingBonus.ReforgeDuration => "Reduces the time a keep reforge takes by {0}",
                EStandingBonus.SiegeDiscount => "Reduces what siege merchants charge you by {0}",
                EStandingBonus.TinderboxDuration => "Makes the campfire rest buff last {0} minutes longer after you leave the fire",
                EStandingBonus.BountyPointGain => "Increases the bounty points you earn by {0}",
                EStandingBonus.CraftingSpeed => "Increases your crafting speed by {0}",
                EStandingBonus.GroupExperienceGain => "Increases kill experience for everyone in your group by {0}",
                EStandingBonus.OtherDropChance => "Increases the chance a monster drops seals, alchemy ingredients or remains by {0} (multiplicatively)",
                EStandingBonus.GearDropIncrease => "Increases the chance a monster drops armor, a weapon or jewellery by {0} (multiplicatively)",
                _ => GetBonusName(bonus) + " {0}"
            };
        }

        /// <summary>An extra sentence for a bonus whose rules are not obvious from the effect alone.</summary>
        private static string GetCaveat(EStandingBonus bonus)
        {
            return bonus switch
            {
                EStandingBonus.WeaponProcChance => "A weapon's speed scales the raised base chance as it always does.",
                EStandingBonus.ResourceCarryCap => "The base limit is 5. Veil Dust is not limited.",
                EStandingBonus.GroupExperienceGain => "It does not apply while you are solo, and if several people in a group have it, only the strongest applies.",
                EStandingBonus.PlayerKillRealmPoints => "Realm points from every other source are unaffected.",
                EStandingBonus.GearDropIncrease => "It does not apply to monsters of level 5 and below, and a named monster whose drop is already certain gains nothing. If several people who share the kill have it, only the strongest applies.",
                EStandingBonus.OtherDropChance => "It is a share of the chance the drop already had, so a rare drop gains as much proportionally as a common one, and it never carries a chance past 40%. A drop that is already likelier than that is unaffected. If several people who share the kill have it, only the strongest applies.",
                _ => null
            };
        }

        private static string GetUnlockSentence(EStandingBonus bonus)
        {
            return bonus switch
            {
                EStandingBonus.StandingChannel => "Unlocks the realm standing chat channel, /loyalist, and the matching group on the forums.",
                EStandingBonus.UnlockStatRespec => "Unlocks /customize, which reopens the stat window in a capital city so you can redistribute the points your character was created with. Each stat respec costs 1000 gold.",
                EStandingBonus.AccountVault => "Opens the second page of your account vault, doubling what it holds. Should you ever give this bonus up, you will be able to remove things from that vault, but not add things in again.",
                EStandingBonus.Title => "Grants the highest of the titles an oath opens, named in your realm's own tongue. Swearing opens Oathsworn on its own, and rank 5 opens your realm's Pride title.",
                EStandingBonus.GlowExtraction => "Lets you cut the glow off a weapon or shield into a pattern anyone can trade for and use. The item must first be primed at a keep and worn in battle until it is fully charged, and you need 1000 in the craft that makes it.",
                EStandingBonus.SkinExtraction => "Lets you cut the appearance off an item into a pattern anyone of its realm and class can trade for and use. The item must first be primed at a keep and worn in battle until it is fully charged, and you need 1000 in the craft that makes it.",
                EStandingBonus.RestedIncrease => "Doubles the rested buffer you can hold, so a full pool is worth twice as much. It fills at the same rate, so filling it takes two weeks away rather than one.",
                EStandingBonus.SummonNpc => "Unlocks a Realm Standing spell line carrying three summons: a merchant, a vault keeper and an account vault keeper. Each one answers for five minutes, none of them can be called while you are in combat, and all three share a one hour timer.",
                EStandingBonus.TomeMerchant => $"Lets you buy zone tomes for Veil Dust from the tome merchants. A mainland or frontier tome costs {GameVeilDustMerchant.BasePrice}, a frontier dungeon or dragon zone tome {GameVeilDustMerchant.HardZonePrice}, and a Summoner's Hall or Darkness Falls tome {GameVeilDustMerchant.EpicZonePrice}.",
                EStandingBonus.AutoTrinket => "Unlocks /autotrinket, which turns the cloth, leather, metal and wood you have salvaged straight into trinkets worth more than the raw materials, using the largest recipe your secondary craft can reach.",
                EStandingBonus.NeverWasteADrop => "When you die to the enemy in RvR and release, any potion buff with more than five minutes left on it is still running when you arrive at your release point instead of being lost with the rest. Being resurrected instead, or dying to a monster or in a duel, does not count.",
                _ => $"Unlocks {GetBonusName(bonus)}."
            };
        }

        /// <summary>
        /// The size of a value with no sign and no direction, for use inside a sentence that already
        /// says whether it is an increase or a reduction. A multiplier becomes its distance from no
        /// change, so 0.75 reads as 25%.
        /// </summary>
        private static string FormatMagnitude(StandingBonusGrant grant, double value)
        {
            return grant.IsAmount
                ? Math.Abs(value).ToString("0.#")
                : (Math.Abs(value - 1.0) * 100.0).ToString("0.#") + "%";
        }

        private static string FormatStepMagnitude(StandingBonusGrant grant)
        {
            if (!grant.IsAmount)
                return (Math.Abs(grant.PerRankStep) * 100.0).ToString("0.#") + "%";

            double step = Math.Abs(grant.PerRankStep);
            string unit = GetAmountUnit(grant.Bonus, step);
            string number = step.ToString("0.#");

            return unit == null ? number : $"{number} {unit}";
        }

        /// <summary>
        /// What an amount bonus is counted in, so a growth clause reads as "1 minute per rank"
        /// rather than a bare number. Null when the sentence already names the unit.
        /// </summary>
        private static string GetAmountUnit(EStandingBonus bonus, double value)
        {
            return bonus switch
            {
                EStandingBonus.TinderboxDuration => value == 1.0 ? "minute" : "minutes",
                EStandingBonus.WeaponProcChance or EStandingBonus.ArmorProcChance or EStandingBonus.MasterpieceChance or EStandingBonus.KeepPorting
                    => value == 1.0 ? "percentage point" : "percentage points",
                _ => null
            };
        }

        /// <summary>Renders a value in the unit its bonus is counted in, signed, for compact labels.</summary>
        public static string FormatValue(StandingBonusGrant grant, double value)
        {
            if (!grant.IsAmount)
                return ((value - 1.0) * 100.0).ToString("+0.#;-0.#;0") + "%";

            return grant.Bonus switch
            {
                EStandingBonus.WeaponProcChance or EStandingBonus.ArmorProcChance or EStandingBonus.MasterpieceChance => $"+{value:0.#}%",
                EStandingBonus.ResourceCarryCap => $"{value:0}",
                // A threshold, not a gain, so it is shown as the figure itself with no sign.
                EStandingBonus.KeepPorting => $"{value:0.#}%",
                EStandingBonus.FirstKillBonus => $"+{value:0.#}x",
                EStandingBonus.TinderboxDuration => $"+{value:0.#} min",
                _ => $"+{value:0.#}"
            };
        }

        /// <summary>
        /// True for bonuses that are simply on or off. Their magnitude is always 1.0, which keeps a
        /// single double array able to answer both kinds of question.
        /// </summary>
        public static bool IsSwitchBonus(EStandingBonus bonus)
        {
            return bonus is EStandingBonus.GlowExtraction
                or EStandingBonus.Title
                or EStandingBonus.SkinExtraction
                or EStandingBonus.RestedIncrease
                or EStandingBonus.AccountVault
                or EStandingBonus.StandingChannel
                or EStandingBonus.NeverWasteADrop
                or EStandingBonus.SummonNpc
                or EStandingBonus.TomeMerchant
                or EStandingBonus.TBD
                or EStandingBonus.AutoTrinket
                or EStandingBonus.UnlockStatRespec;
        }
    }
}
