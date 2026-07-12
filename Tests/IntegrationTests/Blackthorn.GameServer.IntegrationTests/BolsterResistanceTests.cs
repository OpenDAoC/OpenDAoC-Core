using Blackthorn.GameServer.IntegrationTests.Infrastructure;
using DOL.Database;
using DOL.GS;
using DOL.GS.PacketHandler;

namespace Blackthorn.GameServer.IntegrationTests;

[Collection("game-server")]
public sealed class BolsterResistanceTests
{
    [Fact]
    [Trait("Category", "Integration")]
    public void Thidranki_bolster_grants_free_resists_to_level_35_players()
    {
        var player = CreateLevel35ThidrankiPlayer();

        const int duration = 200 * 60 * 60 * 1000;
        var bolster = ECSGameEffectFactory.Create(
            new ECSGameEffectInitParams(player, duration, 1),
            static (in ECSGameEffectInitParams initParams) => new Blackthorn_BGBolsterECSEffect(initParams));

        Assert.NotNull(bolster);
        bolster.OnStartEffect();
        AssertFreeResists(player);

        bolster.RecalculateBonuses();
        AssertFreeResists(player);
    }

    private static void AssertFreeResists(GamePlayer player)
    {
        foreach (eProperty resist in Enum.GetValues<eProperty>().Where(property => property >= eProperty.Resist_First && property <= eProperty.Resist_Last))
        {
            Assert.Equal(18, player.BaseBuffBonusCategory[resist]);
        }
    }

    private static GamePlayer CreateLevel35ThidrankiPlayer()
    {
        var client = new GameClient(null)
        {
            Out = new DummyPacketLib(),
            Account = new DbAccount
            {
                Language = "EN",
                Name = "bolster-resistance-test",
                Password = "test",
                Characters = []
            }
        };

        var player = new GamePlayer(client, new DbCoreCharacter());
        player.SetCharacterClass((int)eCharacterClass.Healer);
        player.Level = 35;
        player.CurrentRegionID = 238;
        return player;
    }
}
