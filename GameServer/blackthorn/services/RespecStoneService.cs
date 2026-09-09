using System;
using System.Collections.Generic;
using DOL.Database;
using DOL.GS.PacketHandler;
using DOL.Language;

namespace DOL.GS
{
    /// <summary>
    /// The respec stones a trainer takes by hand rather than through its own switch, and the respec
    /// each one is worth.
    /// </summary>
    public static class RespecStoneService
    {
        public const string LuminescentExeregumStoneId = "luminescent_exeregum_stone";
        public const string LuminescentExeregumDragonStoneId = "luminescent_exeregum_stone_dragon";
        public const string LuminescentExerpiseStoneId = "luminescent_exerpise_stone";
        public const string LuminescentExerpiseDragonStoneId = "luminescent_exerpise_stone_dragon";
        public const string RespecFullStoneId = "respec_full";
        public const string RespecFullBpStoneId = "respec_full_bp";
        public const string RespecRealmStoneId = "respec_realm";

        private static readonly HashSet<string> RespecStoneIds = new(StringComparer.OrdinalIgnoreCase)
        {
            LuminescentExeregumStoneId,
            LuminescentExeregumDragonStoneId,
            LuminescentExerpiseStoneId,
            LuminescentExerpiseDragonStoneId,
            RespecFullStoneId,
            RespecFullBpStoneId,
            RespecRealmStoneId
        };

        private enum NormalRespecKind
        {
            None,
            Full,
            Realm
        }

        public static bool IsRespecStone(DbInventoryItem item)
        {
            return item != null && RespecStoneIds.Contains(NormalizeItemId(item.Id_nb));
        }

        public static string NormalizeItemId(string itemId)
        {
            return (itemId ?? string.Empty).Trim().Replace(' ', '_').ToLowerInvariant();
        }

        public static bool TryHandleTrainerStone(GameNPC trainer, GamePlayer player, DbInventoryItem item)
        {
            if (trainer == null || player == null || item == null || !IsRespecStone(item))
                return false;

            ConsumeForNormalRespec(trainer, player, item, GetNormalRespecKind(item));
            return true;
        }

        private static void ConsumeForNormalRespec(GameNPC trainer, GamePlayer player, DbInventoryItem item, NormalRespecKind normalRespecKind)
        {
            if (!TryFindInventoryItem(player, item, out DbInventoryItem inventoryItem))
            {
                player.Out.SendMessage("That respec stone is no longer in your inventory.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            player.Inventory.RemoveCountFromStack(inventoryItem, 1);
            InventoryLogging.LogInventoryAction(player, trainer, eInventoryActionType.Merchant, inventoryItem.Template);

            switch (normalRespecKind)
            {
                case NormalRespecKind.Realm:
                    player.RespecAmountRealmSkill++;
                    player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "GameTrainer.ReceiveItem.RespecRealm"), eChatType.CT_System, eChatLoc.CL_PopupWindow);
                    break;
                case NormalRespecKind.Full:
                default:
                    player.RespecAmountAllSkill++;
                    player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "GameTrainer.ReceiveItem.RespecFull", inventoryItem.Name), eChatType.CT_System, eChatLoc.CL_PopupWindow);
                    break;
            }

            if (player is BTPlayer btPlayer)
                btPlayer.WebSocket?.SendPlayerInfo();
        }

        private static NormalRespecKind GetNormalRespecKind(DbInventoryItem item)
        {
            string itemId = NormalizeItemId(item.Id_nb);
            return itemId switch
            {
                RespecRealmStoneId => NormalRespecKind.Realm,
                LuminescentExeregumStoneId => NormalRespecKind.Realm,
                LuminescentExeregumDragonStoneId => NormalRespecKind.Realm,
                RespecFullStoneId => NormalRespecKind.Full,
                RespecFullBpStoneId => NormalRespecKind.Full,
                LuminescentExerpiseStoneId => NormalRespecKind.Full,
                LuminescentExerpiseDragonStoneId => NormalRespecKind.Full,
                _ => NormalRespecKind.Full
            };
        }

        private static bool TryFindInventoryItem(GamePlayer player, DbInventoryItem item, out DbInventoryItem inventoryItem)
        {
            inventoryItem = null;

            if (player?.Inventory == null || item == null)
                return false;

            DbInventoryItem slottedItem = player.Inventory.GetItem((eInventorySlot)item.SlotPosition);

            if (IsSameInventoryItem(slottedItem, item))
            {
                inventoryItem = slottedItem;
                return true;
            }

            foreach (DbInventoryItem candidate in player.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
            {
                if (!IsSameInventoryItem(candidate, item))
                    continue;

                inventoryItem = candidate;
                return true;
            }

            return false;
        }

        private static bool IsSameInventoryItem(DbInventoryItem candidate, DbInventoryItem original)
        {
            if (candidate == null || original == null)
                return false;

            if (!string.IsNullOrEmpty(candidate.ObjectId) && string.Equals(candidate.ObjectId, original.ObjectId, StringComparison.Ordinal))
                return true;

            return candidate.SlotPosition == original.SlotPosition
                && string.Equals(candidate.Id_nb, original.Id_nb, StringComparison.OrdinalIgnoreCase)
                && candidate.OwnerID == original.OwnerID;
        }
    }
}
