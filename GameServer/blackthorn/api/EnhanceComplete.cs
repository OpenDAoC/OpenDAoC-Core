using System.IO;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;
using System.Threading.Tasks;
using BlackthornLauncher;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using log4net;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
    [APIRoute(APIMethod.POST, "/enhance/complete", "Complete item enhancement", runOnGameLoop: true)]
    public class EnhanceComplete : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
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

            BTPlayer enhancerPlayer = BlackthornWebSocket.GetPlayerFromToken(btToken);
            if (enhancerPlayer == null)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "no enhancerPlayer found"
                });
                return;
            }
            BTPlayer playerWithItemBeingEnhanced = enhancerPlayer.GetPlayersInRadius(500).Where(a => dto.player == a.Name).FirstOrDefault() as BTPlayer;
         

            DbInventoryItem dbItem = playerWithItemBeingEnhanced?.Inventory.AllItems.Where(A => A.ObjectId == dto.itemId).FirstOrDefault();
            if (dbItem == null)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "Item or player not found"
                });
                return;
            }
            GameLoopService.Instance.Post(static async state =>
            {
                var (context, taskCompletionSource, dbItem, enhancerPlayer, playerWithItemBeingEnhanced, craftSkillValue) = state;
                AbstractCraftingSkill craftSkill = CraftingMgr.getSkillbyEnum(craftSkillValue);
                GameInventoryItem item = dbItem as GameInventoryItem; 
                EnhancementResult response = craftSkill.HandleEnhancement(enhancerPlayer, playerWithItemBeingEnhanced, item, EnhancementManager.GetSecondaries(craftSkillValue));
                await context.Response.WriteAsJsonAsync(response);
                taskCompletionSource.SetResult();
            }, (c, taskCompletionSource, dbItem, enhancerPlayer, playerWithItemBeingEnhanced, dto.craftSkillValue));
            await taskCompletionSource.Task;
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
        public eCraftingSkill craftSkillValue
        {
            get;
            set;
        }
    }



}
