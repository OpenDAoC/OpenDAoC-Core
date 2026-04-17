using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using BlackthornLauncher;
using DOL.Database;
using DOL.Events;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.PacketHandler;
using log4net;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
    [APIRoute(APIMethod.POST, "/choose-craft-skill", "Choose craft skill", runOnGameLoop: true)]
    public class ChooseCraftSkill : InGameRouteHandler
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

            ChooseCraftSkillDto dto = JsonConvert.DeserializeObject<ChooseCraftSkillDto>(body);
            List<eCraftingSkill> validSkills = new List<eCraftingSkill>() { 
                eCraftingSkill.WeaponCrafting,
            eCraftingSkill.Alchemy,
            eCraftingSkill.ArmorCrafting,
            eCraftingSkill.SpellCrafting,
            eCraftingSkill.Fletching,
            eCraftingSkill.Tailoring
            };

            log.Info($"API ChooseCraftSkillDto {dto.craftSkill}");
            if (!validSkills.Contains(dto.craftSkill))
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "Invalid craftskill"
                });
                return;
            }
            BTPlayer player = BlackthornWebSocket.GetPlayerFromToken(btToken);
            if (player == null)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "no player foun d"
                });
                return;
            }
            /*
            if (player.CraftingPrimarySkill != eCraftingSkill.BasicCrafting)
            {

                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "can not change"
                });
                return;
            }*/
            if (!player.TryChangePrimaryCraftingSkill(dto.craftSkill, out string failureMessage, out _))
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = failureMessage
                });
                return;
            }

            player.Out.SendUpdatePlayer();
            player.Out.SendUpdateCraftingSkills();
            player.OnDoAction(EPlayerAction.CraftItem, new ChooseCraftingSkillEventArgs(player.CraftingPrimarySkill));
            await c.Response.WriteAsJsonAsync(new
            {
                success = true,
            });
        }
    }
    public class ChooseCraftSkillDto
    {
        public eCraftingSkill craftSkill
        {
            get;
            set;
        }
    }
}
