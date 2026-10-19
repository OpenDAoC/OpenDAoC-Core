using System;
using System.Collections.Generic;
using System.Reflection;
using DOL.Database;
using DOL.GS;
using DOL.GS.Services;

namespace Blackthorn.TimeTrials.Tests;

public sealed class TimeTrialGroupFeatureTests
{
    private static readonly MethodInfo LeaveAuthority = typeof(TimeTrialService).GetMethod(
        "HasLeaveAuthority", BindingFlags.Instance | BindingFlags.NonPublic)!;

    [Fact]
    public void LeaveAuthorityAcceptsOriginalSoloLeaderAndRejectsAnotherRosterMember()
    {
        GamePlayer leader = GamePlayer.CreateTestableGamePlayer();
        leader.InternalID = "leader-" + Guid.NewGuid().ToString("N");
        leader.Name = "Leader";
        GamePlayer member = GamePlayer.CreateTestableGamePlayer();
        member.InternalID = "member-" + Guid.NewGuid().ToString("N");
        member.Name = "Member";
        TimeTrialRunState run = CreateRun(leader, member);

        Assert.True((bool)LeaveAuthority.Invoke(TimeTrialService.Instance, new object[] { leader, run })!);
        Assert.False((bool)LeaveAuthority.Invoke(TimeTrialService.Instance, new object[] { member, run })!);
    }

    [Fact]
    public void LeaveAuthorityRequiresCurrentGroupLeaderForGroupedRun()
    {
        GamePlayer leader = CreateConnectedPlayer("Leader", "group-leader");
        GamePlayer member = CreateConnectedPlayer("Member", "group-member");
        var group = new Group(leader);
        leader.Group = group;
        member.Group = group;
        TimeTrialRunState run = CreateRun(leader, member);

        Assert.True((bool)LeaveAuthority.Invoke(TimeTrialService.Instance, new object[] { leader, run })!);
        Assert.False((bool)LeaveAuthority.Invoke(TimeTrialService.Instance, new object[] { member, run })!);
    }

    [Fact]
    public void CompletedRunRemainsCompletedWhenLeaderLeaveIsProcessed()
    {
        GamePlayer leader = CreateConnectedPlayer("Leader", "leader");
        TimeTrialRunState run = CreateRun(leader);
        run.Instance = new TimeTrialInstance(65001, new RegionData { Mobs = Array.Empty<DbMob>() }) { Run = run };
        run.Status = "Completed";
        run.DbRun.Status = "Completed";
        RegisterActiveRun(leader, run);

        InvokeLeaderLeave(leader, run.RunId);
        Assert.Equal("Completed", run.Status);
        Assert.Equal("Completed", run.DbRun.Status);
        Assert.True(run.ExitRequested);
    }

    [Fact]
    public void StaleLeaveConfirmationDoesNotChangeCurrentRun()
    {
        GamePlayer leader = CreateConnectedPlayer("Leader", "leader");
        TimeTrialRunState run = CreateRun(leader);
        run.Instance = new TimeTrialInstance(65002, new RegionData { Mobs = Array.Empty<DbMob>() }) { Run = run };
        RegisterActiveRun(leader, run);

        InvokeLeaderLeave(leader, "stale-run-id");
        Assert.Equal("Running", run.Status);
        Assert.False(run.ExitRequested);
    }

    [Fact]
    public void ActualEntryExitCallbacksDeduplicateRepeatedCallbacksButLogReentry()
    {
        GamePlayer player = GamePlayer.CreateTestableGamePlayer();
        player.InternalID = "runner-" + Guid.NewGuid().ToString("N");
        player.Name = "Runner";
        TimeTrialRunState run = CreateRun(player);
        TimeTrialInstance instance = new(65000, new RegionData { Mobs = Array.Empty<DbMob>() }) { Run = run };
        int before = PendingAuditCount();

        TimeTrialService.Instance.OnPlayerEnteredInstance(instance, player);
        TimeTrialService.Instance.OnPlayerEnteredInstance(instance, player);
        TimeTrialService.Instance.OnPlayerLeftInstance(instance, player);
        TimeTrialService.Instance.OnPlayerLeftInstance(instance, player);
        TimeTrialService.Instance.OnPlayerEnteredInstance(instance, player);
        TimeTrialService.Instance.OnPlayerLeftInstance(instance, player);

        Assert.Equal(before + 4, PendingAuditCount());
        Assert.Empty(run.EnteredAuditPlayerIds);
    }

