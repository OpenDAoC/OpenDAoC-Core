using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DOL.GS;
using DOL.GS.Tests.Integration;

namespace Blackthorn.Bots.Tests;

public sealed partial class AutonomousBotWorldTests
{
    sealed class MembershipFixture : IDisposable
    {
        readonly List<ContenderBounty> _bounties = ContenderHuntState.SnapshotBounties();
        readonly List<GamePlayer> _queue = ContenderHuntState.SnapshotQueue();
        public readonly GamePlayer[] Players = new GamePlayer[6];

        public MembershipFixture()
        {
            Region region = EnsureWorld();
            ContenderHuntState.ClearBounties();
            ContenderHuntState.ClearQueue();
            for (int i = 0; i < Players.Length; i++)
                Players[i] = TestWorld.CreatePlayer(region, 40000 + i * 100, 40000);
        }

        public void Dispose()
        {
            // An async test may resume on another xUnit worker. Initialize its
            // thread-local simulation pools before RemovePlayer ticks the world.
            EnsureWorld();
            ContenderHuntState.ClearBounties();
            foreach (var bounty in _bounties) ContenderHuntState.AddBounty(bounty);
            ContenderHuntState.ClearQueue();
            foreach (var player in _queue) ContenderHuntState.EnqueuePlayer(player);
            foreach (var player in Players) TestWorld.RemovePlayer(player);
        }

        public void CheckReference()
        {
            var bounties = ContenderHuntState.SnapshotBounties();
            foreach (GamePlayer player in Players.Append(null))
            {
                Assert.Equal(bounties.Any(b => b.Contains(player)) || bounties.Any(b => b.PreyUnit != null && b.PreyUnit.Contains(player)), ContenderHuntState.PlayerIsActive(player));
                Assert.Equal(bounties.Any(b => b.Contains(player)), ContenderHuntState.IsActiveHunter(player));
                Assert.Same(bounties.FirstOrDefault(b => b.Contains(player)), ContenderHuntState.GetBountyForContender(player));
            }
        }
    }

    [Fact]
    public void ContenderMembershipDistinguishesQueuedAndUnregisteredPlayers()
    {
        using var f = new MembershipFixture();
        ContenderHuntState.EnqueuePlayer(f.Players[0]);
        Assert.True(ContenderHuntState.IsPlayerQueued(f.Players[0]));
        f.CheckReference();
        foreach (var player in f.Players.Append(null))
        {
            Assert.False(ContenderHuntState.PlayerIsActive(player));
            Assert.False(ContenderHuntState.IsActiveHunter(player));
            Assert.Null(ContenderHuntState.GetBountyForContender(player));
        }
    }

    [Fact]
    public void ContenderMembershipIncludesImmediatePreyAndReturnsFirstHunterUnit()
    {
        using var f = new MembershipFixture(); var p = f.Players;
        var deeperPrey = new ContenderBounty(p[4], null);
        var prey = new ContenderBounty(new[] { p[2], p[3] }, p[2], deeperPrey);
        var hunter = new ContenderBounty(new[] { p[0], p[1] }, p[0], prey) { IsPaused = true, IsAbandoning = true };
        var duplicate = new ContenderBounty(p[1], prey);
        ContenderHuntState.AddBounty(hunter); ContenderHuntState.AddBounty(duplicate);
        f.CheckReference();
        Assert.Same(hunter, ContenderHuntState.GetBountyForContender(p[1]));
        Assert.True(ContenderHuntState.IsActiveHunter(p[0]));
        Assert.True(ContenderHuntState.PlayerIsActive(p[3]));
        Assert.False(ContenderHuntState.IsActiveHunter(p[3]));
        Assert.Null(ContenderHuntState.GetBountyForContender(p[3]));
        Assert.False(ContenderHuntState.PlayerIsActive(p[4]));
        ContenderHuntState.RemoveBounty(hunter);
        Assert.Same(duplicate, ContenderHuntState.GetBountyForContender(p[1]));
        f.CheckReference();
    }

    [Fact]
    public void ContenderMembershipImmediatelyTracksMemberAndPreyChanges()
    {
        using var f = new MembershipFixture(); var p = f.Players;
        var hunter = new ContenderBounty(p[0], null);
        var prey = new ContenderBounty(p[2], null);
        ContenderHuntState.AddBounty(hunter);
        f.CheckReference();
        var originalMembers = hunter.Members;
        ContenderHuntState.AddUnitMember(hunter, p[1]);
        Assert.DoesNotContain(p[1], originalMembers);
        Assert.True(ContenderHuntState.IsActiveHunter(p[1]));
        f.CheckReference();
        Assert.True(ContenderHuntState.RemoveUnitMember(hunter, p[1]));
        Assert.False(ContenderHuntState.PlayerIsActive(p[1]));
        Assert.False(ContenderHuntState.RemoveUnitMember(hunter, p[1]));
        hunter.AssignPrey(prey);
        Assert.True(ContenderHuntState.PlayerIsActive(p[2]));
        ContenderHuntState.AddUnitMember(prey, p[3]);
        Assert.True(ContenderHuntState.PlayerIsActive(p[3]));
        Assert.False(ContenderHuntState.IsActiveHunter(p[3]));
        f.CheckReference();
        hunter.AssignPrey(null);
        Assert.False(ContenderHuntState.PlayerIsActive(p[2]));
        ContenderHuntState.RemoveBounty(hunter);
        f.CheckReference();
    }

    [Fact]
    public void ContenderMembershipMatchesReferenceAcrossOrderedOverlappingUnits()
    {
        using var f = new MembershipFixture(); var random = new Random(1984);
        var units = new List<ContenderBounty>();
        for (int i = 0; i < 80; i++)
        {
            var members = new List<GamePlayer>();
            for (int j = 0; j < random.Next(1, 7); j++) members.Add(f.Players[random.Next(f.Players.Length)]);
            var prey = units.Count > 0 && i % 3 != 0 ? units[random.Next(units.Count)] : null;
            var unit = new ContenderBounty(members, members[0], prey);
            units.Add(unit); ContenderHuntState.AddBounty(unit);
            f.CheckReference();
        }
        foreach (var unit in units.OrderBy(_ => random.Next()))
        {
            ContenderHuntState.RemoveBounty(unit);
            f.CheckReference();
        }
    }

    [Fact]
    public async Task ContenderMembershipAllowsConcurrentBountyPublicationAndReads()
    {
        using var f = new MembershipFixture(); var p = f.Players;
        var unit = new ContenderBounty(p[0], new ContenderBounty(p[1], null));
        using var start = new ManualResetEventSlim();
        var writer = Task.Run(() =>
        {
            start.Wait();
            for (int i = 0; i < 2000; i++)
            {
                ContenderHuntState.AddBounty(unit);
                ContenderHuntState.RemoveBounty(unit);
            }
        });
        var readers = Enumerable.Range(0, 3).Select(_ => Task.Run(() =>
        {
            start.Wait();
            for (int i = 0; i < 5000; i++)
            {
                ContenderHuntState.PlayerIsActive(p[1]);
                ContenderHuntState.IsActiveHunter(p[0]);
                var found = ContenderHuntState.GetBountyForContender(p[0]);
                Assert.True(found == null || ReferenceEquals(found, unit));
            }
        })).ToArray();
        start.Set();
        await Task.WhenAll(readers.Append(writer));
        f.CheckReference();
        Assert.False(ContenderHuntState.PlayerIsActive(p[0]));
    }
}
