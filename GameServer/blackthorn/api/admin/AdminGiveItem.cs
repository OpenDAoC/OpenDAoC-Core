using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Mail;
using System.Reflection;
using System.Threading.Tasks;
using BlackthornLauncher;
using DOL.Database;
using DOL.GS.API;
using log4net;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
    public class AdminGiveItem
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        static Dictionary<string, object> cache = new();
        private readonly PasswordVerification _passwordVerification;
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

            BTPlayer player = BlackthornWebSocket.GetPlayerFromToken(btToken);
            if (player == null && player.Client.Account.PrivLevel < (uint)ePrivLevel.GM)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "no player found"
                });
                return;
            } 
            AdminGiveItemDto dto = JsonConvert.DeserializeObject<AdminGiveItemDto>(body);
            DbItemTemplate item = GameServer.Database.FindObjectByKey<DbItemTemplate>(dto.id_nb);
            if (item != null)
            {
                GameInventoryItem inventoryItem = new GameInventoryItem(item);

                player.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, inventoryItem);
            }


             
            await c.Response.WriteAsJsonAsync(new
            {
                success = true
            }); ;
        }
    }
    class AdminGiveItemDto
    {

        public string id_nb
        {
            get;
            set;
        }

    }
}
