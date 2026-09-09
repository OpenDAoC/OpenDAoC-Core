using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;
using System.Runtime.CompilerServices;
using Blackthorn.GS;
using Blackthorn.GS.NpcDirector;
using Blackthorn.GS.QuestDirector;
using DOL.GS;

namespace Blackthorn.UnitTests;

[Collection("Director performance")]
public sealed class DirectorConcurrencyTests
{
    private static GamePlayer Player() => (GamePlayer)RuntimeHelpers.GetUninitializedObject(typeof(GamePlayer));

    // A monitor is thread-affine; use a bounded dedicated worker rather than await
    // while the test owns a gate, or relying on xUnit's synchronization context.
    private static T OnWorker<T>(Func<T> action)
    {
        T result = default!;
        Exception? error = null;
        Thread thread = new(() => { try { result = action(); } catch (Exception ex) { error = ex; } }) { IsBackground = true };
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(5)), "Worker blocked on ownership.");
        Assert.Null(error);
        return result;
    }

    [Fact]
    public void NestedOwnershipDoesNotReleaseTheOuterGate()
    {
        DirectorExecutionGate gate = new();
        using (gate.Enter())
        {
            using (gate.Enter()) { }
            Assert.False(OnWorker(() =>
            {
                bool acquired = gate.TryEnter(out var scope);
                scope.Dispose();
                return acquired;
            }));
        }
        Assert.True(OnWorker(() =>
        {
            bool acquired = gate.TryEnter(out var scope);
            scope.Dispose();
            return acquired;
        }));
    }

    [Fact]
    public void RuntimeReloadAndProgressSharePlayerOwnership()
    {
        GamePlayer player = Player();
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.Parse("""
            <quest id="ownership" version="1" name="Ownership" startNpcId="giver">
              <summary>Test</summary><story>Test</story><steps><step id="first">
              <description>First</description><objectives><kill mobId="wolf" count="10000" /></objectives>
              </step></steps></quest>
            """);
        QuestDirectorRuntimeState runtime = new(definition, owner: player);
        Assert.Same(DirectorExecutionGate.For(player), runtime.Gate);
        Parallel.For(0, 1000, i =>
        {
            if ((i & 1) == 0) Assert.True(runtime.TryRebind(definition with { Version = i + 2 }, out _));
            else runtime.ApplyObjectiveSignal(new("kill", "wolf"));
        });
        Assert.Equal(500, runtime.CreateSnapshot().ObjectiveProgress["first:0"]);
    }

    [Fact]
    public void BusyPlayerTimerRetriesWithoutBlockingOrExecuting()
    {
        GamePlayer player = Player();
        int calls = 0;
        ECSGameTimer timer = QuestDirectorNpcBehaviorService.ScheduleCallback(player, null!, _ => { calls++; return 0; }, 100);
        try
        {
            using (DirectorExecutionGate.For(player).Enter())
            {
                OnWorker(() => { timer.Tick(); return true; });
                Assert.True(timer.IsAlive);
                Assert.Equal(0, calls);
            }
            timer.Tick();
            Assert.False(timer.IsAlive);
            Assert.Equal(1, calls);
        }
        finally { QuestDirectorNpcBehaviorService.Suspend(player); }
    }

    [Fact]
    public void ScopedAndStandaloneNpcRuntimesUseTheSameWorldGate()
    {
        GameNPC npc = (GameNPC)RuntimeHelpers.GetUninitializedObject(typeof(GameNPC));
        NpcDirectorDefinition definition = new() { Id = "shared" };
        using NpcDirectorRuntime first = new(definition, npc, null!);
        using NpcDirectorRuntime second = new(definition, npc, null!);
        Assert.Same(first.Gate, second.Gate);
        using (first.Gate.Enter())
        {
            Assert.False(OnWorker(() =>
            {
                bool acquired = second.Gate.TryEnter(out var scope);
                scope.Dispose();
                return acquired;
            }));
        }
    }

    [Fact]
    public void ConcurrentNotificationsScheduleOneOwnerAndLoseNoEvents()
    {
        int scheduled = 0;
        ConcurrentDictionary<int, byte> consumed = new();
        DirectorEventInbox<int> inbox = new(value => Assert.True(consumed.TryAdd(value, 0)), () => Interlocked.Increment(ref scheduled));
        Parallel.For(0, 10000, inbox.Enqueue);
        Assert.Equal(1, scheduled);
        inbox.Drain();
        Assert.Equal(10000, consumed.Count);
        inbox.Enqueue(10000);
        Assert.Equal(2, scheduled);
        inbox.Drain();
        Assert.Equal(10001, consumed.Count);
    }

    [Fact]
    public void EventsGeneratedDuringDrainWaitForNextBatch()
    {
        int scheduled = 0, consumed = 0;
        DirectorEventInbox<int> inbox = null!;
        inbox = new(value => { consumed++; if (value == 1) inbox.Enqueue(2); }, () => scheduled++);
        inbox.Enqueue(1);
        inbox.Drain();
        Assert.Equal(1, consumed);
        Assert.Equal(2, scheduled);
        inbox.Drain();
        Assert.Equal(2, consumed);
    }

    [Fact]
    public void PacketFlushPreservesTheScheduledOwnerClaim()
    {
        int scheduled = 0, consumed = 0;
        DirectorEventInbox<int> inbox = new(_ => consumed++, () => scheduled++);
        inbox.Enqueue(1);
        inbox.Flush();
        inbox.Enqueue(2);
        Assert.Equal(1, scheduled);
        inbox.Drain();
        Assert.Equal(2, consumed);
        inbox.Enqueue(3);
        Assert.Equal(2, scheduled);
    }

    [Fact]
    public void FailedEventDoesNotStrandTheRemainingInbox()
    {
        int scheduled = 0, consumed = 0;
        DirectorEventInbox<int> inbox = new(value =>
        {
            if (value == 1) throw new InvalidOperationException("failed action");
            consumed++;
        }, () => scheduled++);
        inbox.Enqueue(1);
        inbox.Enqueue(2);
        Assert.Throws<InvalidOperationException>(inbox.Drain);
        Assert.Equal(2, scheduled);
        inbox.Drain();
        Assert.Equal(1, consumed);
    }

    [Fact]
    public void InboxRunsOneBatchCompletionAfterAllCapturedEvents()
    {
        List<string> order = new();
        DirectorEventInbox<int> inbox = new(
            value => order.Add($"event:{value}"),
            () => { },
            () => order.Add("persist"));
        inbox.Enqueue(1);
        inbox.Enqueue(2);
        inbox.Drain();
        Assert.Equal(new[] { "event:1", "event:2", "persist" }, order);
    }
}
