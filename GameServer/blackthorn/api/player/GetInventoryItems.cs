using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using BlackthornLauncher;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.SalvageCalc;
using DOL.GS.Scripts;
using Microsoft.AspNetCore.Http;

namespace DOL.GS
{
    [APIRoute(APIMethod.GET, "/inventory", "Get items in player's inventory and optionally vault")]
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

            TaskCompletionSource<object> completionSource = new(TaskCreationOptions.RunContinuationsAsynchronously);

            GameLoopService.Instance.Post(static state =>
            {
                var (player, includeVault, completionSource) = state;

                try
                {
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
                                        : CraftingMgr.GetSecondaryCraftingSkillToWorkOnItem(salvageBasis))
                                };
                            }
                        }

                        items.Add(appItem);
                    }

                    completionSource.SetResult(new
                    {
                        success = true,
                        items
                    });
                }
                catch (Exception e)
                {
                    completionSource.SetException(e);
                }
            }, (Player, includeVault, completionSource));

            await c.Response.WriteAsJsonAsync(await completionSource.Task);
            taskCompletionSource.SetResult();
        }
    }
}
