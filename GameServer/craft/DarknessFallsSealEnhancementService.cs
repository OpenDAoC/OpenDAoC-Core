using System;
using System.Collections.Generic;
using System.Linq;
using DOL.Database;
using DOL.GS.PacketHandler;

namespace DOL.GS
{
    public static class DarknessFallsSealEnhancementService
    {
        public const int DarknessFallsRegionId = 249;
        public const string RewardMultiplierMetadataKey = "darknessFallsSealRewardMultiplier";
        public const string BonusRewardsClaimedMetadataKey = "darknessFallsSealBonusRewardsClaimed";

        private static readonly Dictionary<string, string[]> EquivalentSealIds = new(StringComparer.Ordinal)
        {
            { "EmeraldSeal", new[] { "EmeraldSeal", "FieryEmeraldSeal" } },
            { "SapphireSeal", new[] { "SapphireSeal", "FierySapphireSeal" } },
            { "DiamondSeal", new[] { "DiamondSeal", "FieryDiamondSeal", "MasterDaemonSeal" } }
        };

        public static bool IsAvailable(GamePlayer enhancer, DbInventoryItem item, eCraftingSkill skill, out string error)
        {
            error = null;

            if (enhancer == null || item == null)
            {
                error = "Missing enhancer or item";
                return false;
            }

            if (enhancer.CurrentRegionID != DarknessFallsRegionId)
            {
                error = "You must be in Darkness Falls to use seal enhancement.";
                return false;
            }

            if (!IsNearRequiredStation(enhancer, skill))
            {
                error = "You need to be near the appropriate crafting station in Darkness Falls.";
                return false;
            }

            if (!DarknessFallsMerchantDropService.IsDormantDrop(item))
            {
                error = "Only dormant equipment recovered from Darkness Falls can be awakened with seals.";
                return false;
            }

            if (!TryGetSealCost(item, out _, out _, out error))
                return false;

            return true;
        }

        public static bool IsAvailable(GamePlayer enhancer, DbInventoryItem item, eCraftingSkill skill)
        {
            return IsAvailable(enhancer, item, skill, out _);
        }

        public static bool CanClaimBonusRewards(DbInventoryItem item)
        {
            if (item?.ItemData == null || !item.ItemData.QualityAssessmentCompleted)
                return false;

            ItemMetadata metadata = QualityAssessmentService.GetItemMetadata(item);
            return !HasMetadataFlag(metadata, BonusRewardsClaimedMetadataKey);
        }

        public static bool CanApplyToCompletedMasterpiece(DbInventoryItem item)
        {
            return item?.ItemData?.QualityAssessmentCompleted == true && item.Quality >= 100 && CanClaimBonusRewards(item);
        }

        public static bool CanApplySealRewards(DbInventoryItem item)
        {
            if (item?.ItemData == null || !QualityAssessmentService.HasAnyEnhancement(item.ItemData))
                return false;

            if (GetRewardMultiplier(item) > 1)
                return false;

            if (item.ItemData.QualityAssessmentCompleted)
                return item.Quality >= 100 && CanClaimBonusRewards(item);

            return true;
        }

        public static bool TryConsumeSeals(GamePlayer player, DbInventoryItem item, out string error)
        {
            error = null;
            if (!TryGetSealCost(item, out string sealId, out int amount, out error))
                return false;

            List<DbInventoryItem> seals = GetMatchingSeals(player, sealId);

            int available = 0;
            foreach (DbInventoryItem seal in seals)
                available += seal.Count;

            if (available < amount)
            {
                error = $"You need {amount} {GetSealDisplayName(sealId)} to enhance this item, but you only have {available}.";
                return false;
            }

            int remaining = amount;
            foreach (DbInventoryItem seal in seals)
            {
                int countToRemove = Math.Min(remaining, seal.Count);
                player.Inventory.RemoveCountFromStack(seal, countToRemove);
                remaining -= countToRemove;
                if (remaining <= 0)
                    break;
            }

            return true;
        }

        public static IReadOnlyList<string> GetAcceptedSealIds(string sealId)
        {
            if (sealId != null && EquivalentSealIds.TryGetValue(sealId, out string[] acceptedIds))
                return acceptedIds;

            return sealId == null ? Array.Empty<string>() : new[] { sealId };
        }

        public static bool IsAcceptedSeal(string sealId, string candidateId)
        {
            if (candidateId == null)
                return false;

            IReadOnlyList<string> acceptedIds = GetAcceptedSealIds(sealId);
            for (int i = 0; i < acceptedIds.Count; i++)
            {
                if (string.Equals(acceptedIds[i], candidateId, StringComparison.Ordinal))
                    return true;
            }

            return false;
        }

