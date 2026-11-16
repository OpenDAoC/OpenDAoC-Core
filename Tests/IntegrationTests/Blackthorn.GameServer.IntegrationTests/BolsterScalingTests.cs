using DOL.Database;
using DOL.GS;
using DOL.GS.PacketHandler;
using DOL.GS.PropertyCalc;
using DOL.GS.Spells;

namespace Blackthorn.GameServer.IntegrationTests;

[Collection("game-server")]
public sealed class BolsterScalingTests
{
    [Theory]
    [InlineData(10)]
    [InlineData(20)]
    [InlineData(34)]
    [InlineData(35)]
    public void Free_skill_bonus_uses_the_level_35_cap(byte level)
    {
        var player = CreatePlayer(level);
        Assert.Equal(35, player.LevelToUse);
        Assert.Equal(8, new SkillLevelCalculator().CalcValueFromItems(player, eProperty.Skill_Slashing));
        player.CurrentRegionID = 1;
        player.ItemBonus[eProperty.Skill_Slashing] = 50;
        Assert.Equal(level / 5 + 1, new SkillLevelCalculator().CalcValueFromItems(player, eProperty.Skill_Slashing));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(6)]
    [InlineData(12)]
    [InlineData(18)]
    [InlineData(30)]
    public void Resist_fill_counts_actual_items_and_does_not_accumulate(int itemResist)
    {
        var player = CreatePlayer(10);
        player.ItemBonus[eProperty.Resist_Heat] = itemResist;
        var calculator = new ResistCalculator();
        var effect = CreateEffect(player);
        effect.OnStartEffect();
        Assert.Equal(18, calculator.CalcValueFromItems(player, eProperty.Resist_Heat)
            + calculator.CalcValueFromBuffs(player, eProperty.Resist_Heat));
        effect.RecalculateBonuses();
        Assert.Equal(18, calculator.CalcValueFromItems(player, eProperty.Resist_Heat)
            + calculator.CalcValueFromBuffs(player, eProperty.Resist_Heat));
        effect.OnStopEffect();
        Assert.Equal(0, player.BaseBuffBonusCategory[eProperty.Resist_Heat]);
    }

    [Fact]
    public void Acuity_gear_scales_like_direct_casting_stat_gear()
    {
        var acuityPlayer = CreatePlayer(10);
        var statPlayer = CreatePlayer(10);
        var manaStat = (eProperty)statPlayer.CharacterClass.ManaStat;
        acuityPlayer.ItemBonus[eProperty.Acuity] = 15;
        statPlayer.ItemBonus[manaStat] = 15;
        CreateEffect(acuityPlayer).OnStartEffect();
        CreateEffect(statPlayer).OnStartEffect();
        var calculator = new StatCalculator();
        Assert.Equal(calculator.CalcValue(statPlayer, manaStat), calculator.CalcValue(acuityPlayer, manaStat));
    }

    [Fact]
    public void Mana_item_caps_match_a_real_level_35()
    {
        var low = CreatePlayer(10);
        var high = CreatePlayer(35);
        // Equal stats isolate the level and item-cap contributions to power.
        low.ItemBonus[eProperty.MaxMana] = high.ItemBonus[eProperty.MaxMana] = 100;
        low.ItemBonus[eProperty.PowerPool] = high.ItemBonus[eProperty.PowerPool] = 100;
        low.ItemBonus[eProperty.PowerPoolCapBonus] = high.ItemBonus[eProperty.PowerPoolCapBonus] = 100;
        var calculator = new MaxManaCalculator();
        Assert.Equal(calculator.CalcValue(high, eProperty.MaxMana), calculator.CalcValue(low, eProperty.MaxMana));
    }

    [Theory]
    [InlineData(35, 0)]
    [InlineData(39, 2)]
    public void Vampiir_claw_resists_use_effective_levels(byte targetLevel, double expected)
    {
        var caster = CreatePlayer(10);
        var target = CreatePlayer(targetLevel);
        target.CurrentRegionID = 1;
        var handler = new VampMagicalStrike(caster, new Spell("Claw", 1, 0, 10, 0, eSpellType.MagicalStrike),
            new SpellLine("test", "test", "test", true));
        Assert.Equal(expected, handler.CalculateSpellResistChance(target));
    }

    [Fact]
    public void Bolts_have_the_same_armor_scaling_as_a_real_level_35()
    {
        GameLiving.LoadCalculators();
        var target = new GameNPC { Level = 35 };
        var spell = new Spell(new DbSpell { SpellID = 990001, Name = "Test bolt", Type = "Bolt", Target = "Enemy", DamageType = (int)eDamageType.Heat }, 35);
        var line = new SpellLine("bolt-test", "bolt-test", "bolt-test", true);
        double Measure(byte level)
        {
            var caster = CreatePlayer(level);
            var handler = new BoltSpellHandler(caster, spell, line);
            return handler.ModifyDamageWithTargetResist(new AttackData { Attacker = caster, Target = target }, 100);
        }
        Assert.Equal(Measure(35), Measure(10), 6);
    }

