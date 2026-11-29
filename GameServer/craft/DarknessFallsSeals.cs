using System;
using System.Collections.Generic;

namespace DOL.GS
{
    /// <summary>
    /// One tier of Darkness Falls seal currency: the id everything else in the server speaks in,
    /// every item id that spends as that tier, and the numbers the tier carries.
    /// </summary>
    public sealed class DarknessFallsSealTier
    {
        internal DarknessFallsSealTier(
            string id,
            string displayName,
            int rank,
            int startingLevelFloor,
            int maximumLevel,
            int dropChancePercent,
            string merchantClassType,
            string[] acceptedIds)
        {
            Id = id;
            DisplayName = displayName;
            Rank = rank;
            StartingLevelFloor = startingLevelFloor;
            MaximumLevel = maximumLevel;
            DropChancePercent = dropChancePercent;
            MerchantClassType = merchantClassType;
            _acceptedIds = acceptedIds;
        }

        private readonly string[] _acceptedIds;

        /// <summary>The canonical item id. Stored on items and passed between systems.</summary>
        public string Id { get; }

        /// <summary>Plural, lower case, for a sentence: "you need 5 emerald seals".</summary>
        public string DisplayName { get; }

        /// <summary>Lowest tier first, so tiers can be ordered and compared.</summary>
        public int Rank { get; }

        /// <summary>Lowest level a recovered item of this tier may start at.</summary>
        public int StartingLevelFloor { get; }

        /// <summary>Level a recovered item of this tier tops out at.</summary>
        public int MaximumLevel { get; }

        /// <summary>Percent chance a qualifying kill yields a recovered item of this tier.</summary>
        public int DropChancePercent { get; }

        /// <summary>ClassType of the merchant that trades in this tier.</summary>
        public string MerchantClassType { get; }

        /// <summary>
        /// Every item id that spends as this tier, canonical id first. The fiery variants and the
        /// Master Daemon Seal are alternate drops of the same currency, not currencies of their own.
        /// </summary>
        public IReadOnlyList<string> AcceptedIds => _acceptedIds;

        /// <summary>
        /// The same ids as the array a currency merchant hands out. Shared rather than copied
        /// because a merchant asks for it several times per window and every caller only reads it.
        /// </summary>
        internal string[] MoneyKeys => _acceptedIds;
    }

    /// <summary>
    /// The one definition of what a Darkness Falls seal is. Before this existed the answer was
    /// spelled out in five places that had drifted apart: the enhancement service knew all seven
    /// ids, the currency merchants knew all seven, and the recovered item drop service, the seal
    /// converter and the loot bonus each knew only the three canonical ones, so a mob dropping a
    /// fiery seal or a Master Daemon Seal was treated as dropping no seal at all.
    ///
    /// Everything reads the tier table here. Ids that are not seals are answered with the same
    /// harmless defaults the individual copies used to give, so callers that pass arbitrary item
    /// ids in do not have to guard first.
    /// </summary>
    public static class DarknessFallsSeals
    {
        public const string Emerald = "EmeraldSeal";
        public const string Sapphire = "SapphireSeal";
        public const string Diamond = "DiamondSeal";

        /// <summary>What <see cref="GetDropChancePercent"/> answers for anything that is not a seal.</summary>
        public const int DefaultDropChancePercent = 10;

        private static readonly DarknessFallsSealTier[] TierTable =
        {
            new(Emerald, "emerald seals", rank: 0, startingLevelFloor: 20, maximumLevel: 36, dropChancePercent: 20,
                merchantClassType: "DOL.GS.GameEmeraldSealsMerchant",
                acceptedIds: new[] { Emerald, "FieryEmeraldSeal" }),

            new(Sapphire, "sapphire seals", rank: 1, startingLevelFloor: 30, maximumLevel: 44, dropChancePercent: 10,
                merchantClassType: "DOL.GS.GameSapphireSealsMerchant",
                acceptedIds: new[] { Sapphire, "FierySapphireSeal" }),

            new(Diamond, "diamond seals", rank: 2, startingLevelFloor: 40, maximumLevel: 49, dropChancePercent: 10,
                merchantClassType: "DOL.GS.GameDiamondSealsMerchant",
                acceptedIds: new[] { Diamond, "FieryDiamondSeal", "MasterDaemonSeal" })
        };

        // Every accepted id, variants included, points at its tier. Case insensitive because loot
        // template rows do not always match the item template's casing.
        private static readonly Dictionary<string, DarknessFallsSealTier> TierByAnyId = BuildIdIndex();
        private static readonly Dictionary<string, DarknessFallsSealTier> TierByMerchantClassType = BuildMerchantIndex();
        private static readonly string[] CanonicalIdList = { Emerald, Sapphire, Diamond };
        private static readonly string[] AllIdList = BuildAllIds();

        /// <summary>The three tiers, lowest first.</summary>
        public static IReadOnlyList<DarknessFallsSealTier> AllTiers => TierTable;

        /// <summary>The three canonical ids, lowest tier first.</summary>
        public static IReadOnlyList<string> CanonicalIds => CanonicalIdList;

