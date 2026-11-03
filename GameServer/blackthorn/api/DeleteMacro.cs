using System;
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
    public class DeleteMacro
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        public static async Task Handle(HttpContext c)
        {
            try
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

                DeleteMacroDto dto = JsonConvert.DeserializeObject<DeleteMacroDto>(body);
                if (dto == null || string.IsNullOrEmpty(dto.objectId))
                {
                    await c.Response.WriteAsJsonAsync(new
                    {
                        success = false,
                        error = "invalid payload"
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

                DBMacro macro = GameServer.Database.FindObjectByKey<DBMacro>(dto.objectId);
                if (macro == null || macro.PlayerID != player.ObjectId)
                {
                    await c.Response.WriteAsJsonAsync(new
                    {
                        success = false,
                        error = "macro not found"
                    });
                    return;
                }

                log.Info($"API DeleteMacro {macro.Name} - {macro.ObjectId}");

                foreach (var existingMacro in player.Macros.ToList())
                {
                    if (existingMacro.ObjectId == dto.objectId)
                    {
                        player.Macros.Remove(existingMacro);
                    }
                }

                GameServer.Database.DeleteObject(macro);

                player.LoadMacroData();
                player.Out.SendUpdatePlayerSkills(true);

                await c.Response.WriteAsJsonAsync(new
                {
                    success = true
                });
            }
            catch (Exception ex)
            {
                log.Error("Failed to delete macro", ex);
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "failed to delete macro"
                });
            }
        }
    }
    public class DeleteMacroDto
    {
        public string objectId
        {
            get;
            set;
        }
    }
}
