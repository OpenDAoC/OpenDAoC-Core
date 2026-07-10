using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using BlackthornLauncher;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.SalvageCalc;
using DOL.GS.Scripts;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
    [APIRoute(APIMethod.GET, "/backpackItems", "Get items in player's backpack")]
    public class GetBackpackItems : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            base.HandleRequest(c, taskCompletionSource);
            using var reader = new StreamReader(c.Request.Body);
            BTPlayer player = Player;
            if (player == null)
            {
                return;
            }


            TaskCompletionSource<object> completionSource = new(TaskCreationOptions.RunContinuationsAsynchronously);

            GameLoopService.Instance.Post(static state =>
            {
                var (player, completionSource) = state;

                try
                {
                    SalvageCalculator calc = new SalvageCalculator();
                    TrashLootSalvageCalculator trashCalc = new TrashLootSalvageCalculator();
                    List<AppInventoryItem> items = new List<AppInventoryItem>();
                    //foreach (var item in player.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
                    foreach (var item in player.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
                    {
                        AppInventoryItem appItem = new AppInventoryItem(item);
                        appItem.slot = item.SlotPosition;
                        DbInventoryItem salvageBasis = item;

                        SalvageReturn salvageReturn = null;
                        if (appItem.isTrash)
                        {
                            salvageReturn = trashCalc.GetSalvage(player, item);
                        } else
                        {
                            salvageReturn = calc.GetSalvage(player, salvageBasis, false);
                        }
                        if (!string.IsNullOrEmpty(salvageReturn.ID) && salvageReturn.Count >= 1)
                        {
                            DbItemTemplate materialItem = StartDbCache.GetItemTemplate(salvageReturn.ID);
                            if (materialItem == null) continue;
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
            }, (Player, completionSource));

            await c.Response.WriteAsJsonAsync(await completionSource.Task);
            taskCompletionSource.SetResult();
        }
    }
}
