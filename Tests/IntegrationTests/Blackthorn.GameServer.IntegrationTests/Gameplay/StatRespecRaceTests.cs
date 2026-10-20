using Blackthorn.GameLab;
using Blackthorn.GameServer.IntegrationTests.Infrastructure;
using DOL.GS;
using DOL.GS.API;

namespace Blackthorn.GameServer.IntegrationTests.Gameplay;

[Collection("game-server")]
public sealed class StatRespecRaceTests
{
    private const int Iterations = 25;
    private const int SimultaneousRequests = 6;

    [Fact]
    public void Simultaneous_respecs_do_not_stack_level_growth()
    {
        using GameLabWorld game = GameLabWorld.Start();
        using var api = new ApiRouteHarness(game);
        // Region 10 is Camelot City, a capital. The GM account has the respec unlock without needing
        // realm standing; the stat maths is the same as for a player.
        GameLabPlayer player = game.SpawnPlayer(builder => builder
            .Named("Respec Racer")
            .AtLevel(50)
            .InRealm(eRealm.Albion)
            .AsClass(eCharacterClass.Wizard)
            .At(new GameLabPosition(10, 30_000, 30_000, 0, 0)));
        GamePlayer value = player.Value;
        value.Client.Account.PrivLevel = (uint)ePrivLevel.GM;
        value.Race = (short)eRace.Briton;
        value.AddMoney(EMoneySource.QuestReward, StatRespecPolicy.RespecCost * Iterations * SimultaneousRequests * 2);
        string token = api.SignIn(player);

        Dictionary<eStat, int> raceStats = GlobalConstants.STARTING_STATS_DICT[eRace.Briton];
        Dictionary<eStat, int> requested = new(raceStats);
        requested[eStat.STR] += 10;
        requested[eStat.CON] += 10;
        requested[eStat.DEX] += 10;
        string json = "{" +
            $"\"strength\":{requested[eStat.STR]},\"constitution\":{requested[eStat.CON]},\"dexterity\":{requested[eStat.DEX]}," +
            $"\"quickness\":{requested[eStat.QUI]},\"intelligence\":{requested[eStat.INT]},\"piety\":{requested[eStat.PIE]}," +
            $"\"empathy\":{requested[eStat.EMP]},\"charisma\":{requested[eStat.CHR]}" + "}";

        ICharacterClass characterClass = value.CharacterClass;
        for (int iteration = 0; iteration < Iterations; iteration++)
        {
            long moneyBefore = value.GetCurrentMoney();
            var requests = Enumerable.Range(0, SimultaneousRequests)
                .Select(_ => ((IAPIRouteHandler)new UpdatePlayerBaseStats(), token, json))
                .ToArray();

            ApiRouteResponse[] responses = api.InvokeConcurrently(requests);

            int succeeded = responses.Count(response => response.Success);
            Assert.True(succeeded >= 1, $"No respec succeeded: {responses[0].Body}");
            Assert.Equal(moneyBefore - StatRespecPolicy.RespecCost * succeeded, value.GetCurrentMoney());

            foreach ((eStat stat, int requestedValue) in requested)
            {
                int expected = requestedValue + CharacterStatValidator.GetLevelGrowth(
                    stat,
                    characterClass.PrimaryStat,
                    characterClass.SecondaryStat,
                    characterClass.TertiaryStat,
                    value.Level);
                int actual = value.GetBaseStat(stat);
                Assert.True(expected == actual,
                    $"Iteration {iteration}: {stat} is {actual}, expected {expected} after {succeeded} successful respec(s).");
            }
        }
    }
}
