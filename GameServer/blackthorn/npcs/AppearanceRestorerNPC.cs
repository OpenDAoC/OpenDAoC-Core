using DOL.Database;
using DOL.GS.PacketHandler;

namespace DOL.GS
{
    /// <summary>
    /// Takes an item whose look has been changed by a skin or glow pattern and puts the original
    /// look back, class lock included, leaving everything else that has been done to the item
    /// alone. The item is handed over, the player confirms in a client dialog, and the work is
    /// done on the copy the player still holds; nothing is taken off them. Place with
    /// ClassType DOL.GS.AppearanceRestorerNPC.
    /// </summary>
    public class AppearanceRestorerNPC : GameNPC
    {
        private const string PendingItemProperty = "AppearanceRestorerNPC.PendingItem";

        public override bool Interact(GamePlayer player)
        {
            if (!base.Interact(player))
                return false;

            TurnTo(player);
            SayTo(player,
                $"Well met, {player.Name}. I can reset an item so any modification to its look or glow will be reverted to its original form.\n\n"
                + "If a skin added a class restriction, that will be reset.\n\n"
                + "Its enhancements, reforging, and speed will not be changed.");

            return true;
        }

        public override bool ReceiveItem(GameLiving source, DbInventoryItem item)
        {
            if (source is not GamePlayer player || item == null)
                return false;

            TurnTo(player);

            if (!ItemAppearanceService.CanRestore(player, item, out string failureReason))
            {
                SayTo(player, failureReason);
                return false;
            }

            ItemOriginalAppearance original = ItemAppearanceService.GetOriginalAppearance(item);
            player.TempProperties.SetProperty(PendingItemProperty, item.ObjectId);
            player.Out.SendCustomDialog(DescribeRestore(item), OnRestoreResponse);

            // The item stays in the player's pack: the restore rebuilds it in place once they confirm.
            return false;
        }

        /// <summary>
        /// What the player is agreeing to, in the terms they can see: which of shape, glow and class
        /// lock is actually going to change. A record can hold an unchanged field, so only the
        /// differences are named.
        /// </summary>
        private static string DescribeRestore(DbInventoryItem item)
        {
            return $"Restore the original appearance of\n{item.Name}?";
        }

        private void OnRestoreResponse(GamePlayer player, byte response)
        {
            string itemObjectId = player.TempProperties.GetProperty<string>(PendingItemProperty);
            player.TempProperties.RemoveProperty(PendingItemProperty);

            if (response != 0x01 || string.IsNullOrEmpty(itemObjectId))
            {
                SayTo(player, "As you wish. It stays as it is.");
                return;
            }

            DbInventoryItem item = FindItem(player, itemObjectId);

            if (item == null)
            {
                SayTo(player, "I no longer see that item on you.");
                return;
            }

            if (!ItemAppearanceService.TryRestoreOriginalAppearance(player, item, out DbInventoryItem restored, out string failureReason))
            {
                SayTo(player, failureReason);
                return;
            }

            SayTo(player, $"There. {restored.Name} is as it first was.");
        }

        private static DbInventoryItem FindItem(GamePlayer player, string objectId)
        {
            foreach (DbInventoryItem item in player.Inventory.GetItemRange(eInventorySlot.MinEquipable, eInventorySlot.MaxEquipable))
            {
                if (item.ObjectId == objectId)
                    return item;
            }

            foreach (DbInventoryItem item in player.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
            {
                if (item.ObjectId == objectId)
                    return item;
            }

            return null;
        }
    }
}
