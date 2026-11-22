using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.PacketHandler;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Threading.Tasks;

namespace DOL.GS
{
    [APIRoute(APIMethod.POST, "/player/base-stats", "Update player base stats")]
    public class UpdatePlayerBaseStats : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        // Characters (by DB id) with a respec currently being applied.
        private static readonly ConcurrentDictionary<string, byte> s_respecsInProgress = new();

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

            if (StatRespecPolicy.TryGetLockedMessage(Player, out string locked))
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = locked,
                    unlocked = false,
                    cost = StatRespecPolicy.RespecCost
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

            // The coin is taken only once the distribution is known to be legal, so a rejected
            // request never costs the player anything.
            long cost = StatRespecPolicy.RespecCost;

            // Only one respec per character at a time. Two overlapping requests used to both read the
            // same current stats and both add the level growth on top, stacking it.
            string respecKey = character.ObjectId;
            if (!s_respecsInProgress.TryAdd(respecKey, 0))
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "A stat respec is already in progress."
                });
                return;
            }

            try
            {
                if (!Player.RemoveMoney(EMoneySink.BaseStats, cost))
                {
                    await c.Response.WriteAsJsonAsync(new
                    {
                        success = false,
                        error = $"Resetting your starting stats costs {Money.GetString(cost)}, which you do not have.",
                        cost,
                        currentMoney = Player.GetCurrentMoney()
                    });
                    return;
                }

                InventoryLogging.LogInventoryAction(Player, "(stat respec)", eInventoryActionType.Merchant, cost);

                // Set each stat to an absolute target (requested starting value + level growth) rather
                // than adding growth on top of whatever is there, so repeating a respec can't stack it.
                ICharacterClass charClass = ScriptMgr.FindCharacterClass(character.Class);
                foreach (var entry in requestedStats)
                {
                    int target = entry.Value + CharacterStatValidator.GetLevelGrowth(
                        entry.Key,
                        charClass.PrimaryStat,
                        charClass.SecondaryStat,
                        charClass.TertiaryStat,
                        Player.Level);
                    int diff = target - Player.GetBaseStat(entry.Key);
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

                GameServer.Database.SaveObject(character);
            }
            finally
            {
                s_respecsInProgress.TryRemove(respecKey, out _);
            }

            Player.Out.SendCharStatsUpdate();
            Player.Out.SendUpdatePlayer();

            log.Info($"Updated base stats for {Player.Name}");

            Player.Out.SendMessage($"You pay {Money.GetString(cost)} to reset your starting stats.", eChatType.CT_System, eChatLoc.CL_SystemWindow);

            await c.Response.WriteAsJsonAsync(new
            {
                success = true,
                cost,
                currentMoney = Player.GetCurrentMoney(),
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

    /// <summary>
    /// What the launcher needs before it opens the stat window: whether this character may respec at
    /// all, what saving one will cost, and whether they can pay it.
    /// </summary>
    [APIRoute(APIMethod.GET, "/player/base-stats", "Whether the player may respec their starting stats, and what it costs")]
    public class GetPlayerBaseStatsInfo : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (Player == null) return;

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

            long cost = StatRespecPolicy.RespecCost;
            long money = Player.GetCurrentMoney();
            bool unlocked = StatRespecPolicy.HasStatRespecUnlock(Player);

            // The race's stats before any points were spent. This is the floor the 30 points are
            // distributed on top of, and what the POST validates against.
            GlobalConstants.STARTING_STATS_DICT.TryGetValue((eRace)character.Race, out Dictionary<eStat, int> raceStats);
            int RaceStat(eStat stat) => raceStats != null && raceStats.TryGetValue(stat, out int value) ? value : 0;

            await c.Response.WriteAsJsonAsync(new
            {
                success = true,
                unlocked,
                lockedReason = unlocked ? null : "You have not unlocked stat respecs. It needs the Stat Respec realm standing bonus, granted at realm standing rank 3.",
                cost,
                costText = Money.GetString(cost),
                currentMoney = money,
                canAfford = money >= cost,
                inCapitalCity = Player.CurrentRegion.IsCapitalCity,
                maxSpendablePoints = CharacterStatValidator.PointDistributionBudget,
                // Stats above the floor may be lowered to it, this many points in all, for more points to spend.
                statLowerFloor = CharacterStatValidator.StatLowerFloor,
                maxLoweredPoints = CharacterStatValidator.MaxLoweredPoints,
                startingStats = raceStats == null ? null : new
                {
                    strength = RaceStat(eStat.STR),
                    constitution = RaceStat(eStat.CON),
                    dexterity = RaceStat(eStat.DEX),
                    quickness = RaceStat(eStat.QUI),
                    intelligence = RaceStat(eStat.INT),
                    piety = RaceStat(eStat.PIE),
                    empathy = RaceStat(eStat.EMP),
                    charisma = RaceStat(eStat.CHR)
                },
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