    [Theory]
    [InlineData(true, 10, 35)]
    [InlineData(false, 10, 35)]
    [InlineData(false, 5, 17)]
    public void Spell_upgrades_preserve_damage_type_and_training_ratio(bool baseline, int specLevel, int expectedLevel)
    {
        string key = "bolster-scaling-" + Guid.NewGuid();
        var line = new SpellLine(key, key, key, baseline) { Level = specLevel };
        var player = CreatePlayer(10);
        player.AddSpellLine(line, false);
        SkillBase.RegisterSpellLine(line);
        try
        {
            // Interleave two damage families that otherwise share all grouping properties.
            int id = 991000;
            for (int level = 1; level <= 35; level++)
            {
                foreach (var type in new[] { eDamageType.Heat, eDamageType.Cold })
                {
                    SkillBase.AddScriptedSpell(key, new Spell(new DbSpell
                    {
                        SpellID = id++, Name = $"{key}-{type}-{level}", Type = "DirectDamage", Target = "Enemy",
                        DamageType = (int)type, Range = 1500, Damage = level
                    }, level));
                }
            }
            var spells = SkillBase.GetSpellList(key);
            var original = spells.Find(spell => spell.Level == specLevel && spell.DamageType == eDamageType.Heat)!;
            CreateEffect(player).OnStartEffect();
            var upgraded = player.BolsterSpellMap[original.ID];
            Assert.Equal(expectedLevel, upgraded.Level);
            Assert.Equal(eDamageType.Heat, upgraded.DamageType);
        }
        finally
        {
            SkillBase.UnRegisterSpellLine(key);
        }
    }

    [Fact]
    public void Thidranki_bolster_lists_projected_spells()
    {
        bool previous = DOL.GS.ServerProperties.Properties.BOLSTER_GRANTS_SKILLS;
        DOL.GS.ServerProperties.Properties.BOLSTER_GRANTS_SKILLS = true;
        string key = "bolster-list-" + Guid.NewGuid();
        var line = new SpellLine(key, key, key, true) { Level = 10 };
        var player = CreatePlayer(10);
        player.CurrentRegionID = OldThidranki.RegionId;
        player.AddSpellLine(line, false);
        SkillBase.RegisterSpellLine(line);
        try
        {
            for (int level = 1; level <= 40; level++)
            {
                SkillBase.AddScriptedSpell(key, new Spell(new DbSpell
                {
                    SpellID = 992000 + level, Name = $"{key}-{level}", Type = "DirectDamage", Target = "Enemy",
                    DamageType = (int)eDamageType.Heat, Range = 1500, Damage = level
                }, level));
            }

            Spell level30 = SkillBase.GetSpellList(key).Find(spell => spell.Level == 30)!;
            Assert.False(BolsterSkills.CanCast(player, level30, line) && BolsterSkills.IsGranted(player, level30, line));

            // What the Thidranki bolster effect does on start (its factory needs the full ECS).
            BolsterSkills.SetLive(player, true);

            // The baseline line lists up to the bolster level, and those spells cast.
            Assert.Equal(35, BolsterSkills.GetSpellListLevel(player, line));
            Assert.True(BolsterSkills.IsGranted(player, level30, line));
            Assert.True(BolsterSkills.CanCast(player, level30, line));
            Spell level36 = SkillBase.GetSpellList(key).Find(spell => spell.Level == 36)!;
            Assert.False(BolsterSkills.CanCast(player, level36, line));

            BolsterSkills.SetLive(player, false);
            Assert.Equal(10, BolsterSkills.GetSpellListLevel(player, line));
            Assert.False(BolsterSkills.CanCast(player, level30, line));
        }
        finally
        {
            SkillBase.UnRegisterSpellLine(key);
            DOL.GS.ServerProperties.Properties.BOLSTER_GRANTS_SKILLS = previous;
        }
    }

    private static Blackthorn_BGBolsterECSEffect CreateEffect(GamePlayer player) =>
        ECSGameEffectFactory.Create(new ECSGameEffectInitParams(player, 60000, 1),
            static (in ECSGameEffectInitParams init) => new Blackthorn_BGBolsterECSEffect(init));

    private static GamePlayer CreatePlayer(byte level)
    {
        var client = new GameClient(null)
        {
            Out = new DummyPacketLib(),
            Account = new DbAccount { Language = "EN", Name = "bolster-scaling-test", Password = "test", Characters = [] }
        };
        var player = new TestPlayer(client);
        player.SetCharacterClass((int)eCharacterClass.Healer);
        player.Level = level;
        player.CurrentRegionID = 238;
        return player;
    }

    // The fixture has no Thidranki world region. Override only its ID so production
    // BolsterType, BolsterLevel and LevelToUse still determine the scaling.
    private sealed class TestPlayer(GameClient client) : GamePlayer(client, new DbCoreCharacter())
    {
        public override ushort CurrentRegionID { get; set; }
    }
}
