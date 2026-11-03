using System;
using System.Collections.Generic;

namespace DOL.GS
{
    /// <summary>
    /// Which family an objective belongs to. Each realm runs at most one objective of each category
    /// at a time, and a vote is cast within a category by holders of that category's standing bonus.
    /// Never renumber: the value is persisted.
    /// </summary>
    public enum ERealmObjectiveCategory : byte
    {
        None = 0,
        RvR = 1,
        PvE = 2
    }

    /// <summary>Every kind of objective a realm can pursue. Never renumber: the value is persisted.</summary>
    public enum ERealmObjectiveKind
    {
        None = 0,
        TakeKeep = 1,
        RetakeHomeRealm = 2,
        TakeDarknessFalls = 3,
        CaptureEnemyRelic = 4,
        RestoreHomeRelic = 5,

        /// <summary>Kill every named of a low level dungeon. Target is the dungeon's zone id.</summary>
        ClearDungeon = 6,
        /// <summary>Kill every boss of a realm's epic zone. Target is the zone id.</summary>
        ClearEpicZone = 7,
        /// <summary>Kill every named of Doden's Gruva, Hall of the Corrupt or Marfach Caverns. Target is the zone id.</summary>
        ClearBossDungeon = 8,
        KillSummoners = 9,
        KillHighLords = 10,
        KillBeliathan = 11,
        KillPrinces = 12,
        KillLegion = 13,
        /// <summary>Kill the realm's own dragon. Target is the realm.</summary>
        KillDragon = 14
    }

    /// <summary>When an objective settles its rewards.</summary>
    public enum ERealmObjectiveSettlement
    {
        /// <summary>The moment it is won, which also ends it early.</summary>
        OnWin,
        /// <summary>Only when its time runs out, paying everyone who qualified along the way.</summary>
        AtExpiry
    }

    /// <summary>Where an objective row stands. Never renumber: the value is persisted.</summary>
    public enum ERealmObjectiveStatus : byte
    {
        Active = 0,
        Completed = 1,
        Expired = 2
    }

    /// <summary>
    /// One objective as a realm can choose it: a kind, and for a kind aimed at one thing, which
    /// thing. The key is what the launcher sends back and what a vote is stored as.
    /// </summary>
    public readonly record struct RealmObjectiveOption(ERealmObjectiveKind Kind, int TargetId)
    {
        public string Key => TargetId == 0 ? Kind.ToString() : $"{Kind}:{TargetId}";

        public static bool TryParse(string key, out RealmObjectiveOption option)
        {
            option = default;

            if (string.IsNullOrWhiteSpace(key))
                return false;

            string trimmed = key.Trim();
            int separator = trimmed.IndexOf(':');
            string kindText = separator < 0 ? trimmed : trimmed.Substring(0, separator);
            int targetId = 0;

            if (separator >= 0 && !int.TryParse(trimmed.AsSpan(separator + 1), out targetId))
                return false;

            if (!Enum.TryParse(kindText, ignoreCase: true, out ERealmObjectiveKind kind) || kind is ERealmObjectiveKind.None || !Enum.IsDefined(kind))
                return false;

            option = new RealmObjectiveOption(kind, targetId);
            return true;
        }
    }

    /// <summary>What an objective in a category pays and how long it runs.</summary>
    public sealed class RealmObjectiveCategorySettings
    {
        public RealmObjectiveCategorySettings(
            ERealmObjectiveCategory category,
            EStandingBonus bonus,
            TimeSpan duration,
            long realmPoints,
            long bountyPoints,
            long money,
            double experienceBubbles,
            RealmObjectiveItemPool rewardItems = null)
        {
            Category = category;
            Bonus = bonus;
            Duration = duration;
            RealmPoints = realmPoints;
            BountyPoints = bountyPoints;
            Money = money;
            ExperienceBubbles = experienceBubbles;
            RewardItems = rewardItems;
        }

        public ERealmObjectiveCategory Category { get; }

        /// <summary>The standing bonus that lets an account vote for and start objectives of this category.</summary>
        public EStandingBonus Bonus { get; }

