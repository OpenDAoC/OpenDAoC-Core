using System;
using System.Collections.Generic;
using DOL.Database;

namespace DOL.GS
{
    public class TreasureChestKey : GameInventoryItem
    {
        public TreasureChestKey() { }
        public TreasureChestKey(DbItemTemplate template) : base(template) { }
        public TreasureChestKey(DbItemUnique template) : base(template) { }
        public TreasureChestKey(DbInventoryItem item) : base(item)
        {
            OwnerID = item.OwnerID;
            ObjectId = item.ObjectId;
        }

        public override bool Use(GamePlayer player) => LootChest.TryGuideKeyHolder(player, this);

        // Run once while loading the template cache, before inventories are constructed.
        // Persist the ClassType so keys already in bags also load as TreasureChestKey.
        public static void UpgradeTemplates(List<DbItemTemplate> templates)
        {
            List<DbItemTemplate> changed = new();
            List<bool> previousAllowUpdates = new();
            try
            {
                foreach (DbItemTemplate template in templates)
                {
                    if (!string.Equals(template.PackageID, "Treasure_chest_keys", StringComparison.OrdinalIgnoreCase) &&
                        !(template.Id_nb?.StartsWith("treasure_", StringComparison.OrdinalIgnoreCase) == true &&
                          template.Id_nb.EndsWith("_key", StringComparison.OrdinalIgnoreCase)))
                        continue;

                    string description = LootChest.GetKeyDescription(template.Id_nb, template.Name);
                    if (template.ClassType == typeof(TreasureChestKey).FullName && template.Description == description)
                        continue;
                    previousAllowUpdates.Add(template.AllowUpdate);
                    changed.Add(template);
                    template.AllowUpdate = true;
                    template.ClassType = typeof(TreasureChestKey).FullName;
                    template.Description = description;
                }
                if (changed.Count > 0 && !GameServer.Database.SaveObject(changed))
                    throw new InvalidOperationException("Could not upgrade treasure chest key templates.");
            }
            finally
            {
                for (int i = 0; i < changed.Count; i++)
                    changed[i].AllowUpdate = previousAllowUpdates[i];
            }
        }
    }
}
