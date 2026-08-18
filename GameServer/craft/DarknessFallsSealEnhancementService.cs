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
            metadata.AdditionalData.DarknessFallsSealRewardMultiplier = 2;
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
            if (player == null || item == null || !string.Equals(item.PackageID, "darknessfallsmerchants", StringComparison.OrdinalIgnoreCase))
                return false;

            if (!GlobalConstants.IsArmor(item.Object_Type) && !GlobalConstants.IsWeapon(item.Object_Type) && !GlobalConstants.IsInstrument(item.Object_Type))
                return false;

            eCraftingSkill baseSkill = CraftingMgr.GetCraftingSkill(item);
            if (!IsBaseEnhancementSkill(baseSkill))
                return false;

            if (QualityAssessmentService.HasAnyEnhancement(item.ItemData))
                return false;

            bool createdItemData = item.ItemData == null;
            DbItemData itemData = item.ItemData ?? new DbItemData
            {
                ObjectId = item.ObjectId,
                IsCrafted = item.IsCrafted,
                CraftedBy = item.Creator ?? string.Empty,
                AccountCraftedBy = player.Client?.Account?.Name ?? string.Empty
            };

            itemData.ObjectId = item.ObjectId;
            itemData.BaseEnhancementType = (int)baseSkill;
            itemData.EnhancedBy = "Darkness Falls";
            itemData.AccountEnhancedBy = "Darkness Falls";
            itemData.QualityAssessmentXP = 0;
            itemData.QualityAssessmentCompleted = false;
            itemData.ItemLevelPreEnhancement = item.Level;

            bool addSpellcraft = Util.Chance(50);
            if (addSpellcraft)
            {
                itemData.HasSpellcraftEnhancement = true;
                itemData.SpellcraftEnhancedBy = "Darkness Falls";
                itemData.AccountSpellcraftEnhancedBy = "Darkness Falls";
            }
            else
            {
                itemData.HasAlchemyEnhancement = true;
                itemData.AlchemyEnhancedBy = "Darkness Falls";
                itemData.AccountAlchemyEnhancedBy = "Darkness Falls";
                Alchemy.ApplyRandomEnhancementProc(item, item.Level);
            }

            ItemMetadata metadata = itemData.GetMetadata() ?? new ItemMetadata();
            metadata.OriginalLevel = item.Level;
            metadata.OriginalQuality = item.Quality;
            metadata.CurrentLevel = item.Level;
            metadata.CurrentQuality = item.Quality;
            QualityAssessmentService.SetEnhancementRewardPolicy(metadata, false, false);
            itemData.SetMetadata(metadata);
            if (addSpellcraft)
            {
                SpellCrafting.SetSpellcraftEnhancementTier(itemData, SpellCrafting.GetEnhancementTierForLevel(item.Level));
                SpellCrafting.PinSpellcraftEnhancementSelection(itemData, item.ObjectId);
            }

            itemData.AllowAdd = true;
            itemData.Dirty = true;
            item.ItemData = itemData;
            if (createdItemData)
                GameServer.Database.AddObject(itemData);
            return true;
        }

        private static bool IsBaseEnhancementSkill(eCraftingSkill skill)
        {
            return skill == eCraftingSkill.ArmorCrafting
                || skill == eCraftingSkill.Fletching
                || skill == eCraftingSkill.Tailoring
                || skill == eCraftingSkill.WeaponCrafting;
        }

        public static bool TryGetSealCost(DbInventoryItem item, out string sealId, out int amount, out string error)
        {
            sealId = null;
            amount = 0;
            error = null;

            int level = item?.Level ?? 0;
            if (level <= 0)
            {
                error = "This item cannot be enhanced with seals.";
                return false;
            }

            amount = 3;
            if (level < 30)
                sealId = "EmeraldSeal";
            else if (level < 40)
                sealId = "SapphireSeal";
            else if (level <= 50)
                sealId = "DiamondSeal";
            else
            {
                error = "This item is too powerful for seal enhancement.";
                return false;
            }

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