        /// <summary>Every id that spends as a seal, variants included.</summary>
        public static IReadOnlyList<string> AllIds => AllIdList;

        /// <summary>True for any id that spends as a seal, canonical or variant.</summary>
        public static bool IsSeal(string id)
        {
            return id != null && TierByAnyId.ContainsKey(id);
        }

        /// <summary>The tier an id belongs to, or null when it is not a seal.</summary>
        public static DarknessFallsSealTier GetTier(string id)
        {
            return id != null && TierByAnyId.TryGetValue(id, out DarknessFallsSealTier tier) ? tier : null;
        }

        public static bool TryGetTier(string id, out DarknessFallsSealTier tier)
        {
            tier = GetTier(id);
            return tier != null;
        }

        /// <summary>
        /// The canonical id for any seal id, so a variant can be reduced to the tier it spends as
        /// before being stored or compared. Null when the id is not a seal.
        /// </summary>
        public static string GetCanonicalId(string id)
        {
            return GetTier(id)?.Id;
        }

        public static bool TryGetCanonicalId(string id, out string canonicalId)
        {
            canonicalId = GetCanonicalId(id);
            return canonicalId != null;
        }

        /// <summary>
        /// Every id that pays for something priced in <paramref name="sealId"/>. An id that is not
        /// a seal is handed back on its own, so a caller pricing in some other currency still gets
        /// a workable answer.
        /// </summary>
        public static IReadOnlyList<string> GetAcceptedIds(string sealId)
        {
            if (sealId == null)
                return Array.Empty<string>();

            return TierByAnyId.TryGetValue(sealId, out DarknessFallsSealTier tier) ? tier.AcceptedIds : new[] { sealId };
        }

        /// <summary>True when <paramref name="candidateId"/> pays for something priced in <paramref name="sealId"/>.</summary>
        public static bool IsAcceptedSeal(string sealId, string candidateId)
        {
            if (candidateId == null)
                return false;

            IReadOnlyList<string> acceptedIds = GetAcceptedIds(sealId);

            for (int index = 0; index < acceptedIds.Count; index++)
            {
                if (string.Equals(acceptedIds[index], candidateId, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }

        /// <summary>Tier order, lowest first. <see cref="int.MaxValue"/> for anything that is not a seal, so it sorts last.</summary>
        public static int GetRank(string sealId)
        {
            DarknessFallsSealTier tier = GetTier(sealId);
            return tier == null ? int.MaxValue : tier.Rank;
        }

        public static string GetDisplayName(string sealId)
        {
            return GetTier(sealId)?.DisplayName ?? "seals";
        }

        public static int GetStartingLevelFloor(string sealId)
        {
            return GetTier(sealId)?.StartingLevelFloor ?? 0;
        }

        public static int GetMaximumLevel(string sealId)
        {
            return GetTier(sealId)?.MaximumLevel ?? 0;
        }

        public static int GetDropChancePercent(string sealId)
        {
            return GetTier(sealId)?.DropChancePercent ?? DefaultDropChancePercent;
        }

        /// <summary>The currency a seal merchant trades in, keyed by its ClassType.</summary>
        public static bool TryGetTierForMerchantClass(string classType, out DarknessFallsSealTier tier)
        {
            if (classType == null)
            {
                tier = null;
                return false;
            }

            return TierByMerchantClassType.TryGetValue(classType, out tier);
        }

        /// <summary>
        /// The currency keys a merchant of this tier accepts. Handed out as the tier's own array
        /// rather than a fresh copy, since the merchant asks for it several times a window.
        /// </summary>
        public static string[] GetMoneyKeys(string sealId)
        {
            return GetTier(sealId)?.MoneyKeys ?? Array.Empty<string>();
        }

        private static Dictionary<string, DarknessFallsSealTier> BuildIdIndex()
        {
            Dictionary<string, DarknessFallsSealTier> index = new(StringComparer.OrdinalIgnoreCase);

            for (int tierIndex = 0; tierIndex < TierTable.Length; tierIndex++)
            {
                DarknessFallsSealTier tier = TierTable[tierIndex];

                for (int idIndex = 0; idIndex < tier.AcceptedIds.Count; idIndex++)
                    index[tier.AcceptedIds[idIndex]] = tier;
            }

            return index;
        }

        private static Dictionary<string, DarknessFallsSealTier> BuildMerchantIndex()
        {
            Dictionary<string, DarknessFallsSealTier> index = new(StringComparer.Ordinal);

            for (int tierIndex = 0; tierIndex < TierTable.Length; tierIndex++)
                index[TierTable[tierIndex].MerchantClassType] = TierTable[tierIndex];

            return index;
        }

        private static string[] BuildAllIds()
        {
            List<string> ids = new();

            for (int tierIndex = 0; tierIndex < TierTable.Length; tierIndex++)
            {
                DarknessFallsSealTier tier = TierTable[tierIndex];

                for (int idIndex = 0; idIndex < tier.AcceptedIds.Count; idIndex++)
                    ids.Add(tier.AcceptedIds[idIndex]);
            }

            return ids.ToArray();
        }
    }
}
