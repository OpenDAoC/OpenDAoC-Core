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
        private const string DiamondSealsMerchantClassType = "DOL.GS.Scripts.OFMerchant";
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
            EnsureMedallionMerchantsUseDiamondSeals();
        }

        private static void EnsureItemTemplate()
        {
            DbItemTemplate template = GameServer.Database.FindObjectByKey<DbItemTemplate>(ItemId);

            if (template == null)
            {
                GameServer.Database.AddObject(CreateItemTemplate());
                log.Info("Added Darkness Seals Port medallion item template.");
                return;
            }

            template.AllowUpdate = true;
            bool changed = false;

            UpdateIfNeeded(template.Name, ItemName, value => template.Name = value, ref changed);
            UpdateIfNeeded(template.Level, 0, value => template.Level = value, ref changed);
            UpdateIfNeeded(template.Object_Type, (int)eObjectType.Magical, value => template.Object_Type = value, ref changed);
            UpdateIfNeeded(template.Item_Type, (int)eInventorySlot.Mythical, value => template.Item_Type = value, ref changed);
            UpdateIfNeeded(template.Model, 101, value => template.Model = value, ref changed);
            UpdateIfNeeded(template.Extension, (byte)0, value => template.Extension = value, ref changed);
            UpdateIfNeeded(template.Realm, 0, value => template.Realm = value, ref changed);
            UpdateIfNeeded(template.Price, ItemPrice, value => template.Price = value, ref changed);
            UpdateIfNeeded(template.MaxCount, 1, value => template.MaxCount = value, ref changed);
            UpdateIfNeeded(template.PackSize, 1, value => template.PackSize = value, ref changed);
            UpdateIfNeeded(template.IsPickable, true, value => template.IsPickable = value, ref changed);
            UpdateIfNeeded(template.IsDropable, true, value => template.IsDropable = value, ref changed);
            UpdateIfNeeded(template.IsTradable, true, value => template.IsTradable = value, ref changed);
            UpdateIfNeeded(template.CanDropAsLoot, true, value => template.CanDropAsLoot = value, ref changed);
            UpdateIfNeeded(template.Quality, 100, value => template.Quality = value, ref changed);
            UpdateIfNeeded(template.Durability, 1, value => template.Durability = value, ref changed);
            UpdateIfNeeded(template.MaxDurability, 1, value => template.MaxDurability = value, ref changed);
            UpdateIfNeeded(template.Condition, 1, value => template.Condition = value, ref changed);
            UpdateIfNeeded(template.MaxCondition, 1, value => template.MaxCondition = value, ref changed);
            UpdateIfNeeded(template.PackageID ?? string.Empty, PackageId, value => template.PackageID = value, ref changed);
            UpdateIfNeeded(template.ClassType ?? string.Empty, string.Empty, value => template.ClassType = value, ref changed);
            UpdateIfNeeded(template.Description ?? string.Empty, Description, value => template.Description = value, ref changed);

            if (!changed)
                return;

            GameServer.Database.SaveObject(template);
            log.Info("Updated Darkness Seals Port medallion item template.");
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
                {
                    if (existingListing.StockCount != 0)
                    {
                        existingListing.StockCount = 0;
                        GameServer.Database.SaveObject(existingListing);
                        log.InfoFormat("Updated Darkness Seals Port medallion stock count for merchant list {0}.", itemListId);
                    }

                    continue;
                }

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

        private static void EnsureMedallionMerchantsUseDiamondSeals()
        {
            var merchants = GameServer.Database.SelectObjects<DbMob>(
                DB.Column("ItemsListTemplateID").IsIn(MerchantItemLists)).ToList();

            foreach (DbMob merchant in merchants)
            {
                if (string.Equals(merchant.ClassType, DiamondSealsMerchantClassType, StringComparison.Ordinal))
                    continue;

                string oldClassType = merchant.ClassType;
                merchant.ClassType = DiamondSealsMerchantClassType;
                GameServer.Database.SaveObject(merchant);

                log.InfoFormat("Updated OF medallion merchant {0} in region {1} from class type {2} to {3}.",
                    merchant.Name,
                    merchant.Region,
                    oldClassType,
                    DiamondSealsMerchantClassType);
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

        private static void UpdateIfNeeded<T>(T currentValue, T expectedValue, Action<T> setter, ref bool changed)
        {
            if (EqualityComparer<T>.Default.Equals(currentValue, expectedValue))
                return;

            setter(expectedValue);
            changed = true;
        }
    }
}
