using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using BlackthornLauncher;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.SalvageCalc;
using Microsoft.AspNetCore.Http;

namespace DOL.GS
{
    [APIRoute(APIMethod.GET, "/inventory/consignment-merchant", "Get contents of the consignment merchant the player is currently targeting (requires manage permission)")]
    public class GetTargetedConsignmentMerchantItems : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (Player == null)
                return;

            TaskCompletionSource<object> completionSource = new(TaskCreationOptions.RunContinuationsAsynchronously);

            GameLoopService.Instance.Post(static state =>
            {
                var (player, completionSource) = state;

                try
                {
                    if (player.TargetObject is not GameConsignmentMerchant merchant || !merchant.HasPermissionToMove(player))
                    {
                        completionSource.SetResult(new
                        {
                            success = false,
                            error = "You must target a consignment merchant you can manage."
                        });
                        return;
                    }

                    SalvageCalculator calc = new();
                    TrashLootSalvageCalculator trashCalc = new();
                    List<AppInventoryItem> items = new();

                    foreach (DbInventoryItem item in merchant.GetClientInventory(player).Values)
                        items.Add(AppInventoryItemFactory.Build(player, item, item.SlotPosition, calc, trashCalc, useBaseSellPrice: true));

                    completionSource.SetResult(new
                    {
                        success = true,
                        houseNumber = merchant.HouseNumber,
                        money = merchant.TotalMoney,
                        revision = player.WebSocket?.Revisions.Current(InventoryContainerKey.ForConsignmentMerchant(merchant.HouseNumber)) ?? 0,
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
