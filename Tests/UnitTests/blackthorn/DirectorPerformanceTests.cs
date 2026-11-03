using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using Blackthorn.GS.NpcDirector;
using Blackthorn.GS.QuestDirector;
using DOL.Database;
using DOL.GS;
using DOL.GS.Movement;
using DOL.GS.Scripts;

namespace Blackthorn.UnitTests;

[CollectionDefinition("Director performance", DisableParallelization = true)]
public sealed class DirectorPerformanceCollection { }

[Collection("Director performance")]
public sealed class DirectorPerformanceTests
{
    private static QuestDirectorDefinition Quest(string objectives = "<kill mobId=\"wolf\" count=\"2\" /><interact-npc npcId=\"giver\" />") =>
        QuestDirectorXmlLoader.Parse($"""
            <quest id="performance" version="1" name="Performance" startNpcId="giver">
              <summary>Test</summary><story>Test</story>
              <steps><step id="first"><description>First</description><objectives>{objectives}</objectives></step>
              <step id="second"><description>Second</description><objectives><kill mobId="bear" /></objectives></step></steps>
            </quest>
            """);

    [Fact]
    public void CompletedObjectiveRemainsHandledWithoutStateChangeOrRepeatedCompletion()
    {
        QuestDirectorRuntimeState runtime = new(Quest());
        Assert.True(runtime.ApplyObjectiveSignal(new("kill", "wolf")).Changed);
        Assert.True(runtime.ApplyObjectiveSignal(new("kill", "wolf")).ObjectiveCompleted);
        QuestDirectorProgressResult duplicate = runtime.ApplyObjectiveSignal(new("kill", "wolf"));
        Assert.True(duplicate.Matched);
        Assert.False(duplicate.Changed);
        Assert.False(duplicate.ObjectiveCompleted);
        Assert.Equal(2, duplicate.Progress);
        Assert.True(runtime.ApplyObjectiveSignal(new("interact-npc", "giver")).StepCompleted);
        Assert.Equal("second", runtime.CurrentStepId);
    }

    [Fact]
    public void IndexesPreserveFirstMatchingObjectiveAndCaseInsensitiveDispatch()
    {
        QuestDirectorRuntimeState runtime = new(Quest("<kill mobId=\"wolf\" /><kill mobId=\"wolf\" count=\"2\" />"));
        Assert.True(runtime.ApplyObjectiveSignal(new("KILL", "WOLF")).Changed);
        Assert.False(runtime.ApplyObjectiveSignal(new("kill", "wolf")).Changed);
        Assert.Equal(1, runtime.ObjectiveProgress["first:0"]);
        Assert.False(runtime.ObjectiveProgress.ContainsKey("first:1"));
    }

