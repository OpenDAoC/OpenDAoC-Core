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
        SetCaps(
            (ProcItem(42, 990201), CreateSpell(990201, "DirectDamage", 95, 0)),
            (ProcItem(43, 990202), CreateSpell(990202, "Heal", 0, 60)),
            (ProcItem(35, 990204), CreateSpell(990204, "StrengthBuff", 0, 75)));
    }

    public void Dispose()
    {
        DOL.GS.ServerProperties.Properties.BOLSTER_SCALE_ITEM_SPELLS = _previousScaleItemSpells;
        BolsterItemSpells.InitializeThidrankiCaps([], []);
    }

    // Test worlds have no Thidranki region, so the player says where it is.
    private const ushort Thidranki = OldThidranki.RegionId;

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

        Assert.Equal(60, heal.Value); // 140 is capped to the strongest usable healing proc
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

    [Fact]
    public void Ruby_studded_jerkin_heal_stops_at_attainable_level_35_cap()
    {
        var player = CreatePlayer(10, Thidranki);
        var item = new DbInventoryItem { Level = 10 };
        var heal = CreateSpell(990108, "Heal", 0, 35);

        Spell scaled = BolsterItemSpells.GetScaledSpell(player, item, heal);

        Assert.Equal(60, scaled.Value); // 35 x 3.5 would be 123
        Assert.Equal(35, heal.Value);
    }

    [Fact]
    public void Dd_cap_includes_usable_red_gear_but_excludes_level_45_and_purple_gear()
    {
        SetCaps(
            (ProcItem(35, 990210), CreateSpell(990210, "DirectDamage", 68, 0)),
            (ProcItem(44, 990211), CreateSpell(990211, "DirectDamage", 95, 0)),
            (ProcItem(45, 990212), CreateSpell(990212, "DirectDamage", 200, 0)),
            (ProcItem(50, 990213), CreateSpell(990213, "DirectDamage", 300, 0)));
        var player = CreatePlayer(10, Thidranki);
        var item = new DbInventoryItem { Level = 10 };

        Assert.Equal(95, BolsterItemSpells.GetScaledSpell(player, item, CreateSpell(990109, "DirectDamage", 40, 0)).Damage);
        Assert.Equal(42, BolsterItemSpells.GetScaledSpell(player, item, CreateSpell(990110, "DirectDamage", 12, 0)).Damage);
    }

    [Fact]
    public void Procs_and_charges_use_separate_caps_including_secondary_slots()
    {
        SetCaps(
            (new DbItemTemplate { Level = 35, Object_Type = (int)eObjectType.Sword, ProcSpellID1 = 990220 },
                CreateSpell(990220, "DirectDamage", 68, 0)),
            (new DbItemTemplate { Level = 35, SpellID1 = 990221 }, CreateSpell(990221, "DirectDamage", 120, 0)));
        var player = CreatePlayer(10, Thidranki);
        var item = new DbInventoryItem { Level = 10 };
        var spell = CreateSpell(990111, "DirectDamage", 40, 0);

        Assert.Equal(68, BolsterItemSpells.GetScaledSpell(player, item, spell).Damage);
        Assert.Equal(120, BolsterItemSpells.GetScaledSpell(player, item, spell, isCharge: true).Damage);
    }

    [Fact]
    public void Ablative_pool_scales_but_absorption_percent_does_not()
    {
        SetCaps((Tincture(35, 990230), CreateSpell(990230, "AblativeArmor", 50, 75)));
        var player = CreatePlayer(25, Thidranki);
        var item = new DbInventoryItem { Level = 25 };
        var spell = CreateSpell(990112, "AblativeArmor", 50, 50);

        Spell scaled = BolsterItemSpells.GetScaledSpell(player, item, spell);

        Assert.Equal(50, scaled.Damage);
        Assert.Equal(70, scaled.Value);
        Assert.Equal(75, BolsterItemSpells.GetScaledSpell(CreatePlayer(10, Thidranki), new DbInventoryItem { Level = 10 }, spell).Value);
    }

    [Fact]
    public void Tinctures_use_destination_level_requirement_and_potions_cannot_raise_caps()
    {
        SetCaps(
            (Tincture(35, 990240), CreateSpell(990240, "Heal", 0, 60)),
            (Tincture(49, 990241), CreateSpell(990241, "Heal", 0, 300)),
            (Tincture(0, 990243), CreateSpell(990243, "Heal", 0, 400)),
            (new DbItemTemplate { Level = 10, Object_Type = (int)eObjectType.Magical,
                Item_Type = (int)eInventorySlot.FirstBackpack, ProcSpellID = 990242 }, CreateSpell(990242, "Heal", 0, 500)));
        var scaled = BolsterItemSpells.GetScaledSpell(CreatePlayer(10, Thidranki), new DbInventoryItem { Level = 10 },
            CreateSpell(990113, "Heal", 0, 35));

        Assert.Equal(60, scaled.Value);
    }

    [Theory]
    [InlineData("Heal", 0, -25)]
    [InlineData("PowerHeal", 0, -25)]
    [InlineData("EnduranceHeal", 0, -25)]
    [InlineData("DirectDamage", -10, 0)]
    [InlineData("SummonNoveltyPet", 1, 1)]
    public void Percentage_amounts_and_utility_counts_are_preserved(string type, double damage, double value)
    {
        var spell = CreateSpell(990114, type, damage, value);
        Spell scaled = BolsterItemSpells.GetScaledSpell(CreatePlayer(10, Thidranki), new DbInventoryItem { Level = 10 }, spell);

        Assert.Same(spell, scaled);
    }

    [Fact]
    public void Missing_equivalent_does_not_receive_unbounded_scaling()
    {
        BolsterItemSpells.InitializeThidrankiCaps([], []);
        var spell = CreateSpell(990115, "DirectDamage", 40, 0);

        Assert.Same(spell, BolsterItemSpells.GetScaledSpell(CreatePlayer(10, Thidranki), new DbInventoryItem { Level = 10 }, spell));
    }

    [Fact]
    public void Reloaded_caps_do_not_reuse_stale_scaled_copies()
    {
        var player = CreatePlayer(10, Thidranki);
        var item = new DbInventoryItem { Level = 10 };
        var spell = CreateSpell(990116, "Heal", 0, 35);
        Assert.Equal(60, BolsterItemSpells.GetScaledSpell(player, item, spell).Value);

        SetCaps((ProcItem(35, 990250), CreateSpell(990250, "Heal", 0, 49)));

        Assert.Equal(49, BolsterItemSpells.GetScaledSpell(player, item, spell).Value);
    }

    [Fact]
    public void Compound_charge_child_effects_contribute_to_charge_cap()
    {
        var parent = new Spell(new DbSpell { SpellID = 990260, Name = "Parent", Type = "Heal", Target = "Self", SubSpellID = 990261 }, 35);
        var child = CreateSpell(990261, "Heal", 0, 60);
        BolsterItemSpells.InitializeThidrankiCaps([new DbItemTemplate { Level = 35, SpellID = parent.ID }], [parent, child]);

        var scaled = BolsterItemSpells.GetScaledSpell(CreatePlayer(10, Thidranki), new DbInventoryItem { Level = 10 },
            CreateSpell(990117, "Heal", 0, 35), isCharge: true);

        Assert.Equal(60, scaled.Value);
    }

    [Fact]
    public void Thidranki_cap_does_not_limit_old_frontiers_scaling()
    {
        var player = CreatePlayer(10, Thidranki, oldFrontiers: true);
        var spell = CreateSpell(990118, "DirectDamage", 40, 0);

        Assert.Equal(200, BolsterItemSpells.GetScaledSpell(player, new DbInventoryItem { Level = 10 }, spell).Damage);
    }

    private static DbItemTemplate ProcItem(int level, int spellId) => new()
    {
        Level = level, Object_Type = (int)eObjectType.Sword, ProcSpellID = spellId
    };

    private static DbItemTemplate Tincture(int requiredLevel, int spellId) => new()
    {
        Object_Type = (int)eObjectType.AlchemyTincture, LevelRequirement = requiredLevel, ProcSpellID = spellId
    };

    private static void SetCaps(params (DbItemTemplate Item, Spell Spell)[] entries)
    {
        BolsterItemSpells.InitializeThidrankiCaps(entries.Select(entry => entry.Item).ToArray(), entries.Select(entry => entry.Spell).ToArray());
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

    private static GamePlayer CreatePlayer(byte level, ushort region, bool oldFrontiers = false)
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

        var player = new RegionPlayer(client, region, oldFrontiers);
        player.SetCharacterClass((int)eCharacterClass.Armsman);
        player.Level = level;
        return player;
    }

    private sealed class RegionPlayer(GameClient client, ushort region, bool oldFrontiers) : GamePlayer(client, new DbCoreCharacter())
    {
        public override EBolsterType BolsterType => oldFrontiers ? EBolsterType.OldFrontiers : base.BolsterType;
        public override byte BolsterLevel => oldFrontiers ? (byte)50 : base.BolsterLevel;
        public override ushort CurrentRegionID
        {
            get => region;
            set { }
        }
    }
}
