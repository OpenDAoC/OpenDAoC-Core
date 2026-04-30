using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.PacketHandler;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Threading.Tasks;

namespace DOL.GS
{
    [APIRoute(APIMethod.POST, "/player/base-stats", "Update player base stats", runOnGameLoop: true)]
    public class UpdatePlayerBaseStats : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (Player == null) return;

            using var reader = new StreamReader(c.Request.Body);
            var body = await reader.ReadToEndAsync();

            UpdatePlayerBaseStatsDto dto;
            try
            {
                dto = JsonConvert.DeserializeObject<UpdatePlayerBaseStatsDto>(body);
            }
            catch
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "Invalid request body"
                });
                return;
            }

            if (dto == null)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "Invalid request body"
                });
                return;
            }

            if (!Player.CurrentRegion.IsCapitalCity)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "You must be in a capital city to use this command!",
                });
                return;
            }
            DbCoreCharacter character = Player.DBCharacter;
            if (character == null)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "No character found"
                });
                return;
            }

            var requestedStats = new Dictionary<eStat, int>
            {
                [eStat.STR] = dto.strength,
                [eStat.CON] = dto.constitution,
                [eStat.DEX] = dto.dexterity,
                [eStat.QUI] = dto.quickness,
                [eStat.INT] = dto.intelligence,
                [eStat.PIE] = dto.piety,
                [eStat.EMP] = dto.empathy,
                [eStat.CHR] = dto.charisma
            };

            bool valid = CharacterStatValidator.Validate(character, requestedStats, out int distributedPoints, true);
            if (!valid)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "Invalid stat distribution",
                    distributedPoints,
                    maxSpendablePoints = CharacterStatValidator.PointDistributionBudget
                });
                return;
            }

            foreach (var entry in requestedStats)
            {
                int current = Player.GetBaseStat(entry.Key);
                int diff = entry.Value - current;
                if (diff != 0)
                {
                    Player.ChangeBaseStat(entry.Key, (short)diff);
                }
            }
            character.StoreBaseStats(
                requestedStats[eStat.STR],
                requestedStats[eStat.DEX],
                requestedStats[eStat.CON],
                requestedStats[eStat.QUI],
                requestedStats[eStat.INT],
                requestedStats[eStat.PIE],
                requestedStats[eStat.EMP],
                requestedStats[eStat.CHR]);
            Console.WriteLine($"UpdatePlayerBaseStats");

            ICharacterClass charClass = ScriptMgr.FindCharacterClass(character.Class);
            for (int i = 6; i <= Player.Level; i++)
            {
                if (charClass.PrimaryStat != eStat.UNDEFINED)
                {
                    Player.ChangeBaseStat(charClass.PrimaryStat, 1);
                    Console.WriteLine($"Given priamry stat!");
                }
                if (charClass.SecondaryStat != eStat.UNDEFINED && ((i - 6) % 2 == 0))
                {
                    Player.ChangeBaseStat(charClass.SecondaryStat, 1);
                }
                if (charClass.TertiaryStat != eStat.UNDEFINED && ((i - 6) % 3 == 0))
                {
                    Player.ChangeBaseStat(charClass.TertiaryStat, 1);
                }
            }

            GameServer.Database.SaveObject(character);
            Player.Out.SendCharStatsUpdate();
            Player.Out.SendUpdatePlayer();

            log.Info($"Updated base stats for {Player.Name}");

            await c.Response.WriteAsJsonAsync(new
            {
                success = true,
                baseStats = new
                {
                    strength = character.BaseStrength,
                    constitution = character.BaseConstitution,
                    dexterity = character.BaseDexterity,
                    quickness = character.BaseQuickness,
                    intelligence = character.BaseIntelligence,
                    piety = character.BasePiety,
                    empathy = character.BaseEmpathy,
                    charisma = character.BaseCharisma
                },
                currentStats = new
                {
                    strength = character.Strength,
                    constitution = character.Constitution,
                    dexterity = character.Dexterity,
                    quickness = character.Quickness,
                    intelligence = character.Intelligence,
                    piety = character.Piety,
                    empathy = character.Empathy,
                    charisma = character.Charisma
                }
            });
        }
    }

    public class UpdatePlayerBaseStatsDto
    {
        public int strength { get; set; }
        public int constitution { get; set; }
        public int dexterity { get; set; }
        public int quickness { get; set; }
        public int intelligence { get; set; }
        public int piety { get; set; }
        public int empathy { get; set; }
        public int charisma { get; set; }
    }
}
