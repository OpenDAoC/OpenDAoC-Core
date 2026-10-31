using System.Globalization;
using DOL.GS.Bots;

namespace Blackthorn.Bots.Tests;

[Collection("bot-server")]
public sealed class BotLookupTests : IDisposable
{
    public void Dispose() => BotLearning.Forget();

    [Theory]
    [InlineData("ALARM GOBLIN", "alarm goblin")]
    [InlineData("ÆGIR'S GUARD", "ægir's guard")]
    [InlineData("Σίγμα", "σίγμα")]
    [InlineData("GUARD|WITH|PIPES", "guard|with|pipes")]
    public void DangerLookupPreservesCaseBandsPartyKindsAndImmediateLearning(string stored, string lookup)
    {
        BotLearning.Forget();
        for (int i = 0; i < 3; i++) BotLearning.MobKilledABot(stored, 40, 8);
        Assert.True(BotLearning.IsKnownKiller(lookup, 44, 3));
        Assert.False(BotLearning.IsKnownKiller(lookup, 45, 8));
        Assert.False(BotLearning.IsKnownKiller(lookup, 40, 1));
        for (int i = 0; i < 29; i++) BotLearning.MobKilled(stored, 40, 8);
        Assert.True(BotLearning.IsKnownKiller(lookup, 40, 8));
        BotLearning.MobKilled(stored, 40, 8);
        Assert.False(BotLearning.IsKnownKiller(lookup, 40, 8));
    }

    [Fact]
    public void LongAndEmptyLookupsDoNotContaminateSubsequentKeys()
    {
        BotLearning.Forget();
        for (int i = 0; i < 3; i++) BotLearning.MobKilledABot("guard", 40, 8);
        Assert.False(BotLearning.IsKnownKiller(new string('X', 2000), 40, 8));
        Assert.False(BotLearning.IsKnownKiller("", 40, 8));
        Assert.False(BotLearning.IsKnownKiller(null, 40, 8));
        Assert.True(BotLearning.IsKnownKiller("GUARD", 40, 8));
        Assert.False(BotLearning.IsKnownKiller("GUARDS", 40, 8));
    }

    [Fact]
    public void UnusuallyLongNumericFormattingKeepsTheOriginalKeySemantics()
    {
        BotLearning.Forget();
        CultureInfo previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo culture = (CultureInfo)CultureInfo.InvariantCulture.Clone();
            culture.NumberFormat.NegativeSign = new string('~', 300);
            CultureInfo.CurrentCulture = culture;
            for (int i = 0; i < 3; i++) BotLearning.MobKilledABot("guard", -10, 8);
            Assert.True(BotLearning.IsKnownKiller("GUARD", -10, 8));
        }
        finally { CultureInfo.CurrentCulture = previous; BotLearning.Forget(); }
    }

    [Fact]
    public void SteadyStateItemAndDangerReadsAllocateNoManagedObjects()
    {
        BotLearning.Forget();
        for (int i = 0; i < 3; i++) BotLearning.MobKilledABot("guard", 40, 8);
        for (int i = 0; i < 1000; i++)
        {
            BotEconomyPolicy.MatchesId("IRON_DIRK#unique", "iron_dirk");
            BotLearning.IsKnownKiller("GUARD", 40, 8);
        }
        long before = GC.GetAllocatedBytesForCurrentThread();
        int matches = 0;
        for (int i = 0; i < 10_000; i++)
        {
            if (BotEconomyPolicy.MatchesId("IRON_DIRK#unique", "iron_dirk")) matches++;
            if (BotLearning.IsKnownKiller("GUARD", 40, 8)) matches++;
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(20_000, matches);
        Assert.Equal(0, allocated);
    }

    [Fact]
    public void ConcurrentDangerReadsKeepTheirKeysIndependent()
    {
        BotLearning.Forget();
        string[] names = { "ALPHA GUARD", "BETA GUARD", "ÆGIR'S GUARD" };
        foreach (string name in names)
            for (int i = 0; i < 3; i++) BotLearning.MobKilledABot(name, 40, 8);
        Parallel.For(0, 10_000, i =>
        {
            Assert.True(BotLearning.IsKnownKiller(names[i % names.Length], 40, 8));
            Assert.False(BotLearning.IsKnownKiller(names[i % names.Length], 45, 8));
        });
    }
}
