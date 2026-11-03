using DOL.GS;

namespace Blackthorn.UnitTests;

public class HoldTheCampTests
{
    [Theory]
    [InlineData("pictish warrior", 658634, 305529, 4255, 3846, 659383, 307385, 4251, 1950)]
    [InlineData("drakulv axehand", 717844, 992392, 2824, 2163, 718194, 990424, 2824, 3098)]
    [InlineData("fomorian gehk", 438001, 408605, 4472, 33, 437882, 410935, 4462, 308)]
    public void SeededRulesAreAValidDuoWaveTrial(string monster, int ex, int ey, int ez, ushort eh, int sx, int sy, int sz, ushort sh)
    {
        TimeTrialRules rules = TimeTrialRules.Parse(TimeTrialService.HoldTheCampRules(monster,
            new TimeTrialPosition { X = ex, Y = ey, Z = ez, Heading = eh },
            new TimeTrialPosition { X = sx, Y = sy, Z = sz, Heading = sh }));

        Assert.True(rules.TryValidate("wave_survival", out string error), error);
        Assert.Equal(2, rules.MaxPlayers);
        Assert.Equal(monster, rules.ObjectiveNameContains);
        Assert.Equal(2, rules.GetWaveMobCount(15));
        // Source level is replaced by mobLevel, then one level per wave.
        Assert.Equal(46, rules.GetWaveMobLevel(43, 1));
        Assert.Equal(60, rules.GetWaveMobLevel(43, 15));
        Assert.Equal("Gold", rules.GetMedal("wave_survival", 0, 0, 15));
        Assert.Equal("Bronze", rules.GetMedal("wave_survival", 0, 0, 7));

        // The arena check in TimeTrialInstance: 256-4096 units apart.
        long dx = ex - sx, dy = ey - sy;
        Assert.InRange(dx * dx + dy * dy, 256L * 256, 4096L * 4096);
    }
}
