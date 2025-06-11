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
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
    [APIRoute(APIMethod.GET, "/backpackItems", "Get items in player's backpack", runOnGameLoop: true)]
    public class GetBackpackItems : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            using var reader = new StreamReader(c.Request.Body);

            string btToken = c.Request.Headers["BT"];
            if (string.IsNullOrEmpty(btToken))
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "no auth"
                });
                return;
            }
            
            GamePlayer player = BlackthornWebSocket.GetPlayerFromToken(btToken);
            if (player == null)
            {
                Console.WriteLine($"BlackthornWebSocket.AccountTokens {BlackthornWebSocket.AccountTokens.Count}");
                foreach (var token in BlackthornWebSocket.AccountTokens)
                {
                    Console.WriteLine($"{token.Key}");
                    Console.WriteLine($"        {token.Value}");
                }
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "no player found"
                });
                return;
            }
            
            SalvageCalculator calc = new SalvageCalculator();
            TrashLootSalvageCalculator trashCalc = new TrashLootSalvageCalculator();
            List<AppInventoryItem> items = new List<AppInventoryItem>();
            foreach (var item in player.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
            {
                AppInventoryItem appItem = new AppInventoryItem(item);
                appItem.slot = item.SlotPosition;
                var salvageReturn = calc.GetSalvage(player, item, false);
                if (appItem.isTrash)
                {
                    salvageReturn = trashCalc.GetSalvage(player, item);
                }
                if (!string.IsNullOrEmpty(salvageReturn.ID) && salvageReturn.Count >= 1)
                {
                    DbItemTemplate materialItem = GameServer.Database.FindObjectByKey<DbItemTemplate>(salvageReturn.ID);
                    if (materialItem == null) continue;
                    appItem.salvage = new AppInventoryItemSalvageReturn()
                    {
                        count = salvageReturn.Count,
                        id_nb = salvageReturn.ID,
                        model = materialItem.Model,
                        name = materialItem.Name,
                        craftSkill = CraftingMgr.GetSkillFriendlyName(TrashLootSalvageCalculator.GetCraftSkillForLoot(item))
                    };
                }
                items.Add(appItem);
            }
            
            await c.Response.WriteAsJsonAsync(new
            {
                success = true,
                items
            });
        }
    }
}
