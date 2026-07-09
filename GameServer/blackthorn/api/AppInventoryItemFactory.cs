using DOL.Database;
using DOL.GS.API;
using DOL.GS.SalvageCalc;
using DOL.GS.Scripts;

namespace DOL.GS
{
    /// <summary>
    /// Builds <see cref="AppInventoryItem"/> instances (including salvage info) for the BT UI.
    /// Shared by the inventory/vault API routes and the WebSocket partial-update builders.
    /// </summary>
    public static class AppInventoryItemFactory
    {
        // `useBaseSellPrice` returns the item's raw SellPrice instead of the buyer-facing price (which the
        // AppInventoryItem constructor inflates by MARKET_FEE_PERCENT). Use it for consignment-merchant
        // owner views, where the seller wants to see the price they set and will receive.
        public static AppInventoryItem Build(GamePlayer player, DbInventoryItem item, int slot, SalvageCalculator calc, TrashLootSalvageCalculator trashCalc, bool useBaseSellPrice = false)
        {
            AppInventoryItem appItem = new AppInventoryItem(item);
            appItem.slot = slot;

            if (useBaseSellPrice)
                appItem.sellPrice = item.SellPrice;

            SalvageReturn salvageReturn = appItem.isTrash
                ? trashCalc.GetSalvage(player, item)
                : calc.GetSalvage(player, item, false);

            if (!string.IsNullOrEmpty(salvageReturn.ID) && salvageReturn.Count >= 1)
            {
                DbItemTemplate materialItem = StartDbCache.GetItemTemplate(salvageReturn.ID);
                if (materialItem != null)
                {
                    appItem.salvage = new AppInventoryItemSalvageReturn()
                    {
                        count = salvageReturn.Count * appItem.count,
                        id_nb = salvageReturn.ID,
                        model = materialItem.Model,
                        name = materialItem.Name,
                        craftSkill = CraftingMgr.GetSkillFriendlyName(appItem.isTrash
                            ? TrashLootSalvageCalculator.GetCraftSkillForLoot(item)
                            : CraftingMgr.GetSecondaryCraftingSkillToWorkOnItem(item))
                    };
                }
            }

            return appItem;
        }
    }
}
