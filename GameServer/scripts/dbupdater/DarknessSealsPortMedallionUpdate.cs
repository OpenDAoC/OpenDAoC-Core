using System;
using System.Collections.Generic;
using System.Linq;
using DOL.Database;

namespace DOL.GS.DatabaseUpdate
{
    [DatabaseUpdate]
    public class DarknessSealsPortMedallionUpdate : IDatabaseUpdater
    {
        private const string ItemId = "darkness_seals_port";
        private const string ItemName = "Darkness Falls";
        private const string PackageId = "Atlas OF Necklace";
        private const string Description = "Wear this necklace on a Portal Pad to be teleported to your realm's Darkness Falls entrance.";
        private const long ItemPrice = 5;
        private const int MerchantPage = 0;
        private const int PreferredMerchantSlot = 5;
        private const int MerchantSlotsPerPage = 30;

        private static readonly string[] MerchantItemLists =
        [
            "OFMerchant_Alb",
            "OFMerchant_Mid",
            "OFMerchant_Hib"
        ];

        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public void Update()
        {
            EnsureItemTemplate();
            EnsureMerchantItems();
        }

        private static void EnsureItemTemplate()
        {
            DbItemTemplate template = GameServer.Database.FindObjectByKey<DbItemTemplate>(ItemId);

            if (template == null)
            {
                GameServer.Database.AddObject(CreateItemTemplate());
                log.Info("Added Darkness Seals Port medallion item template.");
            }
        }

        private static DbItemTemplate CreateItemTemplate()
        {
            return new DbItemTemplate
            {
                AllowUpdate = true,
                Id_nb = ItemId,
                Name = ItemName,
                Level = 0,
                Object_Type = (int)eObjectType.Magical,
                Item_Type = (int)eInventorySlot.Mythical,
                Model = 101,
                Extension = 0,
                Realm = 0,
                Price = ItemPrice,
                MaxCount = 1,
                PackSize = 1,
                IsPickable = true,
                IsDropable = true,
                IsTradable = true,
                CanDropAsLoot = true,
                Quality = 100,
                Durability = 1,
                MaxDurability = 1,
                Condition = 1,
                MaxCondition = 1,
                PackageID = PackageId,
                ClassType = string.Empty,
                Description = Description
            };
        }

        private static void EnsureMerchantItems()
        {
            var merchantItems = GameServer.Database.SelectObjects<DbMerchantItem>(
                DB.Column("ItemListID").IsIn(MerchantItemLists)).ToList();

            foreach (string itemListId in MerchantItemLists)
            {
                DbMerchantItem existingListing = merchantItems.FirstOrDefault(item =>
                    string.Equals(item.ItemListID, itemListId, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(item.ItemTemplateID, ItemId, StringComparison.OrdinalIgnoreCase));

                if (existingListing != null)
                    continue;

                int slot = GetMerchantSlot(itemListId, merchantItems);

                DbMerchantItem merchantItem = new DbMerchantItem
                {
                    ItemListID = itemListId,
                    ItemTemplateID = ItemId,
                    PageNumber = MerchantPage,
                    SlotPosition = slot,
                    StockCount = 0
                };

                GameServer.Database.AddObject(merchantItem);
                merchantItems.Add(merchantItem);

                log.InfoFormat("Added Darkness Seals Port medallion to merchant list {0} page {1} slot {2}.", itemListId, MerchantPage, slot);
            }
        }

        private static int GetMerchantSlot(string itemListId, IReadOnlyCollection<DbMerchantItem> merchantItems)
        {
            if (!IsMerchantSlotUsed(itemListId, merchantItems, PreferredMerchantSlot))
                return PreferredMerchantSlot;

            for (int slot = 0; slot < MerchantSlotsPerPage; slot++)
            {
                if (!IsMerchantSlotUsed(itemListId, merchantItems, slot))
                    return slot;
            }

            log.WarnFormat("No empty OF medallion merchant slot found for {0}; using preferred slot {1}.", itemListId, PreferredMerchantSlot);
            return PreferredMerchantSlot;
        }

        private static bool IsMerchantSlotUsed(string itemListId, IEnumerable<DbMerchantItem> merchantItems, int slot)
        {
            return merchantItems.Any(item =>
                string.Equals(item.ItemListID, itemListId, StringComparison.OrdinalIgnoreCase) &&
                item.PageNumber == MerchantPage &&
                item.SlotPosition == slot);
        }
    }
}
