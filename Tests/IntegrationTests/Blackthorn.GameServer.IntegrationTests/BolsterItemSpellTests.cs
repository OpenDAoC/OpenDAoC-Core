using Blackthorn.GameServer.IntegrationTests.Infrastructure;
using DOL.Database;
using DOL.GS;

namespace Blackthorn.GameServer.IntegrationTests;

[Collection("game-server")]
public sealed class BolsterItemSpellTests : IDisposable
{
    // The test server does not load property defaults; switch the feature on as the live default does.
    private readonly bool _previousScaleItemSpells = DOL.GS.ServerProperties.Properties.BOLSTER_SCALE_ITEM_SPELLS;

    public BolsterItemSpellTests()
    {
        DOL.GS.ServerProperties.Properties.BOLSTER_SCALE_ITEM_SPELLS = true;
    }

    public void Dispose()
    {
        DOL.GS.ServerProperties.Properties.BOLSTER_SCALE_ITEM_SPELLS = _previousScaleItemSpells;
    }

    // Test worlds have no Thidranki region, so the player says where it is.
    private const ushort Thidranki = 238;

    [Fact]
    [Trait("Category", "Integration")]
    public void On_level_proc_scales_to_bolster_level()
    {
        var player = CreatePlayer(level: 20, region: Thidranki);
        var item = new DbInventoryItem { Level = 20 };
        var proc = CreateSpell(990101, "DirectDamage", damage: 40, value: 7);

        Spell scaled = BolsterItemSpells.GetScaledSpell(player, item, proc);

        Assert.NotSame(proc, scaled);
        Assert.Equal(70, scaled.Damage, 3); // 40 x 35/20
        Assert.Equal(7, scaled.Value);      // Value is not an amount for direct damage
        Assert.Equal(proc.ID, scaled.ID);
        Assert.Equal(40, proc.Damage);      // the shared spell is never touched
        Assert.True(BolsterItemSpells.IsScaled(scaled));
        Assert.False(BolsterItemSpells.IsScaled(proc));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void Below_level_item_is_judged_against_the_real_level()
    {
        var player = CreatePlayer(level: 20, region: Thidranki);
        var lowItem = new DbInventoryItem { Level = 5 };

        Assert.Equal(35 / 20.0, BolsterItemSpells.GetMultiplier(player, lowItem), 3);
        Assert.Equal(9, BolsterItemSpells.GetSpellLevel(player, lowItem, 5)); // 5 x 1.75, not 35
        Assert.Equal(35, BolsterItemSpells.GetSpellLevel(player, new DbInventoryItem { Level = 20 }, 20));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void Heals_and_buffs_scale_value_but_snares_do_not()
    {
        var player = CreatePlayer(level: 10, region: Thidranki);
        var item = new DbInventoryItem { Level = 10 };

        Spell heal = BolsterItemSpells.GetScaledSpell(player, item, CreateSpell(990102, "Heal", damage: 0, value: 40));
        Spell str = BolsterItemSpells.GetScaledSpell(player, item, CreateSpell(990103, "StrengthBuff", damage: 0, value: 10));
        Spell snare = BolsterItemSpells.GetScaledSpell(player, item, CreateSpell(990104, "SpeedDecrease", damage: 0, value: 35));

        Assert.Equal(140, heal.Value);
        Assert.Equal(35, str.Value);
        Assert.Equal(35, snare.Value);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void No_scaling_when_not_bolstered_or_item_is_above_bolster_level()
    {
        var proc = CreateSpell(990105, "DirectDamage", damage: 40, value: 0);

        var outside = CreatePlayer(level: 20, region: 1);
        Assert.Same(proc, BolsterItemSpells.GetScaledSpell(outside, new DbInventoryItem { Level = 20 }, proc));

        var bolstered = CreatePlayer(level: 20, region: Thidranki);
        Assert.Same(proc, BolsterItemSpells.GetScaledSpell(bolstered, new DbInventoryItem { Level = 40 }, proc));
        Assert.Null(BolsterItemSpells.GetDelveLine(bolstered, new DbInventoryItem { Level = 40 }));

        var potion = new DbInventoryItem { Level = 20, Object_Type = (int)eObjectType.Magical, Item_Type = (int)eInventorySlot.FirstBackpack };
        Assert.Same(proc, BolsterItemSpells.GetScaledSpell(bolstered, potion, proc));

        var capped = CreatePlayer(level: 35, region: Thidranki);
        Assert.Same(proc, BolsterItemSpells.GetScaledSpell(capped, new DbInventoryItem { Level = 30 }, proc));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void Server_property_turns_scaling_off()
    {
        var player = CreatePlayer(level: 20, region: Thidranki);
        var item = new DbInventoryItem { Level = 20 };
        var proc = CreateSpell(990107, "DirectDamage", damage: 40, value: 0);

        DOL.GS.ServerProperties.Properties.BOLSTER_SCALE_ITEM_SPELLS = false;
        Assert.Same(proc, BolsterItemSpells.GetScaledSpell(player, item, proc));
        Assert.Equal(20, BolsterItemSpells.GetSpellLevel(player, item, 20));
        Assert.Null(BolsterItemSpells.GetDelveLine(player, item));

        DOL.GS.ServerProperties.Properties.BOLSTER_SCALE_ITEM_SPELLS = true;
        Assert.NotSame(proc, BolsterItemSpells.GetScaledSpell(player, item, proc));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void Scaled_copy_is_reused()
    {
        var player = CreatePlayer(level: 20, region: Thidranki);
        var item = new DbInventoryItem { Level = 20 };
        var proc = CreateSpell(990106, "DirectDamage", damage: 40, value: 0);

        Assert.Same(BolsterItemSpells.GetScaledSpell(player, item, proc), BolsterItemSpells.GetScaledSpell(player, item, proc));
        Assert.NotNull(BolsterItemSpells.GetDelveLine(player, item));
    }

    private static Spell CreateSpell(int id, string type, double damage, double value)
    {
        return new Spell(new DbSpell
        {
            SpellID = id,
            Name = $"Test {type}",
            Type = type,
            Target = "Enemy",
            Damage = damage,
            Value = value,
            DamageType = (int)eDamageType.Heat
        }, 20);
    }

    private static GamePlayer CreatePlayer(byte level, ushort region)
    {
        var client = new GameClient(null)
        {
            Out = new DummyPacketLib(),
            Account = new DbAccount
            {
                Language = "EN",
                Name = "bolster-item-spell-test",
                Password = "test",
                Characters = []
            }
        };

        var player = new RegionPlayer(client, region);
        player.SetCharacterClass((int)eCharacterClass.Armsman);
        player.Level = level;
        return player;
    }

    private sealed class RegionPlayer(GameClient client, ushort region) : GamePlayer(client, new DbCoreCharacter())
    {
        public override ushort CurrentRegionID
        {
            get => region;
            set { }
        }
    }
}
