using System;
using System.Collections.Generic;
using DOL.Database;
using DOL.GS.Housing;

namespace DOL.GS
{
    /// <summary>
    /// How large a house realm standing lets a player raise on their lot. A cottage is always
    /// allowed; every size above it is opened by the <see cref="EStandingBonus.HouseSize"/> step
    /// unlock, one size per step.
    ///
    /// The rule is read in three places, and all three come back here so they cannot drift apart:
    /// the lot marker where a deed is turned into a house, the in house upgrade dialog, and the
    /// hourly rent run, which charges triple on a house whose owner no longer holds the standing
    /// that allowed it.
    /// </summary>
    public static class HouseSizePolicy
    {
        /// <summary>The size everyone may place without any standing at all.</summary>
        public const int CottageTier = 1;

        /// <summary>The largest size there is, and the tier a disabled standing system allows.</summary>
        public const int MansionTier = 4;

        /// <summary>What a house too large for its owner's standing costs at rent time.</summary>
        public const int RentPenaltyMultiplier = 3;

        /// <summary>
        /// House models by deed. The model carries both the realm and the size, so the tier is
        /// derived from it rather than from the deed name.
        /// </summary>
        private static readonly Dictionary<string, int> ModelByDeedId = new(StringComparer.OrdinalIgnoreCase)
        {
            ["housing_alb_cottage_deed"] = 1,
            ["housing_alb_house_deed"] = 2,
            ["housing_alb_villa_deed"] = 3,
            ["housing_alb_mansion_deed"] = 4,
            ["housing_mid_cottage_deed"] = 5,
            ["housing_mid_house_deed"] = 6,
            ["housing_mid_villa_deed"] = 7,
            ["housing_mid_mansion_deed"] = 8,
            ["housing_hib_cottage_deed"] = 9,
            ["housing_hib_house_deed"] = 10,
            ["housing_hib_villa_deed"] = 11,
            ["housing_hib_mansion_deed"] = 12
        };

        /// <summary>The house model a deed raises, or 0 for anything that is not a house deed.</summary>
        public static int GetDeedModel(string deedId)
        {
            if (string.IsNullOrEmpty(deedId))
                return 0;

            return ModelByDeedId.TryGetValue(deedId, out int model) ? model : 0;
        }

        public static bool IsHouseDeed(string deedId)
        {
            return GetDeedModel(deedId) > 0;
        }

        /// <summary>Cottage 1, house 2, villa 3, mansion 4. Zero for a lot with nothing on it.</summary>
        public static int GetTierForModel(int model)
        {
            if (model <= 0)
                return 0;

            return ((model - 1) % 4) + 1;
        }

        public static string GetTierName(int tier)
        {
            return tier switch
            {
                1 => "cottage",
                2 => "house",
                3 => "villa",
                4 => "mansion",
                _ => "building"
            };
        }

        /// <summary>The largest tier this player may place. Always at least a cottage.</summary>
        public static int GetMaxTier(GamePlayer player)
        {
            if (!RealmStandingService.IsEnabled)
                return MansionTier;

            return CottageTier + RealmStandingBonusMgr.GetBonusTier(player, EStandingBonus.HouseSize);
        }

        /// <summary>
        /// Account scoped variant, for the rent run, which has a house rather than a player and
        /// usually no one online to ask.
        /// </summary>
        public static int GetMaxTier(string accountName, eRealm realm)
        {
            if (!RealmStandingService.IsEnabled)
                return MansionTier;

            return CottageTier + RealmStandingBonusMgr.GetBonusTier(accountName, realm, EStandingBonus.HouseSize);
        }

        public static bool CanPlaceModel(GamePlayer player, int model)
        {
            return GetTierForModel(model) <= GetMaxTier(player);
        }

        /// <summary>
        /// Why a player may not raise this house, phrased for them, or null when they may. The
        /// sentence names the size they are short of so the reason is never a bare refusal.
        /// </summary>
        public static string GetPlacementDenial(GamePlayer player, int model)
        {
            int tier = GetTierForModel(model);

            if (tier <= GetMaxTier(player))
                return null;

            return $"Your realm standing is not high enough to raise a {GetTierName(tier)}. {DescribeRequirement(tier)}";
        }

        /// <summary>
        /// What a player buying a deed they cannot use yet is told. It is a warning rather than a
        /// refusal: the deed keeps its value and can be sold back for the full price.
        /// </summary>
        public static string GetPurchaseWarning(GamePlayer player, string deedId)
        {
            int model = GetDeedModel(deedId);

            if (model == 0)
                return null;

            int tier = GetTierForModel(model);

            if (tier <= GetMaxTier(player))
                return null;

            return $"Warning: you cannot raise a {GetTierName(tier)} at your realm standing. {DescribeRequirement(tier)} " +
                   "You may sell this deed back for the full price you paid.";
        }

        private static string DescribeRequirement(int tier)
        {
            return tier switch
            {
                2 => "It needs the House Size standing bonus.",
                3 => "It needs the House Size standing bonus at realm standing rank 6.",
                4 => "It needs the House Size standing bonus at realm standing rank 8.",
                _ => "It needs a higher House Size standing bonus."
            };
        }

        /// <summary>
        /// What this house's rent should be multiplied by. A house larger than its owner's standing
        /// now supports costs <see cref="RentPenaltyMultiplier"/> times the normal rent. Guild
        /// houses always pay the normal rent: a guild has several leaders and no single standing to
        /// read, and will get a system of its own.
        /// </summary>
        public static int GetRentMultiplier(House house, out string ownerAccountName)
        {
            ownerAccountName = null;

            if (house == null || house.DatabaseItem.GuildHouse || !RealmStandingService.IsEnabled)
                return 1;

            int tier = GetTierForModel(house.Model);

            if (tier <= CottageTier)
                return 1;

            ownerAccountName = GetOwnerAccountName(house);

            if (string.IsNullOrEmpty(ownerAccountName))
                return 1;

            return tier <= GetMaxTier(ownerAccountName, house.Realm) ? 1 : RentPenaltyMultiplier;
        }

        /// <summary>
        /// The account behind a personal house. The owner id is a character id, so this is a single
        /// keyed lookup, and it only runs for a house whose rent has actually come due.
        /// </summary>
        private static string GetOwnerAccountName(House house)
        {
            if (string.IsNullOrEmpty(house.OwnerID))
                return null;

            DbCoreCharacter character = GameServer.Database.FindObjectByKey<DbCoreCharacter>(house.OwnerID);
            return character?.AccountName;
        }
    }
}