        public TimeSpan Duration { get; }

        /// <summary>The full reward, paid at 100% of an objective's value.</summary>
        public long RealmPoints { get; }
        public long BountyPoints { get; }
        public long Money { get; }
        public double ExperienceBubbles { get; }

        /// <summary>
        /// The items one of which a full value reward always carries. A reward worth less carries
        /// one by chance, at the same share. Null for a category that pays no item.
        /// </summary>
        public RealmObjectiveItemPool RewardItems { get; }
    }

    /// <summary>
    /// What one character is owed for one objective, before experience is sized to their level and
    /// before the item is rolled. <see cref="ItemChance"/> runs from 0 to 1.
    /// </summary>
    public readonly record struct RealmObjectiveReward(long RealmPoints, long BountyPoints, long Money, double ExperienceBubbles, double ItemChance = 0.0)
    {
        public bool IsEmpty => RealmPoints <= 0 && BountyPoints <= 0 && Money <= 0 && ExperienceBubbles <= 0.0 && ItemChance <= 0.0;
    }

    /// <summary>One option's share of the vote, for choosing what runs next.</summary>
    public readonly record struct RealmObjectiveVoteTally(RealmObjectiveOption Option, int Votes, DateTime ReachedAt);

    /// <summary>
    /// The pure rules of realm objectives: what a reward is worth and what the vote promotes. Kept
    /// free of the world and the database so it can be tested on its own.
    /// </summary>
    public static class RealmObjectivePolicy
    {
        /// <summary>Multiplier on the reward for a participant sworn to the realm.</summary>
        public const double SwornMultiplier = 1.25;

        /// <summary>Multiplier on the reward for a participant whose account called for or voted for the objective.</summary>
        public const double SponsorMultiplier = 1.10;

        /// <summary>Share of the objective's value paid to a sponsor whose account never took part.</summary>
        public const double AbsentSponsorShare = 0.25;

        public static readonly RealmObjectiveCategorySettings RvR = new(
            category: ERealmObjectiveCategory.RvR,
            bonus: EStandingBonus.RvrObjective,
            duration: TimeSpan.FromHours(12),
            realmPoints: 2500,
            bountyPoints: 1000,
            money: Money.GetMoney(0, 0, 100, 0, 0),
            experienceBubbles: 1.5);

        public static readonly RealmObjectiveCategorySettings PvE = new(
            category: ERealmObjectiveCategory.PvE,
            bonus: EStandingBonus.PveObjective,
            duration: TimeSpan.FromHours(12),
            realmPoints: 0,
            bountyPoints: 0,
            money: Money.GetMoney(0, 0, 250, 0, 0),
            experienceBubbles: 1.5,
            rewardItems: PveRewardPatterns.Pool);

        public static RealmObjectiveCategorySettings GetSettings(ERealmObjectiveCategory category)
        {
            return category switch
            {
                ERealmObjectiveCategory.RvR => RvR,
                ERealmObjectiveCategory.PvE => PvE,
                _ => null
            };
        }

        /// <summary>
        /// The reward for one account on a completed objective, or an empty reward when the account
        /// neither took part nor sponsored it. <paramref name="valueFraction"/> is the objective's
        /// share of the full reward, 0.5 for half. <paramref name="relicFactor"/> is what the
        /// realm's relics make standing rewards worth when the objective settles, 1.0 for unchanged.
        /// </summary>
        public static RealmObjectiveReward CalculateReward(
            RealmObjectiveCategorySettings settings,
            double valueFraction,
            bool participated,
            bool sponsored,
            bool sworn,
            double relicFactor)
        {
            double multiplier;

            if (participated)
            {
                multiplier = valueFraction;

                if (sworn)
                    multiplier *= SwornMultiplier;

                if (sponsored)
                    multiplier *= SponsorMultiplier;
            }
            else if (sponsored)
                multiplier = valueFraction * AbsentSponsorShare;
            else
                return default;

            // The realm's relics move what the reward pays but never the chance it carries an item.
            double paid = multiplier * relicFactor;

            return new RealmObjectiveReward(
                RealmPoints: Scale(settings.RealmPoints, paid),
                BountyPoints: Scale(settings.BountyPoints, paid),
                Money: Scale(settings.Money, paid),
                ExperienceBubbles: settings.ExperienceBubbles * paid,
                ItemChance: settings.RewardItems == null ? 0.0 : Math.Min(1.0, multiplier));
        }

