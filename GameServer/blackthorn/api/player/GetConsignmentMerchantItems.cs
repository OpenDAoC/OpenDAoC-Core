using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using BlackthornLauncher;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.Housing;
using DOL.GS.SalvageCalc;
using Microsoft.AspNetCore.Http;

namespace DOL.GS
{
    [APIRoute(APIMethod.GET, "/inventory/consignment-merchants", "Get contents of the player's personal and guild consignment merchants (requires manage permission)")]
    public class GetConsignmentMerchantItems : InGameRouteHandler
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
                    SalvageCalculator calc = new();
                    TrashLootSalvageCalculator trashCalc = new();
                    List<object> merchants = new();

                    AddMerchant(player, HouseMgr.GetHouseByPlayer(player), "personal", calc, trashCalc, merchants);
                    AddMerchant(player, HouseMgr.GetGuildHouseByPlayer(player), "guild", calc, trashCalc, merchants);

                    completionSource.SetResult(new
                    {
                        success = true,
                        merchants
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

        private static void AddMerchant(BTPlayer player, House house, string source, SalvageCalculator calc, TrashLootSalvageCalculator trashCalc, List<object> merchants)
        {
            GameConsignmentMerchant merchant = house?.ConsignmentMerchant;

            // A consignment merchant's item list is only exposed to players who can remove items from it.
            if (merchant == null || !merchant.HasPermissionToMove(player))
                return;

            List<AppInventoryItem> items = new();

            foreach (DbInventoryItem item in merchant.GetClientInventory(player).Values)
                items.Add(AppInventoryItemFactory.Build(player, item, item.SlotPosition, calc, trashCalc, useBaseSellPrice: true));

            merchants.Add(new
            {
                source,
                houseNumber = merchant.HouseNumber,
                money = merchant.TotalMoney,
                revision = player.WebSocket?.Revisions.Current(InventoryContainerKey.ForConsignmentMerchant(merchant.HouseNumber)) ?? 0,
                items
            });
        }
    }
}
