using System;
using System.Collections.Generic;
using DOL.Database;
using DOL.GS.Services;

namespace DOL.GS
{
    /// <summary>Player listings and delivery. Call on the game loop, like consignment purchases.
    /// Ownership is re-read before a sale; search results are never proof that an item is still for sale.</summary>
    internal static class PlayerMarketService
    {
        internal static bool IsListing(DbInventoryItem item) => item?.OwnerID?.EndsWith("-forsale", StringComparison.Ordinal) == true;

        internal static bool List(BTPlayer player, string objectId, int price, out string error)
        {
            error = null;
            if (price <= 0 || !CharacterModeRules.CanUseSharedEconomy(player, true)) { error = "Invalid price or character mode"; return false; }
            DbInventoryItem item = null;
            foreach (DbInventoryItem candidate in player.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
                if (candidate.ObjectId == objectId) { item = candidate; break; }
            if (item == null || item.OwnerID != player.InternalID || !item.IsTradable || ItemLock.IsBlocked(player, item, "listed for sale"))
            { error = "Item cannot be listed"; return false; }
            player.Inventory.SaveIntoDatabase(player.InternalID);
            int slot = item.SlotPosition;
            if (!player.Inventory.RemoveItemWithoutDbDeletion(item)) { error = "Cannot remove item"; return false; }
            item.OwnerID = player.InternalID + "-forsale";
            item.OwnerLot = 0;
            item.ListedRealm = (int)player.Realm;
            item.SlotPosition = (int)eInventorySlot.Consignment_First;
            item.SellPrice = price;
            item.ListedTime = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            item.Dirty = true;
            if (!GameServer.Database.SaveObject(item))
            {
                item.OwnerID = player.InternalID; item.SellPrice = 0;
                player.Inventory.AddItem((eInventorySlot)slot, item);
                error = "Listing could not be saved"; return false;
            }
            MarketCache.AddItem(item);
            AuditLogService.Record(player, AuditLogService.MarketItemListed, new { item = AuditLogService.SnapshotItem(item), price });
            return true;
        }

        internal static bool Buy(BTPlayer buyer, DbInventoryItem searched, int expectedPrice, out string error)
        {
            error = null;
            DbInventoryItem item = GameServer.Database.FindObjectByKey<DbInventoryItem>(searched.ObjectId);
            if (!IsListing(item) || item.ListedRealm != (int)buyer.Realm || !item.IsTradable || item.SellPrice <= 0 || item.SellPrice != expectedPrice
                || item.OwnerID != searched.OwnerID || item.OwnerID == buyer.InternalID + "-forsale")
            { error = "Listing is no longer available at this price"; return false; }
            if (!CharacterModeRules.CanUseSharedEconomy(buyer, true)) { error = "Character cannot use the market"; return false; }
            long price = Money.GetMarketPurchasePrice(item.SellPrice, ServerProperties.Properties.MARKET_FEE_PERCENT);
            if (buyer.GetCurrentMoney() < price) { error = "Insufficient money"; return false; }
            string sellerId = item.OwnerID[..^8];
            string oldOwner = item.OwnerID;
            int oldSlot = item.SlotPosition;
            int oldPrice = item.SellPrice;
            DBMail purchase = new() { OwnerID = buyer.InternalID, SenderID = sellerId, Title = "Market purchase",
                Text = item.Name, ItemID = item.ObjectId, Money = 0, SentTime = DateTime.UtcNow };
            DBMail proceeds = new() { OwnerID = sellerId, SenderID = buyer.InternalID, Title = "Market sale",
                Text = item.Name, Money = oldPrice, SentTime = DateTime.UtcNow };
            item.OwnerID = MailAttachmentOwner(purchase);
            item.SlotPosition = 0;
            item.SellPrice = 0;
            if (!buyer.TrySettleMoney(-price, default, EMoneySink.MarketPurchase, item, [item], [purchase, proceeds]))
            {
                item.OwnerID = oldOwner;
                item.SlotPosition = oldSlot;
                item.SellPrice = oldPrice;
                error = "Purchase could not be saved";
                return false;
            }

            MarketCache.RemoveItem(searched);
            AuditLogService.Record(buyer, AuditLogService.MarketItemBought, new { item = AuditLogService.SnapshotItem(item), sellerOwnerId = sellerId, purchasePrice = price });
            return true;
        }

        private static string MailAttachmentOwner(DBMail mail) => $"{mail.OwnerID}-mail-{mail.ObjectId}";

        private static bool IsLegacyAttachment(DBMail mail, DbInventoryItem item)
        {
            if (item.OwnerID != mail.OwnerID + "-mail")
                return false;

            var pending = DOLDB<DBMail>.SelectObjects(DB.Column("OwnerID").IsEqualTo(mail.OwnerID)
                .And(DB.Column("ItemID").IsEqualTo(mail.ItemID)).And(DB.Column("IsClaimed").IsEqualTo(false)));
            return pending.Count == 1;
        }

        internal static bool Claim(BTPlayer player, DBMail mail, out string error)
        {
            error = null;
            if (mail != null) mail = GameServer.Database.FindObjectByKey<DBMail>(mail.ObjectId);
            if (mail == null || mail.IsClaimed || mail.OwnerID != player.InternalID || mail.Money < 0)
            { error = "Mail is unavailable"; return false; }

            lock (player.Inventory.Lock)
            {
                GameInventoryItem attachment = null;
                string oldOwner = null;
                int oldSlot = 0;
                if (!string.IsNullOrEmpty(mail.ItemID))
                {
                    DbInventoryItem item = GameServer.Database.FindObjectByKey<DbInventoryItem>(mail.ItemID);
                    if (item == null || (item.OwnerID != MailAttachmentOwner(mail) && !IsLegacyAttachment(mail, item)))
                    { error = "Mail attachment is unavailable"; return false; }

                    eInventorySlot slot = player.Inventory.FindFirstEmptySlot(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                    if (slot == eInventorySlot.Invalid) { error = "Inventory full"; return false; }
                    attachment = GameInventoryItem.Create(item);
                    attachment.TakeSnapshot();
                    oldOwner = attachment.OwnerID;
                    oldSlot = attachment.SlotPosition;
                    if (!player.Inventory.AddItemWithoutDbAddition(slot, attachment))
                    { error = "Cannot deliver attachment"; return false; }
                }

                mail.IsClaimed = true;
                IReadOnlyList<DataObject> rows = attachment == null ? [mail] : [mail, attachment];
                if (!player.TrySettleMoney(mail.Money, EMoneySource.Mail, default, null, rows, []))
                {
                    mail.IsClaimed = false;
                    if (attachment != null)
                    {
                        player.Inventory.RemoveItemWithoutDbDeletion(attachment);
                        attachment.OwnerID = oldOwner;
                        attachment.SlotPosition = oldSlot;
                    }
                    error = "Cannot save mail claim";
                    return false;
                }
            }

            AuditLogService.Record(player, AuditLogService.MarketMailClaimed, new { mailId = mail.ObjectId, mail.Money, mail.ItemID });
            return true;
        }

        internal static bool Unlist(BTPlayer player, string objectId, out string error)
        {
            error = null;
            lock (player.Inventory.Lock)
            {
                DbInventoryItem item = GameServer.Database.FindObjectByKey<DbInventoryItem>(objectId);
                if (item == null || item.OwnerID != player.InternalID + "-forsale")
                { error = "Listing is no longer available"; return false; }
                eInventorySlot slot = player.Inventory.FindFirstEmptySlot(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                if (slot == eInventorySlot.Invalid) { error = "Inventory full"; return false; }

                GameInventoryItem returned = GameInventoryItem.Create(item);
                returned.TakeSnapshot();
                if (!player.Inventory.AddItemWithoutDbAddition(slot, returned))
                { error = "Cannot return item"; return false; }

                returned.SellPrice = 0;
                returned.ListedRealm = 0;
                if (!player.TrySettleMoney(0, default, default, null, [returned], []))
                {
                    player.Inventory.RemoveItemWithoutDbDeletion(returned);
                    error = "Cannot save returned item";
                    return false;
                }

                MarketCache.RemoveItem(item);
                AuditLogService.Record(player, AuditLogService.MarketItemUnlisted, new
                {
                    item = AuditLogService.SnapshotItem(returned), listedPrice = item.SellPrice
                });
                return true;
            }
        }
    }
}
