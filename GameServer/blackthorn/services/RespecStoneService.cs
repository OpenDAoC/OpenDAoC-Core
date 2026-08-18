using System;
using DOL.Database;
using DOL.GS.PacketHandler;
using DOL.Language;

namespace DOL.GS
{
    public static class RespecStoneService
    {
        private enum NormalRespecKind
        {
            None,
            Full,
            Realm
        }

        public static bool TryHandleTrainerStone(GameNPC trainer, GamePlayer player, DbInventoryItem item)
        {
            if (trainer == null || player == null || item == null || !SpecSwapService.IsSpecSwapStone(item))
                return false;

            NormalRespecKind normalRespecKind = GetNormalRespecKind(item);
            string normalLabel = normalRespecKind == NormalRespecKind.Realm ? "realm skill respec" : "full skill respec";

            player.Out.SendCustomDialog(
                $"Use {item.Name} as a normal {normalLabel}? Select No to consider investing it for spec swapping instead.",
                new CustomDialogResponse((dialogPlayer, response) =>
                    OnNormalRespecChoice(trainer, dialogPlayer, item, normalRespecKind, response)));

            return true;
        }

        private static void OnNormalRespecChoice(GameNPC trainer, GamePlayer player, DbInventoryItem item, NormalRespecKind normalRespecKind, byte response)
        {
            if (response == 0x01)
            {
                ConsumeForNormalRespec(trainer, player, item, normalRespecKind);
                return;
            }

            player.Out.SendCustomDialog(
                "You are about to permanently consume this respec stone to make your next paid spec swap slot free forever. Are you sure?",
                new CustomDialogResponse((dialogPlayer, specSwapResponse) =>
                    OnSpecSwapChoice(trainer, dialogPlayer, item, specSwapResponse)));
        }

        private static void OnSpecSwapChoice(GameNPC trainer, GamePlayer player, DbInventoryItem item, byte response)
        {
            if (response != 0x01)
            {
                player.Out.SendMessage("You keep the respec stone.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            if (player is not BTPlayer btPlayer)
            {
                player.Out.SendMessage("Spec swapping is not available for this character.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            SpecSwapService.InvestStone(btPlayer, item, trainer);
        }

        private static void ConsumeForNormalRespec(GameNPC trainer, GamePlayer player, DbInventoryItem item, NormalRespecKind normalRespecKind)
        {
            if (!SpecSwapService.TryFindInventoryItem(player, item, out DbInventoryItem inventoryItem))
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
            string itemId = SpecSwapService.NormalizeItemId(item.Id_nb);
            return itemId switch
            {
                SpecSwapService.RespecRealmStoneId => NormalRespecKind.Realm,
                SpecSwapService.LuminescentExeregumStoneId => NormalRespecKind.Realm,
                SpecSwapService.LuminescentExeregumDragonStoneId => NormalRespecKind.Realm,
                SpecSwapService.RespecFullStoneId => NormalRespecKind.Full,
                SpecSwapService.RespecFullBpStoneId => NormalRespecKind.Full,
                SpecSwapService.LuminescentExerpiseStoneId => NormalRespecKind.Full,
                SpecSwapService.LuminescentExerpiseDragonStoneId => NormalRespecKind.Full,
                _ => NormalRespecKind.Full
            };
        }
    }
}
