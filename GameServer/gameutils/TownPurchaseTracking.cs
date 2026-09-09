using System;
using DOL.Database;

namespace DOL.GS
{
    internal static class TownPurchaseTracking
    {
        /// <summary>
        /// Records town provenance on the actual recipients of a template purchase.
        /// Metadata is persisted with its inventory owner, never with the temporary source.
        /// </summary>
        public static bool AddToBackpack(IGameInventory inventory, DbInventoryItem source, int count, string townName)
        {
            const eInventorySlot first = eInventorySlot.FirstBackpack;
            const eInventorySlot last = eInventorySlot.LastBackpack;
            lock (inventory.Lock)
            {
                if (string.IsNullOrEmpty(townName))
                    return inventory.AddTemplate(source, count, first, last);

                Span<int> previousCounts = stackalloc int[(int)last - (int)first + 1];
                for (int slot = (int)first; slot <= (int)last; slot++)
                    previousCounts[slot - (int)first] = inventory.GetItem((eInventorySlot)slot)?.Count ?? 0;

                if (!inventory.AddTemplate(source, count, first, last))
                    return false;

                for (int slot = (int)first; slot <= (int)last; slot++)
                {
                    DbInventoryItem item = inventory.GetItem((eInventorySlot)slot);
                    if (item == null || item.Id_nb != source.Id_nb || item.Count <= previousCounts[slot - (int)first])
                        continue;

                    item.ItemData ??= new DbItemData { ObjectId = item.ObjectId };
                    item.ItemData.BoughtInTown = townName;
                    item.Dirty = true;
                }

                return true;
            }
        }
    }
}
