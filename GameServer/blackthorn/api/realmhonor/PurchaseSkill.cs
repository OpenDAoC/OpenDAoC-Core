using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using BlackthornLauncher;
using DOL.Database;
using log4net;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
    public class PurchaseSkill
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
            Dto dto = JsonConvert.DeserializeObject<Dto>(body);
            foreach (var sss in RealmHonor.Skills)
            {
                Console.WriteLine($"{sss.Name}  -  {sss.Type.ToString()}");
            }

            var skill = RealmHonor.Skills.Where(a => (int)a.Type == dto.type).FirstOrDefault();
            if (skill == null)
            { 
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "no skill found"
                });
                return;
            }
            player.PurchaseSkill(skill);

            await c.Response.WriteAsJsonAsync(new
            {
                success = true, 
            });
        }
    }
    public class Dto
    {
        public int type { get;
            set;
        }
    }
}
