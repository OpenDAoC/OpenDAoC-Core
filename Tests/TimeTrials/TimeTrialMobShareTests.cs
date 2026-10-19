using System.Linq;
using DOL.Database;
using DOL.GS;

namespace Blackthorn.UnitTests;

public class TimeTrialMobShareTests
{
    private static DbMob[] Mobs(int ordinary, int named) =>
        Enumerable.Range(0, ordinary).Select(i => new DbMob { Name = $"mob{i}", IsNamed = false })
            .Concat(Enumerable.Range(0, named).Select(i => new DbMob { Name = $"boss{i}", IsNamed = true }))
            .ToArray();

    [Fact]
    public void HalfKeepsHalfTheOrdinaryMonstersAndEveryNamedOne()
    {
        DbMob[] kept = TimeTrialInstance.KeepShare(Mobs(362, 8), 50);

        Assert.Equal(181, kept.Count(mob => !mob.IsNamed));
        Assert.Equal(8, kept.Count(mob => mob.IsNamed));
    }

    [Theory]
    [InlineData(10, 100, 10)]
    [InlineData(10, 50, 5)]
    [InlineData(9, 50, 4)]
    [InlineData(10, 1, 0)]
    public void KeepsTheRequestedShare(int ordinary, int percent, int expected) =>
        Assert.Equal(expected, TimeTrialInstance.KeepShare(Mobs(ordinary, 0), percent).Length);

    [Fact]
    public void KeptMonstersAreSpreadThroughTheList()
    {
        DbMob[] kept = TimeTrialInstance.KeepShare(Mobs(10, 0), 50);

        // Every other one, not just the first half.
        Assert.Equal(new[] { "mob1", "mob3", "mob5", "mob7", "mob9" }, kept.Select(mob => mob.Name));
    }

    [Fact]
    public void ExistingNisseRowsUseHalfTheMonstersAtPlus38()
    {
        TimeTrialDefinition nisse = TimeTrialDefinition.FromDatabase(new DbTimeTrialDefinition
        {
            DefinitionId = "midgard_nisses_lair_clear",
            ObjectiveType = "kill_all_mobs",
            RulesetJson = "{\"mobLevelBonus\":42}",
            Enabled = true
        });

        Assert.Equal(38, nisse.Rules.MobLevelBonus);
        Assert.Equal(50, nisse.Rules.MobKeepPercent);
        Assert.Equal("nisse_lair_melee_cleave_300_mob_plus_38_half_named_max_5", nisse.RulesetKey);
        Assert.True(nisse.Rules.TryValidate(nisse.ObjectiveType, out string error), error);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(101)]
    public void RejectsKeepPercentOutOfRange(int percent)
    {
        TimeTrialRules rules = new() { MobKeepPercent = percent };
        Assert.False(rules.TryValidate("kill_all_mobs", out _));
    }
}
