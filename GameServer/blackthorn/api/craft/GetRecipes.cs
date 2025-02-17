using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using BlackthornLauncher;
using DOL.Database;
using DOL.GS.GameEvents;
using log4net;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
    public class GetRecipes
    {
        class Dto
        {
            public int type
            {
                get;
                set;
            }
            public int realm
            {
                get;
                set;
            }
        }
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
            Dto dto = JsonConvert.DeserializeObject<Dto>(body); 
            var existing = DumpCraftingData.SkillData.Find(a => a.type == dto.type && a.realm == dto.realm);
            if (existing == null)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                });
                return;
            }
            await c.Response.WriteAsJsonAsync(new
            {
                success = true,
                recipes = existing.response
            }); ;
        }
    }
}
