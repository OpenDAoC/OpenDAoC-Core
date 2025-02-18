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
    public class CreateMacro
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

            CreateMacroDto dto = JsonConvert.DeserializeObject<CreateMacroDto>(body);

            log.Info($"API CreateMacroDto {dto.name} - {dto.command}");
            if (string.IsNullOrEmpty(dto.name))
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

            DBMacro macro = null;
            if (!string.IsNullOrEmpty(dto.objectId))
            {
                macro = GameServer.Database.FindObjectByKey<DBMacro>(dto.objectId);
                foreach (var mm in player.Macros.ToList())
                {
                    if (mm.ObjectId == dto.objectId)
                    {
                        player.Macros.Remove(mm);
                    }
                }
                macro.Icon = dto.icon;
                macro.Command = dto.command;
                macro.Name = dto.name;
                macro.Dirty = true;
                Console.WriteLine($"Macro saved {macro.Name} now has {player.Macros.Count} macros");
                GameServer.Database.SaveObject(macro);
            }
            else
            {
                macro = new DBMacro()
                {
                    ObjectId = System.Guid.NewGuid().ToString(),
                    Name = dto.name,
                    PlayerID = player.ObjectId,
                    Command = dto.command,
                    Icon = dto.icon,
                    CreationDate = DateTime.UtcNow
                };
                GameServer.Database.AddObject(macro);
            }
            macro.Dirty = true;
            player.Macros.Add(macro);

            player.LoadMacroData();
            player.Out.SendUpdatePlayerSkills(true);

            await c.Response.WriteAsJsonAsync(new
            {
                success = true,
                objectId = macro.ObjectId
            });
        }
    }
    public class CreateMacroDto
    {
        public string objectId
        {
            get;
            set;
        }
        public string name
        {
            get;
            set;
        }
        public string command
        {
            get;
            set;
        }
        public int icon
        {
            get;
            set;
        }
    }
}
