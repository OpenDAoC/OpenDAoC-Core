using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using BlackthornLauncher;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.SalvageCalc;
using Microsoft.AspNetCore.Http;

namespace DOL.GS
{
    [APIRoute(APIMethod.GET, "/inventory", "Get items in player's inventory and optionally vault", runOnGameLoop: true)]
    public class GetInventoryItems : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            base.HandleRequest(c, taskCompletionSource);
            BTPlayer player = Player;
            if (player == null)
            {
                return;
            }

            // Check for includeVault query parameter
            bool includeVault = false;
            if (c.Request.Query.TryGetValue("includeVault", out var vaultParam))
            {
                bool.TryParse(vaultParam, out includeVault);
            }

            GameLoopService.Instance.Post(static async state =>
            {
                var (context, player, taskCompletionSource, includeVault) = state;
                SalvageCalculator calc = new SalvageCalculator();
                TrashLootSalvageCalculator trashCalc = new TrashLootSalvageCalculator();
                List<AppInventoryItem> items = new List<AppInventoryItem>();

                var firstBackpackSlot = (int)eInventorySlot.FirstBackpack;
                var lastBackpackSlot = (int)eInventorySlot.LastBackpack;
                var firstVaultSlot = (int)eInventorySlot.FirstVault;
                var lastVaultSlot = (int)eInventorySlot.LastVault;

                IEnumerable<DbInventoryItem> itemsToProcess = includeVault
                    ? player.Inventory.GetItemRange(eInventorySlot.FirstVault, eInventorySlot.LastVault)
                    : player.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);

                foreach (var item in itemsToProcess)
                {
                    AppInventoryItem appItem = new AppInventoryItem(item);
                    appItem.slot = item.SlotPosition;
                    DbInventoryItem salvageBasis = item;
                    
                    // Mark vault items for UI badges/logic.
                    if (item.SlotPosition >= firstVaultSlot && item.SlotPosition <= lastVaultSlot)
                    {
                        appItem.isVaultItem = true;
                    }

                    SalvageReturn salvageReturn = appItem.isTrash
                        ? trashCalc.GetSalvage(player, item)
                        : calc.GetSalvage(player, salvageBasis, false);

                    if (!string.IsNullOrEmpty(salvageReturn.ID) && salvageReturn.Count >= 1)
                    {
                        DbItemTemplate materialItem = GameServer.Database.FindObjectByKey<DbItemTemplate>(salvageReturn.ID);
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
                                    : CraftingMgr.GetSecondaryCraftingSkillToWorkOnItem(salvageBasis))
                            };
                        }
                    }

                    items.Add(appItem);
                }

                await context.Response.WriteAsJsonAsync(new
                {
                    success = true,
                    items
                });
                taskCompletionSource.SetResult();
            }, (context: c, Player, taskCompletionSource, includeVault));

            await taskCompletionSource.Task;
        }
    }
}
