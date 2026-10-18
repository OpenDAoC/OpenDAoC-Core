using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using DOL.Database;
using DOL.GS;

namespace Blackthorn.TimeTrials.Tests;

public class TimeTrialWaveTests
{
    private static TimeTrialRules Rules() => new()
    {
        TimeLimitSeconds = 3600, ObjectiveNameContains = "test monster", WaveCount = 3,
        WaveInitialMobs = 2, WaveMobsAdded = 1, WavePreparationSeconds = 5, WaveBreakSeconds = 2,
        WaveEntry = new() { X = 1000, Y = 1000, Z = 1 },
        WaveSpawn = new() { X = 2000, Y = 1000, Z = 1 }
    };

    [Fact]
    public void WavePreparationBreaksAndFinalWaveAreEnforced()
    {
        var rules = Rules();
        var progress = new TimeTrialWaveProgress();
        Assert.False(progress.TryStartWave(999999, rules));
        progress.Prepare(1000, rules);
        Assert.False(progress.TryStartWave(5999, rules));
        Assert.True(progress.TryStartWave(6000, rules));
        Assert.Equal(2, progress.RemainingMobs);
        Assert.False(progress.TryStartWave(10000, rules));
        Assert.False(progress.RecordKill(7000, rules));
        Assert.True(progress.RecordKill(8000, rules));
        Assert.False(progress.RecordKill(8001, rules));
        Assert.Equal(1, progress.CompletedWaves);
        Assert.False(progress.TryStartWave(9999, rules));
        Assert.True(progress.TryStartWave(10000, rules));
        Assert.Equal(3, progress.RemainingMobs);
        for (int i = 0; i < 3; i++) progress.RecordKill(11000, rules);
        Assert.True(progress.TryStartWave(13000, rules));
        Assert.Equal(4, progress.RemainingMobs);
        for (int i = 0; i < 4; i++) progress.RecordKill(14000, rules);
        Assert.Equal(3, progress.CompletedWaves);
        Assert.False(progress.TryStartWave(9999999, rules));
    }

    [Theory]
    [InlineData(0, 1, 0)]
    [InlineData(101, 1, 0)]
    [InlineData(10, 64, 1)]
    [InlineData(10, 1, -1)]
    [InlineData(2, int.MaxValue, int.MaxValue)]
    public void InvalidWavePopulationIsRejected(int waves, int first, int growth)
    {
        var rules = Rules();
        rules.WaveCount = waves;
        rules.WaveInitialMobs = first;
        rules.WaveMobsAdded = growth;
        Assert.False(rules.TryValidate("wave_survival", out _));
    }

    [Fact]
    public void WaveArenaAndTimeLimitAreRequired()
    {
        var rules = Rules();
        Assert.True(rules.TryValidate("wave_survival", out _));
        rules.WaveSpawn = null;
        Assert.False(rules.TryValidate("wave_survival", out _));
        rules = Rules();
        rules.TimeLimitSeconds = 0;
        Assert.False(rules.TryValidate("wave_survival", out _));
        rules = Rules();
        rules.ObjectiveNameContains = "";
        Assert.False(rules.TryValidate("wave_survival", out _));
    }

    [Fact]
    public void ScalingCapsLevelAndWaveMedalsIgnoreKills()
    {
        var rules = Rules();
        rules.WaveLevelIncrease = 10;
        Assert.Equal(65, rules.GetWaveMobLevel(60, 3));
        rules.MobLevelBonus = 42;
        Assert.Equal(52, rules.GetWaveMobLevel(10, 1));
        Assert.Equal(62, rules.GetWaveMobLevel(10, 2));
        Assert.Equal(65, rules.GetWaveMobLevel(10, 3));
        rules.Gold = 3;
        rules.Silver = 2;
        rules.Bronze = 1;
        Assert.True(rules.TryValidate("wave_survival", out _));
        Assert.Equal("None", rules.GetMedal("wave_survival", 1, 10000, 0));
        Assert.Equal("Bronze", rules.GetMedal("wave_survival", 1, 10000, 1));
        Assert.Equal("Silver", rules.GetMedal("wave_survival", 1, 10000, 2));
        Assert.Equal("Gold", rules.GetMedal("wave_survival", 999999, 0, 3));
        rules.Gold = 4;
        Assert.False(rules.TryValidate("wave_survival", out _));
    }

    [Fact]
    public void ServiceIgnoresDuplicateAndPreviousWaveDeathEvents()
    {
        var rules = Rules();
        var run = new TimeTrialRunState
        {
            Status = "Running", StartedTick = 0,
            Definition = new() { ObjectiveType = "wave_survival", Rules = rules },
            DbRun = new() { Status = "Running" }
        };
        var instance = new TimeTrialInstance(64990, new RegionData { Mobs = Array.Empty<DbMob>() }) { Run = run };
        run.Instance = instance;
        // Scoring only needs mob identity; NPC construction requires server property calculators.
        var first = (GameNPC)RuntimeHelpers.GetUninitializedObject(typeof(GameNPC));
        var second = (GameNPC)RuntimeHelpers.GetUninitializedObject(typeof(GameNPC));
        run.ObjectiveMobs.Add(first);
        run.ObjectiveMobs.Add(second);
        run.Waves.Prepare(0, rules);
        run.Waves.TryStartWave(5000, rules);
        var method = typeof(TimeTrialService).GetMethod("ProcessObjectiveMobDying", BindingFlags.NonPublic | BindingFlags.Instance)!;
        void Die(GameNPC mob, long tick) => method.Invoke(TimeTrialService.Instance, new object[] { instance, mob, tick });
        Die(first, 6000);
        Die(first, 6001);
        Assert.Equal(1, run.DbRun.KilledMobs);
        Die(second, 7000);
        Assert.Equal(1, run.DbRun.WavesCompleted);
        run.ObjectiveMobs.Clear();
        run.KilledObjectiveMobs.Clear();
        run.Waves.TryStartWave(9000, rules);
        Die(second, 10000);
        Assert.Equal(2, run.DbRun.KilledMobs);
        Assert.Equal(3, run.Waves.RemainingMobs);
    }

    [Fact]
    public void WaveMobsDoNotAwardOrdinaryLootOrExperience()
    {
        var mob = (TimeTrialWaveMob)RuntimeHelpers.GetUninitializedObject(typeof(TimeTrialWaveMob));
        Assert.False(mob.CanDropLoot);
        Assert.Equal(GameNPC.RewardEligibility.DeniedInvalid, mob.RewardStatus);
    }

    [Fact]
    public void LeaderboardTieBreakersPrecedeSqlLimit()
    {
        var query = DB.Column("Status").IsEqualTo("Completed").OrderBy(10,
            (DB.Column("WavesCompleted"), true), (DB.Column("KilledMobs"), true),
            (DB.Column("DurationMilliseconds"), false), (DB.Column("RunId"), false));
        string sql = query.ParameterizedText;
        Assert.True(sql.IndexOf("WavesCompleted", StringComparison.Ordinal) < sql.IndexOf("KilledMobs", StringComparison.Ordinal));
        Assert.True(sql.IndexOf("KilledMobs", StringComparison.Ordinal) < sql.IndexOf("DurationMilliseconds", StringComparison.Ordinal));
        Assert.True(sql.IndexOf("RunId", StringComparison.Ordinal) < sql.IndexOf("LIMIT", StringComparison.Ordinal));
        Assert.DoesNotContain("Completed", sql.Replace("WavesCompleted", ""));
        Assert.Equal(2, query.Parameters.Length);
    }
}
