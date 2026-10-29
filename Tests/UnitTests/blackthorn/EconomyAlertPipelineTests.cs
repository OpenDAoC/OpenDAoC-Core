using DOL.GS.Services;

namespace Blackthorn.UnitTests;

public sealed class EconomyAlertPipelineTests
{
    private static EconomyAlert Alert(string id = "test", bool critical = false, bool test = false) =>
        new(id, critical, "Test incident", DateTime.UtcNow,
            new("account", default, default, default, [], []), 0, test);

    [Fact]
    public async Task ProducerNeverRunsPersistenceInlineAndShutdownDrainsEveryAcceptedAlertInOrder()
    {
        using var publishing = new ThreadLocal<bool>();
        int failures = 0;
        List<string> persisted = new();
        var pipeline = new EconomyAlertPipeline(alert =>
        {
            Assert.False(publishing.Value);
            persisted.Add(alert.IncidentId);
        }, _ => Task.CompletedTask, null, () => Interlocked.Increment(ref failures));
        publishing.Value = true;
        for (int i = 0; i < 100; i++) Assert.True(pipeline.TryPublish(Alert(i.ToString())));
        publishing.Value = false;
        await pipeline.CompleteAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(Enumerable.Range(0, 100).Select(x => x.ToString()), persisted);
        Assert.Equal(0, failures);
        Assert.Equal(0, pipeline.DroppedEvidence);
    }

    [Fact]
    public async Task FullEvidenceQueueDoesNotBlockProducerOrCriticalContainment()
    {
        TaskCompletionSource entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        int contained = 0, persisted = 0;
        var pipeline = new EconomyAlertPipeline(_ =>
        {
            entered.TrySetResult();
            if (!release.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException();
            Interlocked.Increment(ref persisted);
        }, _ => Task.CompletedTask, _ => Interlocked.Increment(ref contained), null, evidenceCapacity: 1);
        try
        {
            Assert.True(pipeline.TryPublish(Alert("in-worker")));
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(pipeline.TryPublish(Alert("queued")));
            Assert.False(pipeline.TryPublish(Alert("urgent", critical: true)));
            Assert.Equal(1, contained);
            Assert.False(pipeline.TryPublish(Alert("delivery-test", critical: true, test: true)));
            Assert.Equal(1, contained);
            Assert.Equal(2, pipeline.DroppedEvidence);
        }
        finally
        {
            release.Set();
            await pipeline.CompleteAsync(TimeSpan.FromSeconds(5));
        }
        Assert.Equal(2, persisted);
        Assert.Equal(0, pipeline.PersistenceFailures);
    }

    [Fact]
    public async Task BlockedDiscordCannotDelayLocalPersistenceAndBothQueuesRemainBounded()
    {
        TaskCompletionSource notificationEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource releaseNotification = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource allPersisted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int persisted = 0, notified = 0;
        var pipeline = new EconomyAlertPipeline(_ =>
        {
            if (Interlocked.Increment(ref persisted) == 11) allPersisted.TrySetResult();
        }, async _ =>
        {
            Interlocked.Increment(ref notified);
            notificationEntered.TrySetResult();
            await releaseNotification.Task;
        }, null, null, evidenceCapacity: 16, notificationCapacity: 1);
        try
        {
            Assert.True(pipeline.TryPublish(Alert("first")));
            await notificationEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            for (int i = 0; i < 10; i++) Assert.True(pipeline.TryPublish(Alert(i.ToString())));
            await allPersisted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(11, persisted);
            Assert.Equal(0, pipeline.DroppedEvidence);
        }
        finally
        {
            // Finish local persistence while remote delivery is still blocked, to make
            // queue saturation deterministic rather than depending on thread scheduling.
            await pipeline.CompleteAsync(TimeSpan.Zero);
            releaseNotification.TrySetResult();
            await pipeline.CompleteAsync(TimeSpan.FromSeconds(5));
        }
        Assert.Equal(9, pipeline.DroppedNotifications);
        Assert.Equal(2, notified);
    }

    [Fact]
    public async Task PersistenceFailureIsCountedAndDoesNotStrandLaterEvidenceOrNotifications()
    {
        int reports = 0;
        List<string> persisted = new(), notified = new();
        var pipeline = new EconomyAlertPipeline(alert =>
        {
            if (alert.IncidentId == "broken") throw new IOException("Simulated disk/serialization failure");
            persisted.Add(alert.IncidentId);
        }, alert => { notified.Add(alert.IncidentId); return Task.CompletedTask; },
            null, () => Interlocked.Increment(ref reports));
        pipeline.TryPublish(Alert("broken"));
        pipeline.TryPublish(Alert("next"));
        await pipeline.CompleteAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(["next"], persisted);
        Assert.Equal(["broken", "next"], notified);
        Assert.Equal(1, pipeline.PersistenceFailures);
        Assert.Equal(1, reports);
    }
}
