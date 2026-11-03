using System.Linq;
using DOL.GS;

namespace Blackthorn.UnitTests;

public class TimeTrialMechanicsTests
{
    [Fact]
    public void ClearTrialExplainsCleaveLevelsAndEarlyFinish()
    {
        var definition = new TimeTrialDefinition
        {
            ObjectiveType = "kill_all_mobs",
            MeleeCleaveRadius = 300,
            Rules = new TimeTrialRules { MobLevelBonus = 42, MissingMobPenaltySeconds = 300 }
        };

        var mechanics = TimeTrialMechanics.Describe(definition);

        Assert.Equal(new[] { "Melee cleave 300", "Monsters +42 levels", "Finish early +5:00" },
            mechanics.Select(mechanic => mechanic.Label));
        Assert.Contains("within 300 units of you", mechanics[0].Description);
        Assert.Contains("300 seconds", mechanics[2].Description);
    }

    [Fact]
    public void WaveTrialExplainsWavesAndOmitsEarlyFinish()
    {
        var definition = new TimeTrialDefinition
        {
            ObjectiveType = "wave_survival",
            Rules = new TimeTrialRules
            {
                TimeLimitSeconds = 1800, WaveCount = 10, WaveInitialMobs = 3, WaveMobsAdded = 1,
                WaveLevelIncrease = 1, WavePreparationSeconds = 30, WaveBreakSeconds = 15,
                ObjectiveNameContains = "fin", WaveBossDirectorIds = new[] { "boss" }
            }
        };

        var labels = TimeTrialMechanics.Describe(definition).Select(mechanic => mechanic.Label).ToList();

        Assert.Equal(new[] { "Time limit 30:00", "10 waves", "30s to prepare", "Wipe ends the run", "Wave bosses" }, labels);
        Assert.Contains("up to 12 in wave 10", TimeTrialMechanics.Describe(definition)[1].Description);
    }

    [Theory]
    [InlineData(45, "0:45")]
    [InlineData(300, "5:00")]
    [InlineData(3725, "1:02:05")]
    public void FormatsSecondsWithoutMilliseconds(int seconds, string expected) =>
        Assert.Equal(expected, TimeTrialMechanics.FormatSeconds(seconds));
}