        /// <summary>
        /// A low level dungeon's share of the full reward, from 33% for the fewest nameds to clear
        /// to 66% for the most, in a straight line between.
        /// </summary>
        public static double GetDungeonValue(int namedCount, int fewestNameds, int mostNameds)
        {
            const double lowest = 0.33;
            const double highest = 0.66;

            if (mostNameds <= fewestNameds)
                return lowest;

            double position = Math.Clamp((namedCount - fewestNameds) / (double) (mostNameds - fewestNameds), 0.0, 1.0);
            return lowest + (highest - lowest) * position;
        }

        /// <summary>Whether every one of <paramref name="targetCount"/> targets is marked in the mask.</summary>
        public static bool IsFullMask(long mask, int targetCount)
        {
            return targetCount > 0 && CountMask(mask) >= targetCount;
        }

        public static int CountMask(long mask)
        {
            return System.Numerics.BitOperations.PopCount((ulong) mask);
        }

        /// <summary>
        /// Rounds down, after a small allowance for binary noise so a product that is whole on paper,
        /// such as 700 x 0.1, is not floored to one less.
        /// </summary>
        public static long Scale(long amount, double multiplier)
        {
            return amount <= 0 || multiplier <= 0.0 ? 0 : (long) Math.Floor(amount * multiplier + 1e-9);
        }

        /// <summary>Experience for a share of bubbles, given what one bubble is worth at the character's level.</summary>
        public static long GetExperience(double bubbles, long oneBubble)
        {
            return bubbles <= 0.0 || oneBubble <= 0 ? 0 : (long) Math.Floor(bubbles * oneBubble + 1e-9);
        }

        /// <summary>
        /// Picks what the vote promotes: the option with the most votes among those still possible,
        /// and on a tie the one that reached its count first. Null when nothing possible was voted.
        /// </summary>
        public static RealmObjectiveOption? PickPromotion(IReadOnlyList<RealmObjectiveVoteTally> tallies, Func<RealmObjectiveOption, bool> isPossible)
        {
            RealmObjectiveVoteTally? best = null;

            for (int index = 0; index < tallies.Count; index++)
            {
                RealmObjectiveVoteTally tally = tallies[index];

                if (tally.Votes <= 0 || !isPossible(tally.Option))
                    continue;

                if (best is not RealmObjectiveVoteTally current
                    || tally.Votes > current.Votes
                    || (tally.Votes == current.Votes && tally.ReachedAt < current.ReachedAt))
                {
                    best = tally;
                }
            }

            return best?.Option;
        }

        /// <summary>
        /// Counts the votes per option. An option reaches its count when the last of its current
        /// voters cast theirs, so the latest vote time among them is when it got there.
        /// </summary>
        public static List<RealmObjectiveVoteTally> Tally(IEnumerable<(RealmObjectiveOption option, DateTime votedAt)> votes)
        {
            Dictionary<RealmObjectiveOption, (int count, DateTime reachedAt)> counts = new();

            foreach ((RealmObjectiveOption option, DateTime votedAt) in votes)
            {
                counts.TryGetValue(option, out (int count, DateTime reachedAt) entry);
                counts[option] = (entry.count + 1, votedAt > entry.reachedAt ? votedAt : entry.reachedAt);
            }

            List<RealmObjectiveVoteTally> tallies = new(counts.Count);

            foreach (KeyValuePair<RealmObjectiveOption, (int count, DateTime reachedAt)> entry in counts)
                tallies.Add(new RealmObjectiveVoteTally(entry.Key, entry.Value.count, entry.Value.reachedAt));

            return tallies;
        }
    }
}
