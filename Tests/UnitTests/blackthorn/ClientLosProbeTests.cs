using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using DOL.GS;
using DOL.GS.PacketHandler;
using DOL.GS.PacketHandler.Client.v168;

namespace Blackthorn.UnitTests;

[Collection("Server LoS")]
public sealed class ClientLosProbeTests
{
    private static GamePlayer Player() => (GamePlayer)RuntimeHelpers.GetUninitializedObject(typeof(GamePlayer));

    [Fact]
    public void UnsolicitedRepliesHaveNoDiagnosticOrGameplayEffect()
    {
        var player = Player();
        Assert.False(ClientLosProbe.IsActive(player));
        Assert.False(ClientLosProbe.TryHandleResponse(player, 1, 2, true));
        Assert.False(ClientLosProbe.IsActive(player));
    }

    [Fact]
    public void ExplicitSessionSendsOneRequestAndRecordsComparison()
    {
        var player = Player();
        long now = 100;
        int sent = 0;
        using var session = ClientLosProbe.Begin(player, (source, target) =>
        {
            Assert.Equal((ushort)10, source);
            Assert.Equal((ushort)20, target);
            sent++;
        }, () => now);
        Assert.Equal(0, sent);

        long id = session.Request(10, 20, serverVisible: false);
        Assert.Equal(1, sent);
        Assert.Null(session.Poll());
        now += 17;
        Assert.True(ClientLosProbe.TryHandleResponse(player, 10, 20, true));

        var result = Assert.IsType<ClientLosProbe.Result>(session.Poll());
        Assert.Equal(id, result.ProbeId);
        Assert.Equal(ClientLosProbe.ProbeStatus.Completed, result.Status);
        Assert.False(result.ServerHasLineOfSight);
        Assert.True(result.ClientHasLineOfSight);
        Assert.False(result.Matches);
        Assert.Equal(17, result.ElapsedMilliseconds);
        Assert.Same(result, session.Poll());
        Assert.False(ClientLosProbe.TryHandleResponse(player, 10, 20, false));
        Assert.Same(result, session.Poll());
    }

    [Fact]
    public void WrongClientWrongIdsAndConcurrentRequestCannotResolveOutstandingProbe()
    {
        var player = Player();
        using var session = ClientLosProbe.Begin(player, (_, _) => { }, () => 0);
        session.Request(1, 2, true);
        Assert.Throws<InvalidOperationException>(() => session.Request(3, 4, true));
        Assert.False(ClientLosProbe.TryHandleResponse(Player(), 1, 2, true));
        Assert.False(ClientLosProbe.TryHandleResponse(player, 1, 3, true));
        Assert.False(ClientLosProbe.TryHandleResponse(player, 2, 1, true));
        Assert.Null(session.Poll());
        Assert.True(ClientLosProbe.TryHandleResponse(player, 1, 2, false));
        Assert.False(session.Poll()!.ClientHasLineOfSight);
    }

    [Fact]
    public void TimeoutAndFreshIdsPreventLateResponseContamination()
    {
        var player = Player();
        long now = 0;
        using var session = ClientLosProbe.Begin(player, (_, _) => { }, () => now);
        session.Request(1, 2, true, 100);
        now = 100;
        Assert.False(ClientLosProbe.TryHandleResponse(player, 1, 2, true));
        var result = session.Poll()!;
        Assert.Equal(ClientLosProbe.ProbeStatus.TimedOut, result.Status);
        Assert.Null(result.ClientHasLineOfSight);
        Assert.Null(result.Matches);
        Assert.Throws<InvalidOperationException>(() => session.Request(1, 2, true));

        session.Request(3, 4, false);
        Assert.False(ClientLosProbe.TryHandleResponse(player, 1, 2, true));
        Assert.Null(session.Poll());
        Assert.True(ClientLosProbe.TryHandleResponse(player, 3, 4, false));
        Assert.True(session.Poll()!.Matches);
    }

    [Fact]
    public void DisposalCancelsAndPairQuarantineSurvivesNewSession()
    {
        var player = Player();
        var session = ClientLosProbe.Begin(player, (_, _) => { }, () => 0);
        session.Request(1, 2, true);
        Assert.Throws<InvalidOperationException>(() => ClientLosProbe.Begin(player, (_, _) => { }, () => 0));
        session.Dispose();
        session.Dispose();
        Assert.False(ClientLosProbe.IsActive(player));
        Assert.Equal(ClientLosProbe.ProbeStatus.Cancelled, session.Poll()!.Status);
        Assert.False(ClientLosProbe.TryHandleResponse(player, 1, 2, true));
        Assert.Throws<ObjectDisposedException>(() => session.Request(3, 4, true));

        using var next = ClientLosProbe.Begin(player, (_, _) => { }, () => 0);
        Assert.Throws<InvalidOperationException>(() => next.Request(1, 2, false));
        next.Request(3, 4, false);
        Assert.False(ClientLosProbe.TryHandleResponse(player, 1, 2, true));
        Assert.Null(next.Poll());
    }

    [Fact]
    public void FailedSendDoesNotLeaveOutstandingRequest()
    {
        var player = Player();
        using var session = ClientLosProbe.Begin(player, (_, _) => throw new InvalidOperationException("send failed"), () => 0);
        Assert.Throws<InvalidOperationException>(() => session.Request(1, 2, true));
        Assert.Equal(ClientLosProbe.ProbeStatus.Cancelled, session.Poll()!.Status);
        Assert.False(ClientLosProbe.TryHandleResponse(player, 1, 2, true));
    }

    [Fact]
    public void PacketHandlerRoutesOnlyExplicitDiagnosticSessionAndIgnoresTruncatedPayload()
    {
        var player = Player();
        var client = (GameClient)RuntimeHelpers.GetUninitializedObject(typeof(GameClient));
        typeof(GameClient).GetField("<Player>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(client, player);
        using var session = ClientLosProbe.Begin(player, (_, _) => { }, () => 0);
        session.Request(1, 2, false);
        var handler = new HandlerProbe();
        using var truncated = new GSPacketIn();
        truncated.Write([0, 1, 0, 2]);
        truncated.Position = 0;
        handler.Receive(client, truncated);
        Assert.Null(session.Poll());

        using var packet = new GSPacketIn();
        packet.Write([0, 1, 0, 2, 1, 0, 0, 0]);
        packet.Position = 0;
        handler.Receive(client, packet);
        Assert.True(session.Poll()!.ClientHasLineOfSight);
        Assert.False(session.Poll()!.ServerHasLineOfSight);
    }

    private sealed class HandlerProbe : CheckLosResponseHandler
    {
        public void Receive(GameClient client, GSPacketIn packet) => HandlePacketInternal(client, packet);
    }
}
