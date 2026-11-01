using DOL.GS;
using DOL.GS.Services;

namespace Blackthorn.UnitTests;

public sealed class EconomyPeerPolicyTests
{
    private const long Platinum = EconomyGuardOptions.Platinum;
    private static EconomyGain Money(string account, long amount = 1, bool bot = false) =>
        new(account, account + "-character", account, 34, 2, 240, 0, 0, 0,
            EconomyGainKind.GeneratedMoney, (int)EMoneySource.MobKill, amount, 0, 0, amount, IsBot: bot);
    private static EconomyGain Xp(string account, double levels, bool bot = false) =>
        Money(account, bot: bot) with { Kind = EconomyGainKind.Experience, Source = (int)eXPSource.Quest, LevelFractions = levels };
    private static EconomyGuardOptions PeerOptions() => new()
    {
        MoneyWarningMinute = 100 * Platinum, MoneyWarningHour = 100 * Platinum,
        MoneyCriticalMinute = 1000 * Platinum, GlobalMoneyCriticalMinute = 10000 * Platinum,
        XpWarningMinute = 100, XpWarningHour = 100, XpCriticalMinute = 1000
    };
    private static void Peers(EconomyExploitDetector detector, bool bot, long now, double xp = .25, long money = 1)
    {
        for (int i = 0; i < 20; i++)
        {
            string account = (bot ? "bot" : "human") + i;
            detector.Record(Money(account, money, bot), now);
            detector.Record(Xp(account, xp, bot), now);
        }
    }