        public static int CountSeals(GamePlayer player, string sealId)
        {
            ICollection<DbInventoryItem> backpack = player?.Inventory?.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            if (backpack == null)
                return 0;

            int count = 0;
            foreach (DbInventoryItem backpackItem in backpack)
            {
                if (backpackItem != null && IsAcceptedSeal(sealId, backpackItem.Id_nb))
                    count += backpackItem.Count;
            }

            return count;
        }

        private static List<DbInventoryItem> GetMatchingSeals(GamePlayer player, string sealId)
        {
            List<DbInventoryItem> seals = new();
            ICollection<DbInventoryItem> backpack = player?.Inventory?.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            if (backpack == null)
                return seals;

            IReadOnlyList<string> acceptedIds = GetAcceptedSealIds(sealId);
            for (int i = 0; i < acceptedIds.Count; i++)
            {
                foreach (DbInventoryItem backpackItem in backpack)
                {
                    if (backpackItem != null && string.Equals(backpackItem.Id_nb, acceptedIds[i], StringComparison.Ordinal))
                        seals.Add(backpackItem);
                }
            }

            return seals;
        }

        public static void MarkForDoubleRewards(DbInventoryItem item)
        {
            ItemMetadata metadata = QualityAssessmentService.GetItemMetadata(item);
            metadata.AdditionalData.DarknessFallsMerchantDropActivated = true;
            QualityAssessmentService.UpdateItemMetadata(item, metadata);
        }

        public static void MarkBonusRewardsClaimed(DbInventoryItem item)
        {
            ItemMetadata metadata = QualityAssessmentService.GetItemMetadata(item);
            metadata.AdditionalData.DarknessFallsSealBonusRewardsClaimed = true;
            QualityAssessmentService.UpdateItemMetadata(item, metadata);
        }

        public static int GetRewardMultiplier(DbInventoryItem item)
        {
            ItemMetadata metadata = QualityAssessmentService.GetItemMetadata(item);
            return Math.Max(1, metadata?.AdditionalData?.DarknessFallsSealRewardMultiplier ?? 1);
        }

        public static bool TryApplyMerchantAutoEnhancement(GamePlayer player, DbInventoryItem item)
        {
            // The old purchase-time DF enhancement has been replaced by dormant
            // merchant-item drops that a player crafter must awaken.
            return false;
        }

        public static bool TryGetSealCost(DbInventoryItem item, out string sealId, out int amount, out string error)
        {
            sealId = null;
            amount = 0;
            error = null;

            if (!DarknessFallsMerchantDropService.IsDormantDrop(item))
            {
                error = "This is not dormant equipment recovered from Darkness Falls.";
                return false;
            }

            amount = 10;
            sealId = "EmeraldSeal";

            return true;
        }

        private static bool IsNearRequiredStation(GamePlayer player, eCraftingSkill skill)
        {
            foreach (GameStaticItem station in player.GetItemsInRadius(AbstractCraftingSkill.CRAFT_DISTANCE))
            {
                string name = station.Name?.ToLowerInvariant() ?? string.Empty;
                if ((skill == eCraftingSkill.Tailoring && (name == "loom" || station.Model == 497))
                    || ((skill == eCraftingSkill.WeaponCrafting || skill == eCraftingSkill.ArmorCrafting) && (name == "forge" || station.Model == 478))
                    || (skill == eCraftingSkill.Fletching && (name == "lathe" || station.Model == 481))
                    || ((skill == eCraftingSkill.SpellCrafting || skill == eCraftingSkill.Alchemy) && (name == "alchemy table" || station.Model == 820)))
                    return true;
            }

            return false;
        }

        private static bool HasMetadataFlag(ItemMetadata metadata, string key)
        {
            if (metadata?.AdditionalData == null)
                return false;

            return key switch
            {
                BonusRewardsClaimedMetadataKey => metadata.AdditionalData.DarknessFallsSealBonusRewardsClaimed,
                RewardMultiplierMetadataKey => metadata.AdditionalData.DarknessFallsSealRewardMultiplier > 1,
                _ => false
            };
        }

        public static string GetSealDisplayName(string sealId)
        {
            return sealId switch
            {
                "EmeraldSeal" => "emerald seals",
                "SapphireSeal" => "sapphire seals",
                "DiamondSeal" => "diamond seals",
                _ => "seals"
            };
        }
    }
}