    [Fact]
    public void UnmatchedSignalHasNoPerQuestAllocationsAfterWarmup()
    {
        QuestDirectorRuntimeState runtime = new(Quest());
        QuestDirectorObjectiveSignal signal = new("enter-area", AreaId: "unrelated");
        for (int i = 0; i < 1000; i++) runtime.ApplyObjectiveSignal(signal);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10000; i++) runtime.ApplyObjectiveSignal(signal);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0, allocated);
        Assert.False(runtime.ApplyObjectiveSignal(signal).Changed);
    }

    [Fact]
    public void RebindUsesNewIndexesAndPreservesProgress()
    {
        QuestDirectorDefinition original = Quest();
        QuestDirectorRuntimeState runtime = new(original);
        runtime.ApplyObjectiveSignal(new("kill", "wolf"));
        QuestDirectorDefinition replacement = original with
        {
            Version = 2,
            Steps = new[] { original.Steps[1], original.Steps[0] }
        };
        Assert.True(runtime.TryRebind(replacement, out _));
        Assert.Equal(1, runtime.CurrentStepIndex);
        Assert.Same(replacement.Steps[1], runtime.CurrentStep);
        Assert.Equal(1, runtime.ObjectiveProgress["first:0"]);
        Assert.True(runtime.TrySetCurrentStep("SECOND"));
        Assert.Equal(0, runtime.CurrentStepIndex);
        Assert.False(runtime.TrySetCurrentStep("missing"));
        Assert.Equal("second", runtime.CurrentStepId);
    }

    [Fact]
    public void ProgressCannotOverflowBeforeClamping()
    {
        QuestDirectorRuntimeState runtime = new(Quest("<kill mobId=\"wolf\" count=\"2147483647\" /><interact-npc npcId=\"giver\" />"));
        runtime.ApplyObjectiveSignal(new("kill", "wolf", Amount: int.MaxValue - 1));
        Assert.Equal(int.MaxValue, runtime.ApplyObjectiveSignal(new("kill", "wolf", Amount: int.MaxValue)).Progress);
    }

    [Fact]
    public void ForcedProgressCompletesCurrentStepThroughNormalTransitionPath()
    {
        QuestDirectorRuntimeState runtime = new(Quest("<kill mobId=\"wolf\" count=\"2\" /><kill mobId=\"boar\" />"));

        QuestDirectorProgressResult result = runtime.ForceCompleteCurrentStep();

        Assert.True(result.StepCompleted);
        Assert.Equal("first", result.PreviousStepId);
        Assert.Equal("second", result.CurrentStepId);
        Assert.Equal("second", runtime.CurrentStepId);
        Assert.Equal(2, runtime.ObjectiveProgress["first:0"]);
        Assert.Equal(1, runtime.ObjectiveProgress["first:1"]);
    }

    private static NpcDirectorRuntime Npc(params NpcDirectorActionDefinition[] delayed) => new(new()
    {
        Id = "test",
        Events = new NpcDirectorEventDefinition[]
        {
            new() { Type = NpcDirectorEventType.Whisper, Phrase = "begin", Actions = delayed },
            new()
            {
                Type = NpcDirectorEventType.ReceiveItem, ItemId = "probe",
                Conditions = new NpcDirectorConditionDefinition[]
                {
                    new() { Type = NpcDirectorConditionType.StateIs, Name = "phase", Value = "first" }
                }
            }
        }
    }, null!, null!);

    [Fact]
    public void NpcDelayedActionsPreserveReverseDueOrderAndEarliestWakeup()
    {
        using NpcDirectorRuntime runtime = Npc(
            new() { Type = NpcDirectorActionType.SetState, Target = "phase", Value = "first", DelayMs = 10 },
            new() { Type = NpcDirectorActionType.SetState, Target = "phase", Value = "second", DelayMs = 10 },
            new() { Type = NpcDirectorActionType.SetState, Target = "phase", Value = "later", DelayMs = 100 });
        runtime.OnWhisper(null!, "BEGIN");
        long due = runtime.NextScheduledTick;
        runtime.ExecuteScheduled(due - 1);
        Assert.False(runtime.OnReceiveItem(null!, "probe"));
        runtime.ExecuteScheduled(due);
        Assert.True(runtime.OnReceiveItem(null!, "PROBE"));
        Assert.Equal(due + 90, runtime.NextScheduledTick);
        runtime.ExecuteScheduled(due + 90);
        Assert.Equal(long.MaxValue, runtime.NextScheduledTick);
        Assert.False(runtime.OnReceiveItem(null!, "probe"));
    }

    [Fact]
    public void NpcResetAndDisposeCancelPendingActions()
    {
        using NpcDirectorRuntime runtime = Npc(new NpcDirectorActionDefinition { Type = NpcDirectorActionType.SetState, Target = "phase", Value = "first", DelayMs = 10 });
        runtime.OnWhisper(null!, "begin");
        runtime.OnReset();
        Assert.Equal(long.MaxValue, runtime.NextScheduledTick);
        runtime.ExecuteScheduled(long.MaxValue);
        Assert.False(runtime.OnReceiveItem(null!, "probe"));
        runtime.OnWhisper(null!, "begin");
        runtime.Dispose();
        runtime.OnWhisper(null!, "begin");
        Assert.Equal(long.MaxValue, runtime.NextScheduledTick);
    }

    [Fact]
    public void NpcEventIndexPreservesMultipleHandlersAndSkipsOtherKeys()
    {
        NpcDirectorEventDefinition first = new() { Type = NpcDirectorEventType.Whisper, Phrase = "hello" };
        NpcDirectorEventDefinition second = new() { Type = NpcDirectorEventType.Whisper, Phrase = "HELLO" };
        NpcDirectorDefinition definition = new()
        {
            Events = new[] { first, new() { Type = NpcDirectorEventType.Whisper, Phrase = "elsewhere" }, second }
        };
        Assert.Equal(new[] { first, second }, definition.EventIndex.Get(NpcDirectorEventType.Whisper, "Hello"));
        Assert.Empty(definition.EventIndex.Get(NpcDirectorEventType.Interact));
        Assert.Same(definition.EventIndex, definition.EventIndex);
    }

    [Fact]
    public void NpcInteractReportsWhetherAnInteractionEventWasDispatched()
    {
        using NpcDirectorRuntime withoutInteraction = Npc();
        Assert.False(withoutInteraction.OnInteract(null!));

        using NpcDirectorRuntime withInteraction = new(new NpcDirectorDefinition
        {
            Events = new[]
            {
                new NpcDirectorEventDefinition
                {
                    Type = NpcDirectorEventType.Interact,
                    Actions = new[]
                    {
                        new NpcDirectorActionDefinition
                        {
                            Type = NpcDirectorActionType.SetState,
                            Target = "interaction",
                            Value = "seen"
                        }
                    }
                }
            }
        }, null!, null!);

        Assert.True(withInteraction.OnInteract(null!));
    }

    [Fact]
    public void EmptyAndPointOnlyPathCachesStayWarmAndExistenceAllocatesNothing()
    {
        FieldInfo cache = Field(typeof(MovementMgr), "_paths");
        object? oldCache = cache.GetValue(null);
        try
        {
            cache.SetValue(null, new MovementMgr.PathCache(new(), new()
            {
                ["points-only"] = new() { [0] = new(10, 20, 30, 100, 0, "") }
            }));
            Assert.False(MovementMgr.HasUsablePath("missing")); // No database exists in this test.
            Assert.Null(MovementMgr.LoadPath("missing"));
            Assert.True(MovementMgr.HasUsablePath("points-only"));
            for (int i = 0; i < 1000; i++) MovementMgr.HasUsablePath("points-only");
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 10000; i++) MovementMgr.HasUsablePath("points-only");
            Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
            Assert.NotSame(MovementMgr.LoadPath("points-only"), MovementMgr.LoadPath("points-only"));
        }
        finally
        {
            cache.SetValue(null, oldCache);
        }
    }

    [Fact]
    public void WarmPathReadsDoNotWaitForAnAdministrativeCacheWriter()
    {
        FieldInfo cache = Field(typeof(MovementMgr), "_paths");
        object? oldCache = cache.GetValue(null);
        Lock writerGate = (Lock)Field(typeof(MovementMgr), "_lock").GetValue(null)!;
        try
        {
            cache.SetValue(null, new MovementMgr.PathCache(new(), new()
            {
                ["path"] = new() { [0] = new(10, 20, 30, 100, 0, "") }
            }));
            Exception? failure = null;
            Thread reader = new(() =>
            {
                try
                {
                    Assert.True(MovementMgr.HasUsablePath("path"));
                    Assert.NotNull(MovementMgr.LoadPath("path"));
                }
                catch (Exception ex) { failure = ex; }
            }) { IsBackground = true };
            using (writerGate.EnterScope())
            {
                reader.Start();
                Assert.True(reader.Join(TimeSpan.FromSeconds(5)), "Warm gameplay reads waited for cache maintenance.");
            }
            Assert.Null(failure);
        }
        finally { cache.SetValue(null, oldCache); }
    }

    [Fact]
    public void AuthoredItemCachePublishesNewAndReplacementTemplates()
    {
        Type type = typeof(StartDbCache);
        string[] names = { "Items", "ItemsById", "ItemLookupsBuilt", "ObjectTypesByModelAndItemType", "ItemTemplateByModelAndItemType" };
        object?[] old = new object?[names.Length];
        for (int i = 0; i < names.Length; i++) old[i] = Field(type, names[i]).GetValue(null);
        try
        {
            DbItemTemplate original = new() { Id_nb = "existing", Name = "Before" };
            StartDbCache.Items = new() { original };
            Field(type, "ItemLookupsBuilt").SetValue(null, false);
            Assert.Same(original, StartDbCache.GetItemTemplate("EXISTING"));
            DbItemTemplate replacement = new() { Id_nb = "existing", Name = "After" };
            DbItemTemplate added = new() { Id_nb = "authored", Name = "New" };
            StartDbCache.AddOrUpdateItemTemplates(new[] { replacement, added });
            Assert.Same(replacement, StartDbCache.GetItemTemplate("existing"));
            Assert.Same(added, StartDbCache.GetItemTemplate("AUTHORED"));
            Assert.Equal(2, StartDbCache.Items.Count);
            Assert.Null(StartDbCache.GetItemTemplate("missing"));
        }
        finally { for (int i = 0; i < names.Length; i++) Field(type, names[i]).SetValue(null, old[i]); }
    }

    [Fact]
    public void QuestStatusUsesCachedItemNamesForPlayerFacingObjectives()
    {
        Type type = typeof(StartDbCache);
        string[] names = { "Items", "ItemsById", "ItemLookupsBuilt", "ObjectTypesByModelAndItemType", "ItemTemplateByModelAndItemType" };
        object?[] old = new object?[names.Length];
        for (int i = 0; i < names.Length; i++) old[i] = Field(type, names[i]).GetValue(null);
        try
        {
            StartDbCache.Items = new() { new DbItemTemplate { Id_nb = "quest_skin", Name = "Merman or Merrow Skin" } };
            Field(type, "ItemLookupsBuilt").SetValue(null, false);
            const string xml = """
                <quest id="item-status" version="1" name="Item Status" startNpcId="giver" minLevel="1" maxLevel="50">
                  <summary>Summary</summary><story>Story</story>
                  <steps><step id="items"><description>Handle the item.</description><objectives>
                    <collect-item itemId="quest_skin" count="2" />
                    <use-item itemId="quest_skin" />
                    <deliver-item npcId="Slevin" itemId="quest_skin" />
                  </objectives></step></steps>
                </quest>
                """;

            string status = new QuestDirectorRuntimeState(QuestDirectorXmlLoader.Parse(xml)).GetPlayerStatusText();

            Assert.Contains("Collect Merman or Merrow Skin (0/2).", status);
            Assert.Contains("Use Merman or Merrow Skin.", status);
            Assert.Contains("Deliver Merman or Merrow Skin to Slevin.", status);
            Assert.DoesNotContain("quest_skin", status);
        }
        finally { for (int i = 0; i < names.Length; i++) Field(type, names[i]).SetValue(null, old[i]); }
    }

    [Fact]
    public void LeavingCancelsCallbacksAndOldCallbacksCannotRunAfterReconnect()
    {
        GamePlayer player = (GamePlayer)RuntimeHelpers.GetUninitializedObject(typeof(GamePlayer));
        int calls = 0;
        ECSGameTimer timer = QuestDirectorNpcBehaviorService.ScheduleCallback(player, null!, _ => { calls++; return 0; }, 100);
        QuestDirectorNpcBehaviorService.Suspend(player);
        Assert.False(timer.IsAlive);
        QuestDirectorNpcBehaviorService.Resume(player);
        timer.Tick(); // Simulates a timer already captured by the parallel service view.
        Assert.Equal(0, calls);
        ECSGameTimer current = QuestDirectorNpcBehaviorService.ScheduleCallback(player, null!, _ => { calls++; return 0; }, 100);
        current.Tick();
        Assert.Equal(1, calls);
        QuestDirectorNpcBehaviorService.Suspend(player);
    }

    private static FieldInfo Field(Type type, string name) =>
        type.GetField(name, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;

    [Fact]
    public void DelayedBatchIsPersistedOnceBeforeAnyCallbackIsArmed()
    {
        GamePlayer player = (GamePlayer)RuntimeHelpers.GetUninitializedObject(typeof(GamePlayer));
        QuestDirectorRuntimeState runtime = new(Quest());
        QuestDirectorAction[] actions =
        {
            new("message", "", "", "first", 0, 100),
            new("message", "", "", "second", 0, 200)
        };
        int saves = 0, armed = 0;
        QuestDirectorActionExecutor.Execute(player, runtime, actions, false,
            (_, state) => { saves++; Assert.Equal(2, state.CreateSnapshot().ScheduledActions.Count); Assert.Equal(0, armed); },
            (_, _, _) => { Assert.Equal(1, saves); armed++; });
        Assert.Equal(1, saves);
        Assert.Equal(2, armed);
    }

    [Fact]
    public void FailedBatchSaveDoesNotArmWorldCallbacks()
    {
        GamePlayer player = (GamePlayer)RuntimeHelpers.GetUninitializedObject(typeof(GamePlayer));
        QuestDirectorRuntimeState runtime = new(Quest());
        bool armed = false;
        Assert.Throws<InvalidOperationException>(() => QuestDirectorActionExecutor.Execute(player, runtime,
            new[] { new QuestDirectorAction("message", "", "", "delayed", 0, 100) }, false,
            (_, _) => throw new InvalidOperationException("database unavailable"),
            (_, _, _) => armed = true));
        Assert.False(armed);
    }

    [Fact]
    public void FailedPersistenceDoesNotCacheAnUnsavedRowOrCompletionCount()
    {
        Dictionary<string, DbCharacterXQuestDirector> rows = new(StringComparer.OrdinalIgnoreCase);
        QuestDirectorRuntimeSnapshot active = new QuestDirectorRuntimeState(Quest()).CreateSnapshot();
        Assert.Throws<InvalidOperationException>(() => QuestDirectorPersistenceService.SaveSnapshot(rows, active, "character", (_, _) => false));
        Assert.Empty(rows);
        QuestDirectorPersistenceService.SaveSnapshot(rows, active, "character", (_, created) => { Assert.True(created); return true; });
        DbCharacterXQuestDirector saved = rows[active.QuestId];
        QuestDirectorRuntimeSnapshot completed = active with { Status = QuestDirectorRuntimeStatus.Completed };
        Assert.Throws<InvalidOperationException>(() => QuestDirectorPersistenceService.SaveSnapshot(rows, completed, "character", (_, _) => false));
        Assert.Equal((int)QuestDirectorRuntimeStatus.Active, saved.RuntimeStatus);
        Assert.Equal(0, saved.CompletionCount);
        QuestDirectorPersistenceService.SaveSnapshot(rows, completed, "character", (_, created) => { Assert.False(created); return true; });
        QuestDirectorPersistenceService.SaveSnapshot(rows, completed, "character", (_, _) => true);
        Assert.Equal(1, saved.CompletionCount);
    }

    [Fact]
    public void TerminalRuntimeIsRetainedOnlyUntilItsDurableActionsFinish()
    {
        GamePlayer player = (GamePlayer)RuntimeHelpers.GetUninitializedObject(typeof(GamePlayer));
        QuestDirectorRuntimeState runtime = new(Quest());
        runtime.Fail(); // Terminal runtimes have no visible journal entry.
        QuestDirectorScheduledAction action = runtime.ScheduleAction(new("message", "", "", "cleanup", 0, 0), 100);
        QuestDirectorNpcBehaviorService.Attach(player, runtime);
        IReadOnlyList<QuestDirectorRuntimeState> snapshot = QuestDirectorNpcBehaviorService.GetRuntimes(player);
        Assert.Same(snapshot, QuestDirectorNpcBehaviorService.GetRuntimes(player));
        QuestDirectorNpcBehaviorService.Detach(player, runtime);
        Assert.True(QuestDirectorNpcBehaviorService.TryGetRuntime(player, runtime.QuestId, out _));
        Assert.True(runtime.TryTakeScheduledAction(action.Id, out _));
        QuestDirectorNpcBehaviorService.Detach(player, runtime);
        Assert.False(QuestDirectorNpcBehaviorService.TryGetRuntime(player, runtime.QuestId, out _));
        Assert.Empty(QuestDirectorNpcBehaviorService.GetRuntimes(player));
        Assert.Single(snapshot); // A published snapshot never changes underneath its reader.
        QuestDirectorNpcBehaviorService.Suspend(player);
    }

    [Fact]
    public void DeadRegistryEntriesArePrunedWithoutReloadingDefinitions()
    {
        List<WeakReference<QuestDirectorRuntimeState>> live = (List<WeakReference<QuestDirectorRuntimeState>>)Field(typeof(QuestDirectorRegistry), "Live").GetValue(null)!;
        List<WeakReference<QuestDirectorRuntimeState>> original = new(live);
        try
        {
            live.Clear();
            for (int i = 0; i < 100; i++) live.Add(new(null!));
            MethodInfo track = typeof(QuestDirectorRegistry).GetMethod("Track", BindingFlags.Static | BindingFlags.NonPublic)!;
            QuestDirectorRuntimeState retained = new(Quest());
            for (int i = 0; i < 20; i++) track.Invoke(null, new object[] { retained });
            Assert.Equal(20, live.Count);
        }
        finally { live.Clear(); live.AddRange(original); }
    }
}
