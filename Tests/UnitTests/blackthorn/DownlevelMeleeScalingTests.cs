using DOL.Database;
using DOL.GS;
using DOL.GS.PacketHandler;

namespace Blackthorn.UnitTests;

public sealed class DownlevelMeleeScalingTests
{
    [Fact]
    public void Level45PlayerDownleveledTo10_HighEndAxeIsCappedToLevel10WeaponDps()
    {
        GameLiving.LoadCalculators();
        var player = new DownleveledTestPlayer(realLevel: 45, effectiveLevel: 10);
        var highEndAxe = CreateAxe(level: 45, dps: 16.2);
        var levelTenCapAxe = CreateAxe(level: 10, dps: 4.2);

        double highEndDamage = player.WeaponDamageWithoutQualityAndCondition(highEndAxe);
        double levelTenDamage = player.WeaponDamageWithoutQualityAndCondition(levelTenCapAxe);

        Assert.Equal(4.2, player.GetWeaponDpsCap(), precision: 10);
        Assert.Equal(levelTenDamage, highEndDamage, precision: 10);
    }

    private static DbInventoryItem CreateAxe(byte level, double dps)
    {
        return new DbInventoryItem
        {
            Level = level,
            Object_Type = (int)eObjectType.Axe,
            DPS_AF = (int)(dps * 10),
            Quality = 100,
            MaxCondition = 50000,
            Condition = 50000
        };
    }

    private sealed class DownleveledTestPlayer : GamePlayer
    {
        private readonly byte _effectiveLevel;

        public DownleveledTestPlayer(byte realLevel, byte effectiveLevel)
            : base(CreateTestClient(), new DbCoreCharacter())
        {
            Level = realLevel;
            _effectiveLevel = effectiveLevel;
        }

        public override byte LevelToUse => _effectiveLevel;

        private static GameClient CreateTestClient()
        {
            return new GameClient(null)
            {
                Out = new DummyPacketLib(),
                Account = new DbAccount
                {
                    Name = "downlevel-melee-scaling-test",
                    Password = "test",
                    Characters = []
                }
            };
        }
    }
}
