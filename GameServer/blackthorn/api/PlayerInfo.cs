using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using BlackthornLauncher;
using DOL.Database;
using DOL.GS.PacketHandler;
using log4net;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
    public class PlayerInfo
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        public static async Task Handle(HttpContext c)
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
           
            await c.Response.WriteAsJsonAsync(new
            {
                level = player.Level,
                realm = (int)player.Realm,
                craftSkillType = (int)player.CraftingPrimarySkill,
                craftSkill = CraftingMgr.GetSkillFriendlyName(player.CraftingPrimarySkill),
                craftSkillValue = player.GetCraftingSkillValue(player.CraftingPrimarySkill),
                metalworking = player.GetCraftingSkillValue(eCraftingSkill.MetalWorking),
                clothworking = player.GetCraftingSkillValue(eCraftingSkill.ClothWorking),
                woodworking = player.GetCraftingSkillValue(eCraftingSkill.WoodWorking),
                craftSkills = player.CraftingSkills,
            });
        }
    }
}
