using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using DOL.Database;
using DOL.GS;
using DOL.GS.Bots;
using Xunit;

namespace Blackthorn.Bots.Tests;

public sealed class BotPolicyTests
{
    [Fact]
    public void SettingsSurviveSavingAndStayInBounds()
    {
        BotPolicy policy = new();
        policy[BotPolicy.RestUntilManaKnob] = 72;
        policy[BotPolicy.MaxPackKnob] = 99; // Above its bound.

        BotPolicy loaded = BotPolicy.Parse(policy.Serialize());
        Assert.Equal(72, loaded.RestUntilMana);
        Assert.Equal((int) BotPolicy.MaxPackKnob.Max, loaded.MaxPack);
        // Unknown and missing settings keep their defaults.
        Assert.Equal((int) BotPolicy.RestBelowManaKnob.Default, BotPolicy.Parse("nonsense=3;").RestBelowMana);

        Random random = new(7);
        BotPolicy mutated = policy;
        for (int i = 0; i < 200; i++)
            mutated = mutated.Mutated(random.NextDouble, rate: 1, size: 0.5);
        foreach (BotPolicy.Knob knob in BotPolicy.Knobs)
            Assert.InRange(mutated[knob], knob.Min, knob.Max);
        // Getting up is never below where a rest starts.
        Assert.True(mutated.RestUntilMana >= mutated.RestBelowMana + 10);
    }

    [Fact]
    public void EachGenerationTheWorstCopyTheBest()
    {
        BotEvolution.Reset();
        long start = GameLoop.GameLoopTime;
        List<BotParty> parties = new();
        for (int i = 0; i < 10; i++)
        {
            BotParty party = new(new DBAutoBotParty { Kind = nameof(BotPartyKind.Group), Policy = $"restUntilMana={40 + i * 5}" });
            // Party i kills i * 10 monsters in its time: the higher the rest setting here, the better.
            for (int kill = 0; kill < i * 10; kill++)
                party.Kills.Note(new object(), start);
            parties.Add(party);
        }

        BotEvolution.Evolve(start + BotEvolution.MeasureMilliseconds + 1, parties, new Random(3).NextDouble);

        // The two worst (rest until 40 and 45) now play near the two best (80, 85), nudged a little at most.
        double nudge = 0.15 * (BotPolicy.RestUntilManaKnob.Max - BotPolicy.RestUntilManaKnob.Min);
        foreach (BotParty worst in parties.Take(2))
            Assert.InRange(worst.Policy[BotPolicy.RestUntilManaKnob], 80 - nudge, 85 + nudge);
        Assert.Equal(1, BotEvolution.Generation);
        Assert.Contains(BotEvolution.Log, line => line.Contains("Group"));
    }
}

public sealed class BotLearningTests
{
    [Fact]
    public void ACampThatWentBadlyScoresBelowAnAverageOne()
    {
        BotLearning.Forget();
        HuntingSpot good = new() { Region = 1, Center = new Vector3(10_000, 10_000, 0) };
        HuntingSpot deadly = new() { Region = 1, Center = new Vector3(40_000, 10_000, 0) };

        // Both hunted for 20 minutes; the good one gave 8 kills a minute, the deadly one 2 and many deaths.
        BotLearning.CampTime(good, 20, 20 * 60_000);
        BotLearning.CampTime(deadly, 20, 20 * 60_000);
        for (int i = 0; i < 160; i++)
            BotLearning.CampKill(good, 20);
        for (int i = 0; i < 40; i++)
            BotLearning.CampKill(deadly, 20);
        for (int i = 0; i < 6; i++)
            BotLearning.CampDeath(deadly, 20);
        BotLearning.CampWipe(deadly, 20);

        double goodScore = BotLearning.CampScoreAdjustment(good.Region, good.Center, 20);
        double deadlyScore = BotLearning.CampScoreAdjustment(deadly.Region, deadly.Center, 20);
        Assert.True(goodScore > 0, $"good camp {goodScore}");
        Assert.True(deadlyScore < -50, $"deadly camp {deadlyScore}");
        // Another level band knows nothing about it yet.
        Assert.Equal(0, BotLearning.CampScoreAdjustment(deadly.Region, deadly.Center, 40));
    }

    [Fact]
    public void AMonsterThatKeepsKillingBotsIsAvoided()
    {
        BotLearning.Forget();
        for (int i = 0; i < 20; i++)
            BotLearning.MobKilled("bog troll", 20, 8);
        Assert.False(BotLearning.IsKnownKiller("Bog Troll", 20, 8));

        for (int i = 0; i < 3; i++)
            BotLearning.MobKilledABot("bog troll", 20, 8);
        Assert.True(BotLearning.IsKnownKiller("Bog Troll", 21, 8));
        // Only for that level band and party size.
        Assert.False(BotLearning.IsKnownKiller("Bog Troll", 30, 8));
        Assert.False(BotLearning.IsKnownKiller("Bog Troll", 20, 1));
    }

    [Fact]
    public void AKillerStopsBeingOneOnceBotsWinMostFightsAndTheVersionMoves()
    {
        BotLearning.Forget();
        object empty = BotLearning.KillersVersion;
        for (int i = 0; i < 3; i++)
            BotLearning.MobKilledABot("marsh wyrm", 20, 8);
        Assert.True(BotLearning.IsKnownKiller("Marsh Wyrm", 20, 8));
        object learned = BotLearning.KillersVersion;
        Assert.NotSame(empty, learned);

        // A kill that changes nothing keeps the published set (and what was worked out from it).
        BotLearning.MobKilled("marsh wyrm", 20, 8);
        Assert.Same(learned, BotLearning.KillersVersion);

        // Three deaths against thirty wins is no more than one in ten: no longer a killer.
        for (int i = 0; i < 29; i++)
            BotLearning.MobKilled("marsh wyrm", 20, 8);
        Assert.False(BotLearning.IsKnownKiller("Marsh Wyrm", 20, 8));
        Assert.NotSame(learned, BotLearning.KillersVersion);
        Assert.Empty(BotLearning.KnownKillers());
    }
}
