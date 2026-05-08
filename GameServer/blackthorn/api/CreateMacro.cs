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

                CreateMacroDto dto = JsonConvert.DeserializeObject<CreateMacroDto>(body);
                if (dto == null)
                {
                    await c.Response.WriteAsJsonAsync(new
                    {
                        success = false,
                        error = "invalid payload"
                    });
                    return;
                }

                log.Info($"API CreateMacroDto {dto.name} - {dto.command}");
                if (string.IsNullOrWhiteSpace(dto.name))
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
                    if (macro == null || macro.PlayerID != player.ObjectId)
                    {
                        await c.Response.WriteAsJsonAsync(new
                        {
                            success = false,
                            error = "macro not found"
                        });
                        return;
                    }

                    foreach (var existingMacro in player.Macros.ToList())
                    {
                        if (existingMacro.ObjectId == dto.objectId)
                        {
                            player.Macros.Remove(existingMacro);
                        }
                    }

                    macro.Icon = dto.icon;
                    macro.IconType = 0;
                    macro.Command = dto.command ?? string.Empty;
                    macro.Name = dto.name.Trim();
                    macro.Dirty = true;
                    GameServer.Database.SaveObject(macro);
                }
                else
                {
                    macro = new DBMacro()
                    {
                        ObjectId = Guid.NewGuid().ToString(),
                        Name = dto.name.Trim(),
                        PlayerID = player.ObjectId,
                        Command = dto.command ?? string.Empty,
                        Icon = dto.icon,
                        IconType = 0,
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
            catch (Exception ex)
            {
                log.Error("Failed to create or update macro", ex);
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "failed to save macro"
                });
            }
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
