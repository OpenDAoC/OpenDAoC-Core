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
    [APIRoute(APIMethod.GET, "/inventory/house-vault", "Get contents of the house vault the player is currently targeting")]
    public class GetTargetedHouseVaultItems : InGameRouteHandler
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
                    if (player.TargetObject is not GameHouseVault vault || !vault.CanView(player))
                    {
                        completionSource.SetResult(new
                        {
                            success = false,
                            error = "You must target a house vault you can view."
                        });
                        return;
                    }

                    SalvageCalculator calc = new();
                    TrashLootSalvageCalculator trashCalc = new();
                    List<AppInventoryItem> items = new();

                    foreach (DbInventoryItem item in vault.GetClientInventory(player).Values)
                        items.Add(AppInventoryItemFactory.Build(player, item, item.SlotPosition, calc, trashCalc));

                    int houseNumber = vault.CurrentHouse?.HouseNumber ?? 0;

                    completionSource.SetResult(new
                    {
                        success = true,
                        houseNumber,
                        vaultIndex = vault.Index,
                        revision = player.WebSocket?.Revisions.Current(InventoryContainerKey.ForHouseVault(houseNumber, vault.Index)) ?? 0,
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
