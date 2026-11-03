using System.Runtime.CompilerServices;
using DOL.Database;
using DOL.GS;
using DOL.GS.Bots;
using DOL.GS.PacketHandler;
using DOL.GS.Services;

namespace Blackthorn.UnitTests;

public sealed class EconomyAlertNoiseTests
{
    private const long Platinum = EconomyGuardOptions.Platinum;

    private static EconomyGain Money(long amount, EMoneySource source = EMoneySource.MobKill,
        string account = "player", bool bot = false) =>
        new(account, account + "-id", "Character", 11, 1, 1, 0, 0, 0,
            EconomyExploitDetector.ClassifyMoney(source), (int)source, amount, 0, 0, amount,
            DateTime.UtcNow, IsBot: bot);

    private static EconomyGain Xp(double fraction, bool bot = false) => Money(100, bot: bot) with
        { Kind = EconomyGainKind.Experience, Source = (int)eXPSource.Quest, LevelFractions = fraction };

    [Theory]
    [InlineData(false, false, false, true)]
    [InlineData(false, true, false, true)]
    [InlineData(true, false, false, false)]
    [InlineData(true, true, false, true)]
    [InlineData(true, false, true, true)]
    public void StaffChatMutesOnlyOrdinaryBotWarnings(bool bot, bool critical, bool test, bool expected)
    {
        var gain = Money(1, bot: bot);
        var alert = new EconomyAlert("test", critical, "Test", DateTime.UtcNow,
            new(gain.Account, gain, default, default, [], [gain]), 0, test);
        Assert.Equal(expected, EconomyGuardService.ShouldSendStaffChat(alert));
    }

    [Fact]
    public void BotClassificationUsesRuntimeTypesAndSimulationFlagRatherThanAccountPrefix()
    {
        var bot = (BotPlayer)RuntimeHelpers.GetUninitializedObject(typeof(BotPlayer));
        Assert.True(EconomyGuardService.IsBotPlayer(bot));
        var simulated = (GamePlayer)RuntimeHelpers.GetUninitializedObject(typeof(GamePlayer));
        simulated.PlayerSimType = ePlayerSimType.WIZARD_PBAOE;
        Assert.True(EconomyGuardService.IsBotPlayer(simulated));

        GameClient client = new(null)
        {
            Out = new DummyPacketLib(),
            Account = new DbAccount { Name = "bot_human_account", Language = "EN", Characters = [] }
        };
        GamePlayer human = new(client, new DbCoreCharacter { Name = "Human", Race = (int)eRace.Norseman, Level = 11 });
        Assert.False(EconomyGuardService.IsBotPlayer(human));
    }

    [Fact]
    public async Task BotsStillProduceCountersAuditEvidenceDiscordNotificationsAndCriticalContainment()
    {
        var detector = new EconomyExploitDetector(new());
        var warning = detector.Record(Xp(1.81, bot: true), 0)!;
        Assert.False(warning.Critical);
        Assert.True(warning.Account.LastGain.IsBot);
        var summary = Assert.Single(detector.Sweep(0).Summaries);
        Assert.True(summary.IsBot);
        Assert.Equal(1.81, summary.Minute.Xp);
        Assert.Equal(100, Assert.Single(summary.Sources).Amount);
        var critical = detector.Record(Money(10 * Platinum, bot: true), 1000)!;
        Assert.True(critical.Critical); // A warning never postpones critical escalation.

        List<EconomyAlert> persisted = new(), discord = new(), staff = new(), containment = new();
        var pipeline = new EconomyAlertPipeline(persisted.Add, alert =>
        {
            if (EconomyGuardService.ShouldSendStaffChat(alert)) staff.Add(alert);
            discord.Add(alert);
            return Task.CompletedTask;
        }, containment.Add, null);
        Assert.True(pipeline.TryPublish(warning));
        Assert.True(pipeline.TryPublish(critical));
        await pipeline.CompleteAsync(TimeSpan.FromSeconds(5));
        Assert.Equal([warning, critical], persisted);
        Assert.Equal([warning, critical], discord);
        Assert.Same(critical, Assert.Single(staff));
        Assert.Same(critical, Assert.Single(containment));
    }

    [Fact]
    public void I50ProvisioningIsAuditedWithoutMoneyTransferExperienceOrGlobalRateAlarms()
    {
        var detector = new EconomyExploitDetector(new());
        for (int i = 0; i < 3; i++)
            Assert.Null(detector.Record(Money(100 * Platinum, EMoneySource.I50StarterGrant, "i50-" + i), 0));
        var summaries = detector.Sweep(0).Summaries;
        Assert.Equal(3, summaries.Count);
        foreach (var summary in summaries)
        {
            Assert.Equal(default, summary.Minute);
            Assert.Equal(default, summary.Hour);
            var grant = Assert.Single(summary.Sources);
            Assert.Equal(EconomyGainKind.ProvisionedMoney, grant.Kind);
            Assert.Equal("I50StarterGrant", grant.SourceName);
            Assert.Equal(100 * Platinum, grant.Amount);
            Assert.Equal(1, grant.Count);
        }
        Assert.Null(detector.Record(Xp(0.219) with { Account = "i50-0" }, 3000));
        Assert.Null(detector.Record(Money(1, account: "another-player"), 3000));
    }

    [Fact]
    public void AnUnclassifiedHundredPlatinumAwardStillRaisesCritical()
    {
        var detector = new EconomyExploitDetector(new());
        var alert = detector.Record(Money(100 * Platinum, EMoneySource.Unknown), 0)!;
        Assert.True(alert.Critical);
        Assert.Equal(100 * Platinum, alert.Account.Minute.Money);
    }

    [Theory]
    [InlineData(10)]
    [InlineData(100)]
    public void AccountAndGlobalCriticalsSuppressFollowUpWarningsButKeepAllRewards(long platinum)
    {
        var detector = new EconomyExploitDetector(new());
        Assert.True(detector.Record(Money(platinum * Platinum), 0)!.Critical);
        Assert.Null(detector.Record(Xp(0.219), 3000));
        Assert.Null(detector.Record(Money(1), 3001));
        var summary = Assert.Single(detector.Sweep(3001).Summaries);
        Assert.Equal(platinum * Platinum + 1, summary.Minute.Money);
        Assert.Equal(0.219, summary.Minute.Xp);
        Assert.Equal(2, summary.Sources.Length);
        // A cooldown expiring is no longer sufficient: the same unresolved,
        // decreasing anomaly must not generate another warning after a critical.
        Assert.Null(detector.Record(Money(1), 300_001));
    }

    [Fact]
    public void ARecentCriticalAlsoSuppressesThePeerWarningForTheSameAccount()
    {
        var detector = new EconomyExploitDetector(new()
        {
            MoneyWarningMinute = 10_000, MoneyWarningHour = 10_000,
            MoneyCriticalMinute = 100_000, GlobalMoneyCriticalMinute = 1_000_000
        });
        detector.Record(Money(1), 0);
        for (int i = 0; i < 20; i++) detector.Record(Money(10, account: "peer-" + i), 0);
        for (int i = 0; i < 20; i++) detector.Record(Money(10, account: "peer-" + i), 600_000);
        Assert.True(detector.Record(Money(100_000), 600_000)!.Critical);
        Assert.Empty(detector.Sweep(600_001).Alerts);
    }
}
