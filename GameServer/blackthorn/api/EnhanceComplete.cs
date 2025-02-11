using System.IO;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;
using System.Threading.Tasks;
using BlackthornLauncher;
using DOL.Database;
using log4net;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;
using DOL.GS.API;

namespace DOL.GS
{
    public class EnhanceComplete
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
            EnhanceCompleteDto dto = JsonConvert.DeserializeObject<EnhanceCompleteDto>(body);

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


            DbInventoryItem dbItem = player?.Inventory.AllItems.Where(A => A.ObjectId == dto.itemId).FirstOrDefault();
            if (dbItem == null)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "Item or player not found"
                });
                return;
            }
            AbstractCraftingSkill craftSkill = CraftingMgr.getSkillbyEnum(player.CraftingPrimarySkill);
            GameInventoryItem item = dbItem as GameInventoryItem;
            EnhancementResult response = craftSkill.HandleEnhancement(player, item, EnhancementManager.GetSecondaries(player.CraftingPrimarySkill), dto.barsId);
            await c.Response.WriteAsJsonAsync(response);
        }
    }
    public class EnhanceCompleteDto
    {
        public string player
        {
            get;
            set;
        }
        public string itemId
        {
            get;
            set;
        }
        public string barsId
        {
            get;
            set;
        }
    }



}
