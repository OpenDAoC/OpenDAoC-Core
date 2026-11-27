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

        // Granted by the realm oath, not a standing rank.
        /// <summary>The realm oath grants the loyalist chat channel and forum standing group, without a rank requirement.</summary>
        StandingChannel = 12,

        // Rank 8
        /// <summary>Rank 8 unlock for royal cosmetic purchases from the standing merchant.</summary>
        RoyalRealmCosmetics = 35,
        /// <summary>Lets the player start and vote for the realm's RvR objective.</summary>
        RvrObjective = 13,
        /// <summary>Lets the player start and vote for the realm's PvE objective.</summary>
        PveObjective = 25,
        /// <summary>Lets the player build a repertoire of skins and glows at a keep and apply them to items reforging there.</summary>
        ExtractionCrafter = 29,

        // Rank 7
        /// <summary>Opens the second page of the account vault (automatic rank 7).</summary>
        AccountVault = 8,
        /// <summary>Lets a crafter cut the appearance or the glow off an item they own into a tradeable pattern.</summary>
        SkinGlowExtraction = 6,
        /// <summary>Doubles the size of the rested buffer the player can hold.</summary>
        RestedIncrease = 7,
        /// <summary>Shares part of the realm points a player kill pays with another of your characters.</summary>
        RealmPointSharing = 2,

        // Rank 6
        /// <summary>Unlocks buying from the realm standing merchants for Veil Dust (automatic rank 6).</summary>
        StandingMerchant = 16,
        /// <summary>Percentage points added to the chance a craft comes out a masterpiece.</summary>
        MasterpieceChance = 10,
        /// <summary>Multiplier on how long a keep reforge takes; below 1.0 is faster.</summary>
        ReforgeDuration = 26,
        /// <summary>Choice of home keep to reinforce, a portal keep release, and a porter home.</summary>
        FrontierMobility = 5,

        // Rank 5
        /// <summary>Instant logout and free teleports at home, and a faster rested fill there.</summary>
        HomeTurf = 20,
        /// <summary>Unlocks the summon spells for a merchant, a vault keeper and an account vault keeper.</summary>
        SummonNpc = 14,
        /// <summary>Multiplier on the chance a monster drops gear, seals, alchemy ingredients or remains trophies.</summary>
        DropChance = 15,
        /// <summary>Unlocks /mark, which reports a larger enemy group to the realm and pays when it is thinned.</summary>
        MarkEnemy = 1,

        // Rank 4
        /// <summary>Potion buffs with over five minutes left survive releasing from an RvR death.</summary>
        NeverWasteADrop = 9,
        /// <summary>Unlocks /autotrinket, which turns salvaged materials into trinkets automatically.</summary>
        AutoTrinket = 18,
        /// <summary>Step unlock: each step opens another set of world bosses to /bosscheck.</summary>
        BossCheck = 19,
        /// <summary>Holds back a scout or supply capture announcement, quickens a sworn group's scout post capture, and grants a remote scout report per capture.</summary>
        Bannerlord = 3,

        // Rank 3
        /// <summary>Unlocks /customise, which resets the stats the character was created with.</summary>
        UnlockStatRespec = 33,
        /// <summary>Total frontier resources of each kind the player may carry, as an absolute count.</summary>
        ResourceCarryCap = 22,
        /// <summary>Extra multiples added to the First Kill experience bonus.</summary>
        FirstKillBonus = 23,
        /// <summary>First Kill rewards for an enemy player, and a multiplier on realm points from player kills.</summary>
        RvRFirstKill = 17,

        // Rank 2
        /// <summary>Step unlock: the first step opens /spec with two saved specs, the second a third.</summary>
        UnlockSpecSwap = 28,
        /// <summary>Lets a daily rotation quest be completed twice in a rotation window instead of once.</summary>
        DoubleDailies = 4,
        /// <summary>Step unlock: each step widens how far a merchant may be and still sell to the crafting window.</summary>
        CraftBuyDistance = 34,
        /// <summary>Extra minutes the campfire rest buff lasts once the player walks away from the fire.</summary>
        TinderboxDuration = 27,

        // Rank 1
        /// <summary>Step unlock: a paid horse route is ridden 25% faster, then 50% faster.</summary>
        HorseRouteSpeed = 24,
        /// <summary>Multiplier on crafting speed.</summary>
        CraftingSpeed = 30,
        /// <summary>Multiplier on kill experience for the player and everyone sharing the kill.</summary>
        GroupExperienceGain = 31,
        /// <summary>Multiplier on how fast a ram swings and a keep structure is repaired.</summary>
        SiegeMaster = 11,

        // 21 and 32 are retired. 21 was the enemy examine step unlock and 32 a /buff unlock, both
        // dropped as bonuses. Both are free to reuse because they were retired while the ladder was
        // in beta, before any player held them for keeps. An id is only ever reusable on that
        // condition: a bonus is granted purely from the (rank, bonus id) pairs stored in
        // DBRealmStandingChoice, so a stale row for a retired id would silently grant whoever once
        // picked it whatever bonus takes the id next. Confirm no choice row references an id before
        // reusing it.
        //
        // The titles are a case of their own: 4 used to be a title unlock and now belongs to
        // DoubleDailies, because an oath opens the titles and a rank widens them, which
        // RealmStandingTitles does off the standing state itself. The ladder never had to carry a
        // bonus for them.
        //
        // Ids 1, 2, 3, 4, 5, 11, 13, 25 and 29 were retired earlier and have since been taken by the
        // bonuses above. Every one of them sits at a different rank from the bonus that gave it up,
        // so a stale row could not match the new bonus even if one existed: a choice is looked up by
        // the pair, not by the id alone.
        //
        // 9 was the charge value bonus and now belongs to NeverWasteADrop, 6 was skin extraction
        // alone before glow extraction was folded into it, 15 was the other drop chance bonus
        // before gear drops were folded into it as DropChance, 16 was the tome merchant unlock
        // before it widened into StandingMerchant, 17 was the player kill realm point multiplier
        // now called RvRFirstKill, and 20 was the rank 4 stub now named HomeTurf. Those are the
        // deliberate exceptions: each replaced a bonus the player would have picked in its place.


        /// <summary>Sentinel used to size the per realm bonus lookup arrays.</summary>
        Count = 36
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
                    // 15% at the rank it is taken, and 5% a rank on top of that while sworn, so a
                    // sworn holder reaches half again as fast at the top of the ladder.
                    StandingBonusGrant.Scaling(EStandingBonus.SiegeMaster, 1.15, 0.05, maxValue: 1.50),
                    StandingBonusGrant.Scaling(EStandingBonus.CraftingSpeed, 1.15, 0.05, maxValue: 1.50),
                    StandingBonusGrant.Scaling(EStandingBonus.GroupExperienceGain, 1.10, 0.02, maxValue: 1.24)
                }),

            new StandingRankDefinition(2, "II", 130,
                // Two saved specs at the rank it is granted, a third from rank 5.
                new[] { StandingBonusGrant.Tiered(EStandingBonus.UnlockSpecSwap, 2, 5) },
                new[]
                {
                    StandingBonusGrant.Switch(EStandingBonus.DoubleDailies),
                    // Any range in a capital city, and 1000 further everywhere else once sworn.
                    StandingBonusGrant.Tiered(EStandingBonus.CraftBuyDistance, 2),
                    StandingBonusGrant.Amount(EStandingBonus.TinderboxDuration, 7, perRankStep: 3, maxAmount: 25)
                }),

            new StandingRankDefinition(3, "III", 230,
                new[] { StandingBonusGrant.Switch(EStandingBonus.UnlockStatRespec) },
                new[]
                {
                    StandingBonusGrant.Flat(EStandingBonus.RvRFirstKill, 1.05),
                    // An absolute cap, not a delta: the player may carry this many of each resource.
                    StandingBonusGrant.Amount(EStandingBonus.ResourceCarryCap, 20),
                    StandingBonusGrant.Amount(EStandingBonus.FirstKillBonus, 2)
                }),

            new StandingRankDefinition(4, "IV", 340,
                new[] { StandingBonusGrant.Switch(EStandingBonus.NeverWasteADrop) },
                new[]
                {
                    StandingBonusGrant.Switch(EStandingBonus.Bannerlord),
                    StandingBonusGrant.Switch(EStandingBonus.AutoTrinket),
                    // The dragons at the rank it is taken, Darkness Falls at 6, Summoner's Hall at 8.
                    StandingBonusGrant.Tiered(EStandingBonus.BossCheck, 4, 6, 8)
                    
                }),

            new StandingRankDefinition(5, "V", 460,
                // 10% at the rank it is granted, 5% a rank on top, reaching 25% at the top rank.
                new[] { StandingBonusGrant.Scaling(EStandingBonus.HomeTurf, 1.10, 0.05, maxValue: 1.25) },
                new[]
                {
                    StandingBonusGrant.Switch(EStandingBonus.MarkEnemy),
                    StandingBonusGrant.Switch(EStandingBonus.SummonNpc),
                    // A share of the chance the drop already had, so it lifts a rare drop and a
                    // common one by the same proportion.
                    StandingBonusGrant.Flat(EStandingBonus.DropChance, 1.25)
                    
                }),

            new StandingRankDefinition(6, "VI", 590,
                new[] { StandingBonusGrant.Switch(EStandingBonus.StandingMerchant) },
                new[]
                {
                    StandingBonusGrant.Switch(EStandingBonus.FrontierMobility),
                    // Percentage points on top of the base masterpiece chance.
                    StandingBonusGrant.Amount(EStandingBonus.MasterpieceChance, 3),
                    StandingBonusGrant.Flat(EStandingBonus.ReforgeDuration, 0.50)
                    
                }),

            new StandingRankDefinition(7, "VII", 740,
                new[] { StandingBonusGrant.Switch(EStandingBonus.AccountVault) },
                new[]
                {
                    StandingBonusGrant.Switch(EStandingBonus.RealmPointSharing),
                    StandingBonusGrant.Switch(EStandingBonus.SkinGlowExtraction),
                    StandingBonusGrant.Switch(EStandingBonus.RestedIncrease)
                }),

            new StandingRankDefinition(8, "VIII", 900,
                new[] { StandingBonusGrant.Switch(EStandingBonus.RoyalRealmCosmetics) },
                new[]
                {
                    StandingBonusGrant.Switch(EStandingBonus.RvrObjective),
                    StandingBonusGrant.Switch(EStandingBonus.ExtractionCrafter),
                    StandingBonusGrant.Switch(EStandingBonus.PveObjective)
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
        /// above; nothing else has to change, and no other number is duplicated here. Off for launch.
        /// </summary>
        public const bool BetaRankPacing = false;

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
                EStandingBonus.SkinGlowExtraction => "Skin and Glow Extraction",
                EStandingBonus.RealmPointSharing => "Realm Point Sharing",
                EStandingBonus.RestedIncrease => "Rested Value Bonus",
                EStandingBonus.AccountVault => "Extra Account Vault",
                EStandingBonus.NeverWasteADrop => "Never Waste a Drop",
                EStandingBonus.MasterpieceChance => "Masterpiece Chance",
                EStandingBonus.StandingChannel => "Loyalist Chat",
                EStandingBonus.RoyalRealmCosmetics => "Royal Realm Cosmetics",
                EStandingBonus.SummonNpc => "Summon NPC",
                EStandingBonus.DropChance => "Drop Chance",
                EStandingBonus.StandingMerchant => "Standing Merchant",
                EStandingBonus.RvRFirstKill => "RvR First Kill",
                EStandingBonus.AutoTrinket => "Auto Trinket",
                EStandingBonus.BossCheck => "Boss Check",
                EStandingBonus.HomeTurf => "Home Turf",
                EStandingBonus.MarkEnemy => "Mark Enemy",
                EStandingBonus.Bannerlord => "Bannerlord",
                EStandingBonus.FrontierMobility => "Frontier Mobility",
                EStandingBonus.SiegeMaster => "Siege Master",
                EStandingBonus.DoubleDailies => "Double Dailies",
                EStandingBonus.RvrObjective => "RvR Objective",
                EStandingBonus.PveObjective => "PvE Objective",
                EStandingBonus.ExtractionCrafter => "Extraction Crafter",
                EStandingBonus.ResourceCarryCap => "Frontier Resource Cap",
                EStandingBonus.FirstKillBonus => "First Kill Bonus",
                EStandingBonus.HorseRouteSpeed => "Horse Route Speed",
                EStandingBonus.ReforgeDuration => "Reforge Duration",
                EStandingBonus.CraftBuyDistance => "Craft Buy Distance",
                EStandingBonus.TinderboxDuration => "Campfire Buff",
                EStandingBonus.UnlockSpecSwap => "Spec Swap Unlock",
                EStandingBonus.UnlockStatRespec => "Stat Respec",
                EStandingBonus.CraftingSpeed => "Crafting Speed",
                EStandingBonus.GroupExperienceGain => "Kill XP Gain",
                _ => bonus.ToString()
            };
        }

        /// <summary>
        /// Whether the bonus actually does something yet. The rest are declared so the catalog and
        /// the launcher can show the whole ladder, but nothing reads them.
        /// </summary>
        public static bool IsImplemented(EStandingBonus bonus)
        {
            return bonus is EStandingBonus.SkinGlowExtraction
                or EStandingBonus.RealmPointSharing
                or EStandingBonus.NeverWasteADrop
                or EStandingBonus.DoubleDailies
                or EStandingBonus.BossCheck
                or EStandingBonus.MasterpieceChance
                or EStandingBonus.StandingChannel
                or EStandingBonus.RoyalRealmCosmetics
                or EStandingBonus.RvRFirstKill
                or EStandingBonus.StandingMerchant
                or EStandingBonus.ResourceCarryCap
                or EStandingBonus.FirstKillBonus
                or EStandingBonus.HorseRouteSpeed
                or EStandingBonus.ReforgeDuration
                or EStandingBonus.CraftBuyDistance
                or EStandingBonus.TinderboxDuration
                or EStandingBonus.UnlockSpecSwap
                or EStandingBonus.UnlockStatRespec
                or EStandingBonus.RestedIncrease
                or EStandingBonus.AccountVault
                or EStandingBonus.FrontierMobility
                or EStandingBonus.HomeTurf
                or EStandingBonus.SiegeMaster
                or EStandingBonus.CraftingSpeed
                or EStandingBonus.GroupExperienceGain
                or EStandingBonus.DropChance
                or EStandingBonus.SummonNpc
                or EStandingBonus.AutoTrinket
                or EStandingBonus.Bannerlord
                or EStandingBonus.MarkEnemy
                or EStandingBonus.RvrObjective
                or EStandingBonus.PveObjective
                or EStandingBonus.ExtractionCrafter;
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
            // A bonus that does nothing yet has no magnitude worth printing, whatever shape its
            // placeholder grant was declared as.
            if (grant.IsTiered || IsSwitchBonus(grant.Bonus) || !IsImplemented(grant.Bonus))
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
            return BuildSentence(grant, grant.BaseValue, asCatalogOffer: true, stillGrowing: grant.IsScaling, relicFactor: 1.0);
        }

        /// <summary>
        /// A full sentence describing what a grant is actually worth to a player who took it at
        /// <paramref name="grantRank"/> and now holds <paramref name="currentRank"/>, in a realm
        /// whose relics make standing bonuses worth <paramref name="relicFactor"/>.
        /// </summary>
        public static string DescribeGrantAtRank(StandingBonusGrant grant, int grantRank, int currentRank, double relicFactor)
        {
            if (grant.IsTiered)
                return AppendRelicNote(DescribeTier(grant, grant.GetTierAtRank(currentRank)), grant.Bonus, relicFactor);

            // Whether the grant has climbed to its ceiling is a question about the ladder, so it is
            // asked of the value before the relics move it.
            double ladderValue = grant.GetValueAtRank(grantRank, currentRank);
            bool stillGrowing = grant.IsScaling && (grant.MaxValue <= 0.0 || ladderValue != grant.MaxValue);
            double value = GetRelicScaledValue(grant: grant, value: ladderValue, relicFactor: relicFactor);

            return BuildSentence(grant, value, asCatalogOffer: false, stillGrowing: stillGrowing, relicFactor: relicFactor);
        }

        private static string BuildSentence(StandingBonusGrant grant, double value, bool asCatalogOffer, bool stillGrowing, double relicFactor)
        {
            if (grant.IsTiered)
                return DescribeTier(grant, 1);

            if (!IsImplemented(grant.Bonus))
                return $"{GetBonusName(grant.Bonus)}. This bonus is not active yet.";

            if (IsSwitchBonus(grant.Bonus))
                return AppendRelicNote(GetUnlockSentence(grant.Bonus, relicFactor), grant.Bonus, relicFactor);

            string sentence = string.Format(GetEffectTemplate(grant.Bonus), FormatMagnitude(grant, value));

            if (stillGrowing)
            {
                if (asCatalogOffer)
                    sentence += $", plus {FormatStepMagnitude(grant)} per additional rank{DescribeCeiling(grant)}";
                else
                    sentence += $". It grows {FormatStepMagnitude(grant)} per rank{DescribeCeiling(grant)}";
            }

            sentence += ".";

            string caveat = GetCaveat(grant.Bonus, relicFactor);

            if (caveat != null)
                sentence = $"{sentence} {caveat}";

            return AppendRelicNote(sentence, grant.Bonus, relicFactor);
        }

        /// <summary>
        /// Every bonus a realm's relics change, in the words a player reads. The catalog offer is
        /// always written at the normal state, and a held bonus is written as the realm's relics make
        /// it, with this line to say why the numbers differ from the ladder.
        /// </summary>
        public static bool IsRelicAffected(EStandingBonus bonus)
        {
            return IsRelicScaled(bonus)
                || bonus is EStandingBonus.ResourceCarryCap
                    or EStandingBonus.RestedIncrease
                    or EStandingBonus.CraftBuyDistance
                    or EStandingBonus.RealmPointSharing
                    or EStandingBonus.MarkEnemy
                    or EStandingBonus.RvrObjective
                    or EStandingBonus.PveObjective;
        }

        private static string AppendRelicNote(string sentence, EStandingBonus bonus, double relicFactor)
        {
            if (!IsRelicAffected(bonus) || Math.Abs(relicFactor - 1.0) < 1e-9)
                return sentence;

            string direction = relicFactor > 1.0 ? "stronger" : "weaker";
            return $"{sentence} Your realm's relics currently make this {Math.Abs(relicFactor - 1.0) * 100.0:0.#}% {direction}.";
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
        /// crafting window for a holder of <see cref="EStandingBonus.CraftBuyDistance"/>. The distance
        /// jumps on the oath rather than on a rank, so it lives here rather than in a grant value,
        /// and the realm's relics scale it like any other amount.
        /// </summary>
        public static int GetCraftBuyDistanceBonus(bool isSworn, double relicFactor)
        {
            return isSworn ? (int) RelicBonusPolicy.ScaleAmount(value: CraftBuyDistanceSwornBonus, factor: relicFactor) : 0;
        }

        private const int CraftBuyDistanceSwornBonus = 1000;

        /// <summary>
        /// Whether the realm's relics scale the magnitude <see cref="RealmStandingBonusMgr.IsEligibleFor(GamePlayer, EStandingBonus, out double)"/>
        /// reports for this bonus. Switches and step unlocks carry no magnitude to scale. The frontier
        /// resource cap scales only the part above the base cap, the rested pool, craft buy distance,
        /// the realm point sharing cost, the mark enemy reward and the objective rewards are scaled
        /// where they are paid, and horse route speed is deliberately left alone.
        /// </summary>
        public static bool IsRelicScaled(EStandingBonus bonus)
        {
            return bonus is EStandingBonus.SiegeMaster
                or EStandingBonus.CraftingSpeed
                or EStandingBonus.GroupExperienceGain
                or EStandingBonus.TinderboxDuration
                or EStandingBonus.FirstKillBonus
                or EStandingBonus.RvRFirstKill
                or EStandingBonus.MasterpieceChance
                or EStandingBonus.ReforgeDuration
                or EStandingBonus.HomeTurf
                or EStandingBonus.DropChance;
        }

        /// <summary>A grant's value as the realm's relics make it, unchanged for a bonus relics do not scale.</summary>
        public static double GetRelicScaledValue(StandingBonusGrant grant, double value, double relicFactor)
        {
            return IsRelicScaled(grant.Bonus)
                ? RealmStandingBonusMgr.ApplyRelicFactor(value: value, isAmount: grant.IsAmount, factor: relicFactor)
                : value;
        }

        /// <summary>
        /// What a step unlock does at the step it has reached. A step unlock changes what a system
        /// says or shows rather than moving a number, so each one needs its own wording. Null falls
        /// back to the generic step sentence.
        /// </summary>
        private static string GetTierSentence(EStandingBonus bonus, int tier)
        {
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
                return "Lets the crafting window buy materials from any merchant in a capital city. "
                    + "Once you are sworn it also reaches merchants 1000 further away everywhere else.";
            }

            return null;
        }

        /// <summary>The core effect, with a single placeholder for the magnitude.</summary>
        private static string GetEffectTemplate(EStandingBonus bonus)
        {
            return bonus switch
            {
                EStandingBonus.MasterpieceChance => "Increases your chance to craft a masterpiece by {0} percentage points",
                EStandingBonus.RvRFirstKill => "Increases the realm points you earn from player kills by {0} while you are sworn",
                EStandingBonus.ResourceCarryCap => "Lets you carry {0} of each frontier resource at a time",
                EStandingBonus.FirstKillBonus => "Increases the First Kill experience bonus by {0}x",
                EStandingBonus.ReforgeDuration => "Reduces the time a keep reforge takes by {0}",
                EStandingBonus.TinderboxDuration => "Makes the campfire rest buff last {0} minutes longer after you leave the fire",
                EStandingBonus.CraftingSpeed => "Increases your crafting speed by {0}",
                EStandingBonus.SiegeMaster => "Increases siege ram swing speed and keep structure repair speed by {0}",
                EStandingBonus.HomeTurf => "Fills your rested pool {0} faster for time spent logged out in one of your realm's towns or its capital",
                EStandingBonus.GroupExperienceGain => "Increases kill experience for you and everyone sharing the kill by {0}",
                EStandingBonus.DropChance => "Increases the chance a monster drops gear, seals, alchemy ingredients or remains by {0} (multiplicatively)",
                _ => GetBonusName(bonus) + " {0}"
            };
        }

        /// <summary>An extra sentence for a bonus whose rules are not obvious from the effect alone.</summary>
        private static string GetCaveat(EStandingBonus bonus, double relicFactor)
        {
            return bonus switch
            {
                EStandingBonus.ResourceCarryCap => "The base limit is 10. Veil Dust is not limited.",
                EStandingBonus.HomeTurf => "It also lets you log out instantly in any of them, where others wait out the timer, and realm teleporters are free.",
                EStandingBonus.SiegeMaster => $"Each repair also gives you {SiegeMasterPolicy.RepairContributionPoints} additional contribution point.",
                EStandingBonus.GroupExperienceGain => $"It applies whether you are solo or grouped, and if several people sharing a kill have it, only the strongest applies. A shared kill pays a further {RealmStandingBonusMgr.NewcomerExperienceBonus * 100.0:0.#}% when anyone sharing it has yet to bring a character to level 50 on any realm.",
                EStandingBonus.RvRFirstKill => $"The first time you kill a particular enemy it pays a First Kill bonus instead: the experience a monster of their level would pay, and {(RvRFirstKillPolicy.GetFirstKillRealmPointMultiplier(relicFactor) - 1.0) * 100.0:0.#}% more realm points, sworn or not. Realm points from every other source are unaffected.",
                EStandingBonus.DropChance => $"It is a share of the chance the drop already had, so a rare drop gains as much proportionally as a common one. A seal, alchemy ingredient or remains trophy is never carried past {DropChancePolicy.MaximumBoostedChance:0.#}%, and one already likelier than that is unaffected. Gear drops are not raised on monsters of level 5 and below, and a named monster whose drop is already certain gains nothing. If several people who share the kill have it, only the strongest applies.",
                _ => null
            };
        }

        private static string GetUnlockSentence(EStandingBonus bonus, double relicFactor)
        {
            return bonus switch
            {
                EStandingBonus.StandingChannel => "Swearing loyalty unlocks /loyalist and the matching realm group on the forums. Forsaking your oath removes access.",
                EStandingBonus.FrontierMobility => "Lets the relic keep teleporter send you to any home keep that stands behind the exposed one rather than only to the front, sends you to your realm's portal keep when you release from a death in an enemy frontier, and lets the porter at that portal keep send you home at once instead of at the next ceremony. While you are anywhere in a frontier, everyone in your group shares these with you. A keep under siege is no more open to you than it is to anyone else.",
                EStandingBonus.UnlockStatRespec => "Unlocks /customize, which reopens the stat window in a capital city so you can redistribute the points your character was created with. Each stat respec costs 1000 gold.",
                EStandingBonus.AccountVault => "Opens the second page of your account vault, doubling what it holds. Should you ever give this bonus up, you will be able to remove things from that vault, but not add things in again.",
                EStandingBonus.SkinGlowExtraction => "Lets you cut the appearance off an item into a pattern anyone of its realm and class can trade for and use, or the glow off a weapon or shield into one anyone can use. The item must first be primed at a keep and worn in battle until it is fully charged. An appearance needs 1000 in the craft that makes the item, a glow 1000 in Spellcrafting or Alchemy.",
                EStandingBonus.RestedIncrease => $"Makes the rested buffer you can hold {RestedExperienceUtil.GetRestedIncreaseMultiplier(relicFactor):0.#} times the usual size, so a full pool is worth that much more. It fills at the same rate, so filling it takes {RestedExperienceUtil.GetRestedIncreaseMultiplier(relicFactor):0.#} weeks away rather than one.",
                EStandingBonus.SummonNpc => "Unlocks a Realm Standing spell line carrying three summons: a merchant, a vault keeper and an account vault keeper. Each one answers for five minutes, none of them can be called while you are in combat, and all three share a one hour timer.",
                EStandingBonus.RoyalRealmCosmetics => "Allows you to purchase royal realm cosmetic skins from the Realm Standing merchant as they become available.",
                EStandingBonus.StandingMerchant => "Lets you buy zone tomes, tinderboxes, respec stones and more for Veil Dust from the standing merchants.",
                EStandingBonus.DoubleDailies => "Lets you complete each of your daily quests twice in a day rather than once. Both the solo daily and the group daily can be taken again from the same giver once you have turned the first one in, and the second run pays exactly what the first did. The allowance goes back to one of each at the daily rotation.",
                EStandingBonus.AutoTrinket => "Unlocks /autotrinket, which turns the cloth, leather, metal and wood you have salvaged straight into trinkets worth more than the raw materials, using the largest recipe your secondary craft can reach.",
                EStandingBonus.RealmPointSharing => $"Unlocks /rpshare, which names one of your own characters of this realm to share with. Every character on the account playing this realm then keeps {RealmPointSharingPolicy.GetKeptShare(relicFactor) * 100.0:0.#}% of the realm points an enemy player kill pays them, sets {RealmPointSharingPolicy.TargetShare * 100.0:0.#}% aside for the character you named, and loses the last {RealmPointSharingPolicy.GetCostShare(relicFactor) * 100.0:0.#}% as the price of sharing. Only realm points from enemy player kills are shared: keeps, siege, quests and everything else pay you in full, as do the kills of the character you are sharing with. What is set aside is collected the next time you play that character.",
                EStandingBonus.Bannerlord => $"Holds back word of a scout post or supply camp you take: the announcement to the region and the map both wait {BannerlordPolicy.AnnouncementDelayMilliseconds / 1000} seconds, so the enemy hears about it late. Anyone standing at it sees your banner go up at once. While you are sworn, a scout post falls {(int) (BannerlordPolicy.SwornCaptureSpeedBonus * 100.0)}% quicker for everyone taking it with you, so long as you are standing there yourself. It also adds a Realm Standing spell that calls on the last scout post you helped take for one scouting report from anywhere in its zone, so long as it is still held from that capture. The spell takes three seconds to cast, or none while you are sworn.",
                EStandingBonus.NeverWasteADrop => "Your potions last 30 minutes instead of 20. Your max potion time goes up to 60 minutes. If you are sworn, when you die to the enemy in RvR and release, any potion buff with more than 10 minutes left on it will be restored. Being resurrected, dying to a monster or via a duel does not count.",
                EStandingBonus.MarkEnemy => $"Unlocks /mark, which reports the enemy player you have targeted to your realm when their group is larger than yours: everyone of your realm in the zone is told where it was sighted, and the whole realm sees which polygon the group was in on the map for {MarkEnemyPolicy.DurationMinutes} minutes.  Neither group may be in combat. When any of your realm next earns realm points killing one of that group, everyone who marked it collects {MarkEnemyPolicy.GetRealmPointReward(relicFactor)} realm points. Should another realm make that kill first, the mark is lost.",
                EStandingBonus.RvrObjective => DescribeRvrObjective(relicFactor),
                EStandingBonus.PveObjective => DescribePveObjective(relicFactor),
                EStandingBonus.ExtractionCrafter => $"Lets you hand any extracted skin or any glow pattern to a keep lord of your realm where it is stored forever. While an item reforges at that keep, you may apply a look from that those patterns onto it for {KeepReforgeAppearanceService.ApplicationResourceCost} of each frontier resource and {KeepReforgeAppearanceService.ApplicationResourceCost} {KeepReforgeService.VeilDustName}, once for a skin and once for a glow. You can do this on your own items, or onto another player's when they have asked for it and named you. A glow pattern opens its whole family of glows.",
                _ =>$"Unlocks {GetBonusName(bonus)}."
            };
        }

        private static string DescribeRvrObjective(double relicFactor)
        {
            RealmObjectiveCategorySettings rvr = RealmObjectivePolicy.RvR;

            return $"Lets you choose your realm's RvR objective from the Objectives tab of this window: a keep, the homeland, Darkness Falls or a relic, which stands for {rvr.Duration.TotalHours:0.#} hours or until it is won. "
                + "When none is running you may start one at once. While one runs you may vote for what follows it, and only you can see your vote. "
                + $"Everyone of your realm who takes part is rewarded if it is won, with up to {RelicBonusPolicy.ScaleReward(amount: rvr.RealmPoints, factor: relicFactor):N0} realm points, {RelicBonusPolicy.ScaleReward(amount: rvr.BountyPoints, factor: relicFactor):N0} bounty points, {RelicBonusPolicy.ScaleReward(amount: rvr.Money, factor: relicFactor) / Money.GetMoney(0, 0, 1, 0, 0):N0} gold and {rvr.ExperienceBubbles * relicFactor:0.#} bubbles of experience depending on the objective, "
                + $"{(RealmObjectivePolicy.SwornMultiplier - 1.0) * 100.0:0.#}% more while sworn. Whoever called for or voted for it earns {(RealmObjectivePolicy.SponsorMultiplier - 1.0) * 100.0:0.#}% more for taking part, "
                + $"or {RealmObjectivePolicy.AbsentSponsorShare * 100.0:0.#}% of its value without. Each account is rewarded once per objective, on the first of its characters to take part, "
                + $"and an account that earned realm points for another realm in the last {RvrObjectiveRealmLockout.Window.TotalHours:0} hours cannot take part until those hours have passed.";
        }

        private static string DescribePveObjective(double relicFactor)
        {
            RealmObjectiveCategorySettings pve = RealmObjectivePolicy.PvE;

            return $"Lets you choose your realm's PvE objective from the Objectives tab of this window, which stands for {pve.Duration.TotalHours:0.#} hours. "
                + "A clear, of a low level dungeon, your realm's epic zone, Doden's Gruva, Hall of the Corrupt or Marfach Caverns, rewards everyone who shares in killing every named it lists, when its time runs out. "
                + "A low level dungeon downlevels everyone of your realm inside to its level once a fifteen minute grace period has passed. "
                + "A kill, of the Summoners, the High Lords, Beliathan, the Princes, Legion or your realm's dragon, rewards everyone who shares in any of its kills the moment the last one falls. "
                + "When none is running you may start one at once. While one runs you may vote for what follows it, and only you can see your vote. "
                + $"Rewards run up to {RelicBonusPolicy.ScaleReward(amount: pve.Money, factor: relicFactor) / Money.GetMoney(0, 0, 1, 0, 0):N0} gold, {pve.ExperienceBubbles * relicFactor:0.#} bubbles of experience and a reward item depending on the objective, "
                + $"{(RealmObjectivePolicy.SwornMultiplier - 1.0) * 100.0:0.#}% more while sworn. Whoever called for or voted for it earns {(RealmObjectivePolicy.SponsorMultiplier - 1.0) * 100.0:0.#}% more for taking part, "
                + $"or {RealmObjectivePolicy.AbsentSponsorShare * 100.0:0.#}% of its value without. Each account is rewarded once per objective, on the first of its characters to take part.";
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
                EStandingBonus.MasterpieceChance => value == 1.0 ? "percentage point" : "percentage points",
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
                EStandingBonus.MasterpieceChance => $"+{value:0.#}%",
                EStandingBonus.ResourceCarryCap => $"{value:0}",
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
            return bonus is EStandingBonus.SkinGlowExtraction
                or EStandingBonus.RealmPointSharing
                or EStandingBonus.RestedIncrease
                or EStandingBonus.DoubleDailies
                or EStandingBonus.AccountVault
                or EStandingBonus.StandingChannel
                or EStandingBonus.RoyalRealmCosmetics
                or EStandingBonus.NeverWasteADrop
                or EStandingBonus.SummonNpc
                or EStandingBonus.StandingMerchant
                or EStandingBonus.AutoTrinket
                or EStandingBonus.UnlockStatRespec
                or EStandingBonus.FrontierMobility
                or EStandingBonus.Bannerlord
                or EStandingBonus.MarkEnemy
                or EStandingBonus.RvrObjective
                or EStandingBonus.PveObjective
                or EStandingBonus.ExtractionCrafter;
        }
    }
}
