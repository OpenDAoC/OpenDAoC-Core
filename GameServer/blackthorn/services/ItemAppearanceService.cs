using DOL.Database;
using DOL.GS.PacketHandler;
using DOL.GS.Services;

namespace DOL.GS
{
    /// <summary>
    /// Remembers what an item looked like before its first skin or glow, and puts that look back on
    /// request. A restore rebuilds the item the same way every pattern does, carrying every stat
    /// and every piece of progression across, and changes only the four appearance fields, so an
    /// item that has been enhanced, reforged or sped up since keeps all of that.
    ///
    /// Only items whose look changed after this service existed carry a record. Nothing is
    /// reconstructed for older ones: after a second modification the chain back to the base
    /// template is gone, and a generated item never had one.
    /// </summary>
    public static class ItemAppearanceService
    {
        /// <summary>
        /// Called by every path that changes an item's look, after the progression record has been
        /// copied onto the rebuilt item. The first call captures the look the item had going in;
        /// later calls leave that alone, so a second skin still restores to the true original.
        /// </summary>
        public static void RecordOriginalAppearance(DbInventoryItem originalItem, DbInventoryItem newInventoryItem)
        {
            if (originalItem == null || newInventoryItem == null)
                return;

            DbItemData itemData = EnsureItemData(newInventoryItem);
            ItemMetadata metadata = itemData.GetMetadata();

            if (metadata.AdditionalData.OriginalAppearance != null)
                return;

            metadata.AdditionalData.OriginalAppearance = new ItemOriginalAppearance
            {
                Model = originalItem.Model,
                Extension = originalItem.Extension,
                Effect = originalItem.Effect,
                AllowedClasses = originalItem.AllowedClasses ?? string.Empty,
            };

            itemData.SetMetadata(metadata);
        }

        /// <summary>The look the item can be put back to, or null when its look was never changed.</summary>
        public static ItemOriginalAppearance GetOriginalAppearance(DbInventoryItem item)
        {
            return item?.ItemData?.GetMetadata()?.AdditionalData?.OriginalAppearance;
        }

        public static bool CanRestore(GamePlayer player, DbInventoryItem item, out string failureReason)
        {
            failureReason = null;

            if (player == null || item == null)
            {
                failureReason = "Item not found.";
                return false;
            }

            if (item.OwnerID != player.InternalID)
            {
                failureReason = "That item is not yours.";
                return false;
            }

            if (QuestItemProtection.IsProtected(item))
            {
                failureReason = "Quest items cannot have their appearance restored.";
                return false;
            }

            if (GetOriginalAppearance(item) == null)
            {
                failureReason = "This item's appearance has never been changed.";
                return false;
            }

            if (!PatternInventoryHelper.IsEquippedItem(item)
                && player.Inventory.FindFirstEmptySlot(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack) == eInventorySlot.Invalid)
            {
                failureReason = "You need an empty backpack slot to restore this item.";
                return false;
            }

            return true;
        }

        /// <summary>
        /// Puts the recorded look back and clears the record. The item is rebuilt into the slot it
        /// came from, so an equipped item stays equipped.
        /// </summary>
        public static bool TryRestoreOriginalAppearance(GamePlayer player, DbInventoryItem item, out DbInventoryItem restoredItem, out string failureReason)
        {
            restoredItem = null;

            if (!CanRestore(player, item, out failureReason))
                return false;

            ItemOriginalAppearance original = GetOriginalAppearance(item);
            eInventorySlot replacementSlot = PatternInventoryHelper.GetReplacementSlot(item);

            DbItemUnique unique = new(item.Template);
            BlackthornPatternItemCopyHelper.CopyItemProperties(item, unique);
            unique.Model = original.Model;
            unique.Extension = original.Extension;
            unique.Effect = original.Effect;
            unique.AllowedClasses = original.AllowedClasses ?? string.Empty;

            restoredItem = GameInventoryItem.Create(unique);
            restoredItem.IsCrafted = item.IsCrafted;
            restoredItem.Creator = item.Creator;
            restoredItem.Color = item.Color;
            restoredItem.Count = 1;
            BlackthornPatternItemCopyHelper.CopyProgressionData(item, restoredItem);
            ClearOriginalAppearance(restoredItem);

            if (!player.Inventory.RemoveItem(item))
            {
                failureReason = "The item changed before it could be restored.";
                restoredItem = null;
                return false;
            }

            if (!player.Inventory.AddItem(replacementSlot, restoredItem))
            {
                player.Inventory.AddItem(replacementSlot, item);
                failureReason = "The item could not be restored and has been returned to you.";
                restoredItem = null;
                return false;
            }

            player.Out.SendInventoryItemsUpdate([restoredItem]);
            player.SaveIntoDatabase();

            AuditLogService.Record(player, AuditLogService.ItemAppearanceRestored, new
            {
                player = AuditLogService.SnapshotPlayer(player),
                before = AuditLogService.SnapshotItem(item),
                after = AuditLogService.SnapshotItem(restoredItem),
                restored = new { original.Model, original.Extension, original.Effect, original.AllowedClasses },
            });

            return true;
        }

        private static void ClearOriginalAppearance(DbInventoryItem item)
        {
            DbItemData itemData = item?.ItemData;
            if (itemData == null)
                return;

            ItemMetadata metadata = itemData.GetMetadata();
            metadata.AdditionalData.OriginalAppearance = null;
            itemData.SetMetadata(metadata);
        }

        /// <summary>
        /// An item that has never been enhanced, primed or assessed has no data row yet; the first
        /// system that needs one creates it.
        /// </summary>
        public static DbItemData EnsureItemData(DbInventoryItem item)
        {
            if (item.ItemData != null)
                return item.ItemData;

            DbItemData itemData = new()
            {
                ObjectId = item.ObjectId,
                IsCrafted = item.IsCrafted,
                CraftedBy = item.Creator,
            };

            item.ItemData = itemData;
            itemData.Dirty = true;
            return itemData;
        }
    }
}
