using System;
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
            long fee = Math.Max(0, ServerProperties.Properties.MARKET_FEE_PERCENT);
            long price = item.SellPrice + item.SellPrice * fee / 100;
            if (price > int.MaxValue || buyer.GetCurrentMoney() < price) { error = "Insufficient money"; return false; }
            string sellerId = item.OwnerID[..^8];
            string oldOwner = item.OwnerID;
            int oldSlot = item.SlotPosition;
            DBMail purchase = new() { OwnerID = buyer.InternalID, SenderID = sellerId, Title = "Market purchase",
                Text = item.Name, ItemID = item.ObjectId, Money = 0, SentTime = DateTime.UtcNow };
            DBMail proceeds = new() { OwnerID = sellerId, SenderID = buyer.InternalID, Title = "Market sale",
                Text = item.Name, Money = item.SellPrice, SentTime = DateTime.UtcNow };
            if (!buyer.RemoveMoney(EMoneySink.MarketPurchase, item, price)) { error = "Cannot remove money"; return false; }
            item.OwnerID = buyer.InternalID + "-mail";
            item.SlotPosition = 0;
            item.Dirty = true;
            SqlObjectDatabase sql = GameServer.Database as SqlObjectDatabase;
            bool buyerMail = false;
            bool sellerMail = false;
            if (sql != null)
                sellerMail = sql.SaveRowAndAddObjectsAtomically(item, purchase, proceeds);
            else
            {
                bool moved = GameServer.Database.SaveObject(item);
                if (moved)
                {
                    buyerMail = GameServer.Database.AddObject(purchase);
                    sellerMail = buyerMail && GameServer.Database.AddObject(proceeds);
                }
            }
            if (!sellerMail)
            {
                if (buyerMail) GameServer.Database.DeleteObject(purchase);
                item.OwnerID = oldOwner; item.SlotPosition = oldSlot; item.Dirty = true;
                if (sql == null) GameServer.Database.SaveObject(item);
                buyer.AddMoney(EMoneySource.MarketRefund, item, price, null);
                error = "Purchase could not be saved"; return false;
            }
            MarketCache.RemoveItem(searched);
            // Keep this account's live currency pool and character checkpoint in step with delivery.
            buyer.SaveIntoDatabase();
            AuditLogService.Record(buyer, AuditLogService.MarketItemBought, new { item = AuditLogService.SnapshotItem(item), sellerOwnerId = sellerId, purchasePrice = price });
            return true;
        }

        /// <param name="save">False when the caller claims several and saves the player once afterwards
        /// (<see cref="SaveAfterClaims"/>): a full player save per mail was most of claim-all's cost.</param>
        internal static bool Claim(BTPlayer player, DBMail mail, out string error, bool save = true)
        {
            error = null;
            if (mail != null) mail = GameServer.Database.FindObjectByKey<DBMail>(mail.ObjectId);
            if (mail == null || mail.IsClaimed || mail.OwnerID != player.InternalID || mail.Money < 0)
            { error = "Mail is unavailable"; return false; }
            DbInventoryItem attachment = null;
            eInventorySlot slot = eInventorySlot.Invalid;
            if (!string.IsNullOrEmpty(mail.ItemID))
            {
                attachment = GameServer.Database.FindObjectByKey<DbInventoryItem>(mail.ItemID);
                if (attachment == null || attachment.OwnerID != player.InternalID + "-mail")
                { error = "Mail attachment is unavailable"; return false; }
                slot = player.Inventory.FindFirstEmptySlot(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                if (slot == eInventorySlot.Invalid) { error = "Inventory full"; return false; }
            }
            mail.IsClaimed = true; mail.Dirty = true;
            if (!GameServer.Database.SaveObject(mail)) { mail.IsClaimed = false; error = "Cannot save mail claim"; return false; }
            if (attachment != null && !player.Inventory.AddItem(slot, GameInventoryItem.Create(attachment)))
            {
                mail.IsClaimed = false; mail.Dirty = true; GameServer.Database.SaveObject(mail);
                error = "Cannot deliver attachment"; return false;
            }
            if (mail.Money > 0) player.AddMoney(EMoneySource.Mail, mail.Money);
            if (save)
                SaveAfterClaims(player);
            AuditLogService.Record(player, AuditLogService.MarketMailClaimed, new { mailId = mail.ObjectId, mail.Money, mail.ItemID });
            return true;
        }

        internal static void SaveAfterClaims(BTPlayer player)
        {
            player.Inventory.SaveIntoDatabase(player.InternalID);
            player.SaveIntoDatabase();
        }

        internal static bool Unlist(BTPlayer player, string objectId, out string error)
        {
            error = null;
            DbInventoryItem item = null;
            foreach (DbInventoryItem candidate in MarketCache.SearchItems(new ItemQuery(Owner: player.InternalID + "-forsale")))
                if (candidate.ObjectId == objectId) { item = candidate; break; }
            if (item == null) { error = "Listing is no longer available"; return false; }
            eInventorySlot slot = player.Inventory.FindFirstEmptySlot(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            if (slot == eInventorySlot.Invalid) { error = "Inventory full"; return false; }
            int oldPrice = item.SellPrice;
            GameInventoryItem returned = GameInventoryItem.Create(item);
            if (!player.Inventory.AddItem(slot, returned)) { error = "Cannot return item"; return false; }
            MarketCache.RemoveItem(item);
            returned.SellPrice = 0; returned.ListedRealm = 0; returned.Dirty = true;
            GameServer.Database.SaveObject(returned);
            player.Inventory.SaveIntoDatabase(player.InternalID);
            AuditLogService.Record(player, AuditLogService.MarketItemUnlisted, new { item = AuditLogService.SnapshotItem(returned), listedPrice = oldPrice });
            return true;
        }
    }
}