    [Fact]
    public void TwoHumanQuestersCannotBeComparedToTheBotPopulation()
    {
        var detector = new EconomyExploitDetector(new());
        Peers(detector, true, 0, .01);
        detector.Record(Money("Grins"), 0);
        detector.Record(Money("Amaya"), 0);
        Peers(detector, true, 600_000, .01);
        foreach (string account in new[] { "Grins", "Amaya" })
            for (int i = 0; i < 3; i++) Assert.Null(detector.Record(Xp(account, 1.14), 600_000 + i * 61_000));
        var result = detector.Sweep(722_000);
        Assert.Empty(result.Alerts);
        Assert.Equal(22, detector.AccountCount);
        // All rewards were retained despite skipping peer comparison for the two humans.
        Assert.Equal(22, result.Summaries.Count);
        Assert.Equal(3.42, Assert.Single(result.Summaries, s => s.Account == "Grins").Hour.Xp, 6);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EachCohortUsesItsOwnBaselineAndXpAnomaliesAreAuditOnly(bool bot)
    {
        var detector = new EconomyExploitDetector(new());
        Peers(detector, bot, 0, .01);
        Peers(detector, !bot, 0, .01);
        detector.Record(Money("suspect", bot: bot), 0);
        Peers(detector, bot, 600_000, .01);
        Peers(detector, !bot, 600_000, .01);
        detector.Record(Xp("suspect", 1.7, bot), 600_000);
        detector.Record(Xp("suspect", 1.7, bot), 720_000);
        var alert = Assert.Single(detector.Sweep(720_000).Alerts);
        Assert.True(alert.AuditOnly);
        Assert.False(alert.RequiresNotification);
        Assert.False(alert.Critical);
        Assert.Contains("20 other active " + (bot ? "bot" : "human") + " accounts", alert.Reason);
        Assert.Contains("Peer XP/hour", alert.Reason);
        Assert.Equal(3.4, alert.Account.Hour.Xp, 6);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MoneyPeersRemainSeparateAndContinueWarningWithGrossEvidence(bool bot)
    {
        var detector = new EconomyExploitDetector(PeerOptions());
        Peers(detector, bot, 0);
        // High earners in the opposite cohort must not hide this cohort's anomaly.
        Peers(detector, !bot, 0, money: 20 * Platinum);
        detector.Record(Money("suspect", bot: bot), 0);
        Peers(detector, bot, 600_000);
        Peers(detector, !bot, 600_000, money: 20 * Platinum);
        detector.Record(Money("suspect", 30 * Platinum, bot), 600_000);
        var alert = Assert.Single(detector.Sweep(600_000).Alerts);
        Assert.False(alert.AuditOnly);
        Assert.Contains("Peer money/hour", alert.Reason);
        Assert.Contains("20 other active " + (bot ? "bot" : "human") + " accounts", alert.Reason);
        Assert.Equal(!bot, EconomyGuardService.ShouldSendStaffChat(alert));
        Assert.True(alert.RequiresNotification); // Bot evidence/Discord still follow the pipeline.
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PeerXpAuditDoesNotDelayMoneyOrAbsoluteXpAlerts(bool xpWarning)
    {
        var detector = new EconomyExploitDetector(new());
        Peers(detector, false, 0, .01);
        detector.Record(Money("suspect"), 0);
        Peers(detector, false, 600_000, .01);
        detector.Record(Xp("suspect", 1.4), 600_000);
        detector.Record(Xp("suspect", 1.4), 720_000);
        Assert.True(Assert.Single(detector.Sweep(720_000).Alerts).AuditOnly);
        var warning = detector.Record(xpWarning ? Xp("suspect", .2) : Money("suspect", Platinum), 720_001)!;
        Assert.False(warning.AuditOnly);
        Assert.Contains(xpWarning ? "level fraction rate" : "money rate", warning.Reason);
        var critical = detector.Record(Xp("suspect", 10), 720_002)!;
        Assert.True(critical.Critical);
        Assert.False(critical.AuditOnly);
    }

    [Fact]
    public void AnAbsoluteMoneyReportDoesNotBecomeANewPeerWarningAfterTheCooldown()
    {
        var detector = new EconomyExploitDetector(new() { MoneyWarningMinute = 10 * Platinum });
        Peers(detector, false, 0);
        detector.Record(Money("suspect"), 0);
        Peers(detector, false, 600_000);
        Assert.NotNull(detector.Record(Money("suspect", 5 * Platinum), 600_000));
        Peers(detector, false, 900_001);
        detector.Record(Money("suspect"), 900_001);
        Assert.Empty(detector.Sweep(900_001).Alerts);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PeerEpisodesDoNotRepeatForFlatOrDecreasingRatesButReportDoubling(bool xp)
    {
        var detector = new EconomyExploitDetector(PeerOptions());
        Peers(detector, false, 0);
        detector.Record(Money("suspect"), 0);
        Peers(detector, false, 600_000);
        detector.Record(xp ? Xp("suspect", 30) : Money("suspect", 30 * Platinum), 600_000);
        Assert.Single(detector.Sweep(600_000).Alerts);
        // Keep the suspect and peer cohort active beyond the old five-minute cooldown.
        Peers(detector, false, 900_001);
        detector.Record(Money("suspect"), 900_001);
        Assert.Empty(detector.Sweep(900_001).Alerts);
        detector.Record(xp ? Xp("suspect", 20) : Money("suspect", 20 * Platinum), 900_002);
        Assert.Empty(detector.Sweep(900_002).Alerts); // 50 is not twice the reported 30.
        detector.Record(xp ? Xp("suspect", 11) : Money("suspect", 11 * Platinum), 900_003);
        var escalated = Assert.Single(detector.Sweep(900_003).Alerts);
        Assert.Equal(xp, escalated.AuditOnly);
        Assert.Empty(detector.Sweep(900_004).Alerts);
        // Once the previous rewards expire, the remaining rate is lower, not a new episode.
        Peers(detector, false, 4_300_000);
        detector.Record(Money("suspect"), 4_300_000);
        Assert.Empty(detector.Sweep(4_300_000).Alerts);
        Peers(detector, false, 5_000_000);
        detector.Record(Money("suspect"), 5_000_000);
        Assert.Empty(detector.Sweep(5_000_000).Alerts); // Below the floor: re-arm.
        detector.Record(xp ? Xp("suspect", 30) : Money("suspect", 30 * Platinum), 5_000_001);
        Assert.Single(detector.Sweep(5_000_001).Alerts);
    }

    [Fact]
    public void MoneyAndXpPeerEventsAreSeparateSoXpCannotDisappearIntoAStaffWarning()
    {
        var detector = new EconomyExploitDetector(PeerOptions());
        Peers(detector, false, 0);
        detector.Record(Money("suspect"), 0);
        Peers(detector, false, 600_000);
        detector.Record(Money("suspect", 30 * Platinum), 600_000);
        detector.Record(Xp("suspect", 30), 600_000);
        var alerts = detector.Sweep(600_000).Alerts;
        Assert.Equal(2, alerts.Count);
        Assert.Single(alerts, a => a.AuditOnly && a.Reason.Contains("XP/hour"));
        Assert.Single(alerts, a => !a.AuditOnly && a.Reason.Contains("money/hour"));
    }

    [Theory]
    [InlineData("money")]
    [InlineData("xp")]
    [InlineData("transfers")]
    public void AbsoluteWarningEpisodesRequireEscalationAndRearmAfterRecovery(string kind)
    {
        var detector = new EconomyExploitDetector(new()
        {
            MoneyWarningMinute = kind == "money" ? 10 * Platinum : Platinum,
            MoneyCriticalMinute = kind == "transfers" ? 100 * Platinum : 10 * Platinum
        });
        EconomyGain gain = kind switch
        {
            "xp" => Xp("suspect", 1),
            "transfers" => Money("suspect", 50 * Platinum) with { Kind = EconomyGainKind.TransferredMoney, Source = (int)EMoneySource.Trade },
            _ => Money("suspect", 5 * Platinum)
        };
        // Use hour-only XP warnings, avoiding the independent critical minute threshold.
        if (kind == "xp")
        {
            gain = Xp("suspect", 1);
            for (int i = 0; i < 9; i++) Assert.Null(detector.Record(gain, i * 61_000));
        }
        long start = kind == "xp" ? 549_000 : 0;
        var first = detector.Record(gain, start)!;
        Assert.False(first.Critical);
        Assert.Null(detector.Record(Money("suspect"), start + 300_001));
        if (kind == "xp")
        {
            for (int i = 0; i < 9; i++) Assert.Null(detector.Record(gain, start + 361_000 + i * 61_000));
            Assert.NotNull(detector.Record(gain, start + 910_000)); // Hour score doubles to 20 levels.
        }
        else
            Assert.NotNull(detector.Record(gain, start + 300_002));
        detector.Sweep(10_000_000); // Expire old windows and re-arm/evict the account.
        if (kind == "xp")
        {
            for (int i = 0; i < 9; i++) Assert.Null(detector.Record(gain, 10_000_001 + i * 61_000));
        }
        Assert.NotNull(detector.Record(gain, 10_549_001));
    }

    [Fact]
    public async Task AuditOnlyEvidenceNeverEntersNotificationQueueButCriticalsAndTestsStayDeliverable()
    {
        List<EconomyAlert> persisted = new(), notified = new(), contained = new();
        var pipeline = new EconomyAlertPipeline(persisted.Add, a => { notified.Add(a); return Task.CompletedTask; }, contained.Add, null);
        var audit = new EconomyAlert("xp-peer", false, "Peer XP", DateTime.UtcNow,
            new("suspect", Money("suspect"), default, default, [], []), 0, AuditOnly: true);
        var critical = audit with { IncidentId = "critical", Critical = true };
        var test = audit with { IncidentId = "test", Test = true };
        Assert.True(pipeline.TryPublish(audit));
        Assert.True(pipeline.TryPublish(critical));
        Assert.True(pipeline.TryPublish(test));
        await pipeline.CompleteAsync(TimeSpan.FromSeconds(5));
        Assert.Equal([audit, critical, test], persisted);
        Assert.Equal([critical, test], notified);
        Assert.Same(critical, Assert.Single(contained));
        Assert.False(EconomyGuardService.ShouldSendStaffChat(audit));
        Assert.True(EconomyGuardService.ShouldSendStaffChat(critical));
        Assert.True(EconomyGuardService.ShouldSendStaffChat(test));
        Assert.Equal(0, pipeline.DroppedNotifications);
    }
}
