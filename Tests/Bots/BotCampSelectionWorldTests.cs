using System.Reflection;
using DOL.GS;
using DOL.GS.Bots;
using DOL.GS.Tests.Integration;

namespace Blackthorn.Bots.Tests;

public sealed partial class AutonomousBotWorldTests
{
    [Theory]
    [InlineData(25_000, 5, 50_000)]
    [InlineData(15_000, 3, 40_000)]
    public void CampSelectionPreservesFullCampPriorityAndItsWalkingLimit(int walkingLimit, int expectedPrey, int expectedX)
    {
        Region region = EnsureWorld();
        GamePlayer gm = TestWorld.CreatePlayer(region, 30_000, 40_000, privLevel: (uint)ePrivLevel.GM);
        byte blue = 1;
        while (HuntingSpots.ConOf(10, blue) != HuntingSpots.Blue) blue++;
        List<GameNPC> mobs = new();
        for (int i = 0; i < 5; i++) mobs.Add(AddMob(region, $"full camp rat {i}", blue, 50_000 + i * 40, 40_000));
        for (int i = 0; i < 3; i++) mobs.Add(AddMob(region, $"thin camp rat {i}", blue, 40_000 + i * 40, 40_000));
        Assert.True(AutoBotManager.TrySpawn(gm, 1, eRealm.Albion, 10, eCharacterClass.Armsman, out BotParty party, out string message), message);
        try
        {
            BotPlayer bot = Assert.Single(party.Members);
            EnterWorld(bot);
            // New parties randomize their walking range; pin this route assumption.
            party.Policy[BotPolicy.NearCampKnob] = walkingLimit;
            HuntingSpots.ClearCaches();
            typeof(BotParty).GetMethod("ChooseSpot", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(party, new object[] { bot });
            Assert.NotNull(party.Spot);
            Assert.True(party.Spot.Prey == expectedPrey, $"Selected {party.Spot}; walking limit {party.Policy.NearCamp}; bot level {bot.Level} at {bot.X}/{bot.Y}/{bot.CurrentRegionID}; "
                + string.Join("; ", mobs.Select(mob => $"{mob.Name}: {mob.X}/{mob.Y}, alive {mob.IsAlive}, named {mob.IsNamed}, state {mob.ObjectState}")));
            Assert.InRange(party.Spot.Center.X, expectedX, expectedX + 200);
            Assert.Equal(0, party.Spot.ConSlack);
        }
        finally
        {
            foreach (GameNPC mob in mobs) mob.Delete();
            AutoBotManager.Delete(party);
            TestWorld.RemovePlayer(gm);
            HuntingSpots.ClearCaches();
        }
    }
}
