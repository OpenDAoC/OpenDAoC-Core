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
                error = "Only dormant equipment recovered from Darkness Falls can be enhanced with seals.";
                return false;
            }

            // Seal enhancement levels the item through its base craft's stages, which Spellcraft and Alchemy lack.
            if (skill == eCraftingSkill.SpellCrafting || skill == eCraftingSkill.Alchemy)
            {
                error = $"Seal enhancement needs a crafter who specializes in {CraftingMgr.GetSkillFriendlyName(CraftingMgr.GetCraftingSkill(item))}.";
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
            List<(DbInventoryItem Seal, int Count, eInventorySlot Slot)> removed = new();
            foreach (DbInventoryItem seal in seals)
            {
                int countToRemove = Math.Min(remaining, seal.Count);
                eInventorySlot originalSlot = (eInventorySlot)seal.SlotPosition;
                if (!player.Inventory.RemoveCountFromStack(seal, countToRemove))
                {
                    RestoreRemovedSeals(player, removed);
                    error = "The seals could not be removed from your inventory. No enhancement was applied.";
                    return false;
                }
                removed.Add((seal, countToRemove, originalSlot));
                remaining -= countToRemove;
                if (remaining <= 0)
                    break;
            }

            return true;
        }

        private static void RestoreRemovedSeals(
            GamePlayer player,
            IEnumerable<(DbInventoryItem Seal, int Count, eInventorySlot Slot)> removed)
        {
            foreach ((DbInventoryItem seal, int count, eInventorySlot slot) in removed.Reverse())
            {
                DbInventoryItem liveStack = player.Inventory.AllItems
                    .FirstOrDefault(item => item.ObjectId == seal.ObjectId);
                if (liveStack != null && player.Inventory.AddCountToStack(liveStack, count))
                    continue;

                seal.Count = count;
                seal.AllowAdd = true;
                if (!player.Inventory.AddItem(slot, seal)
                    && !player.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, seal))
                    player.CreateItemOnTheGround(seal);
            }
        }

        public static IReadOnlyList<string> GetAcceptedSealIds(string sealId)
        {
            return DarknessFallsSeals.GetAcceptedIds(sealId);
        }

        public static bool IsAcceptedSeal(string sealId, string candidateId)
        {
            return DarknessFallsSeals.IsAcceptedSeal(sealId, candidateId);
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

        /// <summary>
        /// Marks a recovered item as awakened with seals, so it levels as it awakens.
        /// </summary>
        public static void MarkActivated(DbInventoryItem item)
        {
            ItemMetadata metadata = QualityAssessmentService.GetItemMetadata(item);
            metadata.AdditionalData.DarknessFallsMerchantDropActivated = true;
            QualityAssessmentService.UpdateItemMetadata(item, metadata);
        }

        public static bool TryApplyMerchantAutoEnhancement(GamePlayer player, DbInventoryItem item)
        {
            // The old purchase-time DF enhancement has been replaced by dormant
            // merchant-item drops that a player crafter must enhance.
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

            sealId = DarknessFallsMerchantDropService.GetSealId(item);
            if (DarknessFallsMerchantDropService.GetSealTierRank(sealId) == int.MaxValue)
            {
                error = "This recovered item has no seal tier and cannot be enhanced.";
                return false;
            }

            amount = 5;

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

        public static string GetSealDisplayName(string sealId)
        {
            return DarknessFallsSeals.GetDisplayName(sealId);
        }
    }
}
