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
    [APIRoute(APIMethod.GET, "/inventory/house-vaults", "Get contents of all personal and guild house vaults the player can view")]
    public class GetHouseVaultItems : InGameRouteHandler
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
                    List<object> vaults = new();

                    AddHouseVaults(player, HouseMgr.GetHouseByPlayer(player), "personal", calc, trashCalc, vaults);
                    AddHouseVaults(player, HouseMgr.GetGuildHouseByPlayer(player), "guild", calc, trashCalc, vaults);

                    completionSource.SetResult(new
                    {
                        success = true,
                        vaults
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

        private static void AddHouseVaults(BTPlayer player, House house, string source, SalvageCalculator calc, TrashLootSalvageCalculator trashCalc, List<object> vaults)
        {
            if (house == null)
                return;

            foreach (var pair in house.HouseVaults)
            {
                GameHouseVault vault = pair.Value;

                if (vault == null || !vault.CanView(player))
                    continue;

                List<AppInventoryItem> items = new();

                foreach (DbInventoryItem item in vault.GetClientInventory(player).Values)
                    items.Add(AppInventoryItemFactory.Build(player, item, item.SlotPosition, calc, trashCalc));

                vaults.Add(new
                {
                    source,
                    houseNumber = house.HouseNumber,
                    vaultIndex = vault.Index,
                    revision = player.WebSocket?.Revisions.Current(InventoryContainerKey.ForHouseVault(house.HouseNumber, vault.Index)) ?? 0,
                    items
                });
            }
        }
    }
}
