using DOL.GS;
using DOL.Database;

namespace Blackthorn.UnitTests;

public class TimeTrialRulesTests
{
    [Theory]
    [InlineData(1800000, "Gold")]
    [InlineData(1800001, "Silver")]
    [InlineData(2400000, "Silver")]
    [InlineData(2400001, "Bronze")]
    [InlineData(3600000, "Bronze")]
    [InlineData(3600001, "None")]
    public void ClearMedalsUseInclusiveMillisecondBoundaries(long elapsed, string expected)
    {
        var rules = new TimeTrialRules { Gold = 1800, Silver = 2400, Bronze = 3600 };
        Assert.Equal(expected, rules.GetMedal("kill_all_mobs", elapsed, 0));
    }

    [Theory]
    [InlineData(200, "Gold")]
    [InlineData(199, "Silver")]
    [InlineData(150, "Silver")]
    [InlineData(149, "Bronze")]
    [InlineData(99, "None")]
    public void KillMedalsRewardHigherScores(int kills, string expected)
    {
        var rules = new TimeTrialRules { Gold = 200, Silver = 150, Bronze = 100, TimeLimitSeconds = 600 };
        Assert.True(rules.TryValidate("kill_count", out _));
        Assert.Equal(expected, rules.GetMedal("kill_count", 600000, kills));
    }

    [Theory]
    [InlineData("{", "kill_all_mobs")]
    [InlineData("null", "kill_all_mobs")]
    [InlineData("{}", "keep_capture")]
    [InlineData("{}", "kill_count")]
    [InlineData("{\"maxPlayers\":0}", "kill_all_mobs")]
    [InlineData("{\"minPlayers\":5,\"maxPlayers\":1}", "kill_all_mobs")]
    [InlineData("{\"deathExplosionDamage\":-1}", "kill_all_mobs")]
    [InlineData("{\"mobLevelBonus\":-1}", "kill_all_mobs")]
    [InlineData("{\"mobLevelBonus\":66}", "kill_all_mobs")]
    [InlineData("{\"entryPosition\":{\"x\":0,\"y\":33173,\"z\":16447,\"heading\":1039}}", "kill_all_mobs")]
    [InlineData("{\"gold\":200,\"silver\":150,\"bronze\":100}", "kill_all_mobs")]
    public void InvalidRulesFailClosed(string json, string objective)
    {
        Assert.False(TimeTrialRules.Parse(json).TryValidate(objective, out _));
    }

    [Fact]
    public void ExistingSeedRulesRemainCompatible()
    {
        var rules = TimeTrialRules.Parse("{\"mechanics\":[{\"type\":\"melee_cleave\",\"radius\":300}],\"downlevelTo\":14}");
        Assert.True(rules.TryValidate("kill_all_mobs", out _));
        Assert.Equal("None", rules.GetMedal("kill_all_mobs", 10, 50));
    }

    [Theory]
    [InlineData(10, 52)]
    [InlineData(18, 60)]
    [InlineData(30, 65)]
    public void MobLevelBonusRaisesSourceLevelAndCapsAtSixtyFive(int sourceLevel, byte expected)
    {
        var rules = new TimeTrialRules { MobLevelBonus = 42 };
        Assert.Equal(expected, rules.GetMobLevel(sourceLevel));
    }

    [Theory]
    [InlineData("nisse_lair_melee_cleave_300_downlevel_14")]
    [InlineData("nisse_lair_melee_cleave_300_downlevel_14_min_5")]
    [InlineData("nisse_lair_melee_cleave_300_downlevel_14_exact_5")]
    [InlineData("nisse_lair_melee_cleave_300_downlevel_14_max_5")]
    public void ExistingNisseDefinitionCapsGroupsAtFivePlayersAndSeparatesResults(string storedRulesetKey)
    {
        var definition = TimeTrialDefinition.FromDatabase(new DbTimeTrialDefinition
        {
            DefinitionId = "midgard_nisses_lair_clear",
            RulesetKey = storedRulesetKey,
            RulesetJson = "{\"mechanics\":[{\"type\":\"melee_cleave\",\"radius\":300}]}"
        });

        Assert.Equal(1, definition.Rules.MinPlayers);
        Assert.Equal(5, definition.Rules.MaxPlayers);
        Assert.Equal(38, definition.Rules.MobLevelBonus);
        Assert.Equal(50, definition.Rules.MobKeepPercent);
        Assert.Equal(34693, definition.Rules.EntryPosition.X);
        Assert.Equal(33173, definition.Rules.EntryPosition.Y);
        Assert.Equal(16447, definition.Rules.EntryPosition.Z);
        Assert.Equal((ushort)1039, definition.Rules.EntryPosition.Heading);
        Assert.Equal("nisse_lair_melee_cleave_300_mob_plus_38_half_named_max_5", definition.RulesetKey);
        Assert.True(definition.Rules.TryValidate("kill_all_mobs", out string error), error);
    }

    [Fact]
    public void ExplicitMobLevelAndBonusStackBeforeTheCap()
    {
        var rules = new TimeTrialRules { MobLevel = 20, MobLevelBonus = 42 };
        Assert.Equal(62, rules.GetMobLevel(1));
        Assert.Equal(62, rules.GetWaveMobLevel(1, 1));
    }
}