    [Fact]
    public void PruneDisconnectedEntrantsRemovesPendingPlayerWithoutClient()
    {
        GamePlayer player = GamePlayer.CreateTestableGamePlayer();
        player.InternalID = "pending-" + Guid.NewGuid().ToString("N");
        TimeTrialRunState run = CreateRun(player);
        run.PendingEntryPlayerIds.Add(player.ObjectId);

        MethodInfo prune = typeof(TimeTrialService).GetMethod("PruneDisconnectedEntrants", BindingFlags.Static | BindingFlags.NonPublic)!;
        prune.Invoke(null, new object[] { run });

        Assert.DoesNotContain(player.ObjectId, run.PendingEntryPlayerIds);
    }

    private static TimeTrialRunState CreateRun(GamePlayer leader, params GamePlayer[] participants)
    {
        var all = new List<GamePlayer> { leader };
        all.AddRange(participants);
        var run = new TimeTrialRunState
        {
            RunId = "run-" + Guid.NewGuid().ToString("N"),
            Status = "Running",
            Definition = new TimeTrialDefinition { DefinitionId = "test_trial" },
            DbRun = new DbTimeTrialRun
            {
                RunId = "run-test",
                LeaderCharacterId = leader.ObjectId,
                LeaderName = leader.Name,
                Status = "Running",
                WeekKey = "2026-W37"
            },
            Participants = all
        };

        foreach (GamePlayer participant in all)
        {
            run.ReturnLocations[participant.ObjectId] = new GameLocation("return", 1, 1, 1, 1, 0);
            run.DbParticipants.Add(new DbTimeTrialRunParticipant
            {
                RunId = run.RunId,
                CharacterId = participant.ObjectId,
                CharacterName = participant.Name
            });
        }

        return run;
    }

    private static GamePlayer CreateConnectedPlayer(string name, string idPrefix)
    {
        GamePlayer player = GamePlayer.CreateTestableGamePlayer();
        player.InternalID = idPrefix + "-" + Guid.NewGuid().ToString("N");
        player.Name = name;
        var client = new GameClient(null!);
        client.Out = new DummyPacketLib();
        FieldInfo clientField = typeof(GamePlayer).GetField("m_client", BindingFlags.Instance | BindingFlags.NonPublic)!;
        clientField.SetValue(player, client);
        return player;
    }

    private static void RegisterActiveRun(GamePlayer player, TimeTrialRunState run)
    {
        FieldInfo field = typeof(TimeTrialService).GetField("_activeRunsByPlayerId", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var activeRuns = (Dictionary<string, TimeTrialRunState>)field.GetValue(TimeTrialService.Instance)!;
        activeRuns[player.ObjectId] = run;
    }

    private static void InvokeLeaderLeave(GamePlayer player, string runId)
    {
        MethodInfo method = typeof(TimeTrialService).GetMethod("ProcessLeaderLeave", BindingFlags.Instance | BindingFlags.NonPublic)!;
        method.Invoke(TimeTrialService.Instance, new object[] { player, runId });
    }

    private static int PendingAuditCount()
    {
        // The audit queue became a buffered file writer (#879); count events passed to Record instead,
        // with a real writer in a temp folder so Record never takes its "writer unavailable" path.
        EnsureAuditWriter();
        FieldInfo field = typeof(AuditLogService).GetField("_recordedEvents", BindingFlags.Static | BindingFlags.NonPublic)!;
        return (int)(long)field.GetValue(null)!;
    }

    private static void EnsureAuditWriter()
    {
        FieldInfo writerField = typeof(AuditLogService).GetField("_writer", BindingFlags.Static | BindingFlags.NonPublic)!;
        if (writerField.GetValue(null) != null)
            return;
        string directory = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "time-trial-audit-tests", Guid.NewGuid().ToString("N"));
        object writer = Activator.CreateInstance(writerField.FieldType, BindingFlags.Instance | BindingFlags.NonPublic, null,
            new object[] { directory, (Action<Exception>)(_ => { }), 256 * 1024, 1000, 64L * 1024 * 1024, 64L * 1024 * 1024, null, null }, null)!;
        writerField.SetValue(null, writer);
    }
}
