using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using BlackthornLauncher;
using DOL.Database;
using DOL.GS.Commands;
using log4net;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
    public class SalvageItems
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        public static async Task Handle(HttpContext c)
        {
            using var reader = new StreamReader(c.Request.Body);
            var body = await reader.ReadToEndAsync();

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

            SalvageItemsDto dto = JsonConvert.DeserializeObject<SalvageItemsDto>(body);

            //log.Info($"API CreateMacroDto SalvageItemsDto {dto.objectIds.Count} objectIds");
            if (dto.objectIds.Count <= 0)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "missing data"
                });
                return;
            }
            BTPlayer player = BlackthornWebSocket.GetPlayerFromToken(btToken);
            if (player == null)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "no player found"
                });
                return;
            }

            var items = player.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack).Where(a => dto.objectIds.Contains(a.ObjectId)).ToList();
            Console.WriteLine("Salvaging " + items.Count + " items");
            player.SalvageItemList(items);

            await c.Response.WriteAsJsonAsync(new
            {
                success = true,
            });
        }
    }
    public class SalvageItemsDto
    {
        public List<string> objectIds
        {
            get;
            set;
        }
    }
}
