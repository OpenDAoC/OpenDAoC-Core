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
    [APIRoute(APIMethod.POST, "/enhance/preview", "Preview item enhancement", runOnGameLoop: true)]
    public class EnhancePreview : InGameRouteHandler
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
            EnhancePreviewDto dto = JsonConvert.DeserializeObject<EnhancePreviewDto>(body);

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

            eCraftingSkill selectedSkill = player.CraftingPrimarySkill;
            AbstractCraftingSkill craftSkill = CraftingMgr.getSkillbyEnum(selectedSkill);
            List<DbInventoryItem> enhancerItems = player.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack).Where(a => GlobalConstants.IsArmor(a.Object_Type) || GlobalConstants.IsWeapon(a.Object_Type)||GlobalConstants.IsInstrument(a.Object_Type)).ToList();
            EnhancePlayer enhancer = new EnhancePlayer()
            {
                Name = player.Name,
                Id = player.ObjectId,
                Items = enhancerItems.Select(a => new EnhanceItem(a, player, player, selectedSkill)).ToList()
            };

            List<GamePlayer> enhancePlayers = player.GetPlayersInRadius(500).ToList();
            enhancePlayers.Add(player);
            
            if (string.IsNullOrEmpty(dto.player))
            {
                dto.player = player.Name;
            }
            BTPlayer playerToEnhance = enhancePlayers.Where(a => a.Name == dto.player).OfType<BTPlayer>().FirstOrDefault();
            DbInventoryItem dbItem = playerToEnhance?.Inventory.AllItems.Where(A => A.ObjectId == dto.itemId).FirstOrDefault();
            if (dbItem == null)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = $"Item or player not found {playerToEnhance.Name}"
                });
                return;
            }
            GameInventoryItem item = new GameInventoryItem(dbItem);

            GameLoopService.Instance.Post(static async state =>
            {
                var (context, taskCompletionSource, item, craftSkill, enhancerPlayer, playerToEnhance) = state;

                EnhancementPreviewResponse response = craftSkill.PreviewEnhancement(enhancerPlayer, item, false, true, playerToEnhance);
                await context.Response.WriteAsJsonAsync(response);
                taskCompletionSource.SetResult();
            }, (c, taskCompletionSource, item, craftSkill, player, playerToEnhance));
            await taskCompletionSource.Task;
        }
    }
    public class EnhancePreviewDto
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
    }



}
