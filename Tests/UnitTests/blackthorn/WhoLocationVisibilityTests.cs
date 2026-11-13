using DOL.Database;
using DOL.GS;
using DOL.GS.Commands;

namespace Blackthorn.UnitTests;

public sealed class WhoLocationVisibilityTests
{
    [Theory]
    [InlineData(0, true)]
    [InlineData(1799999, true)]
    [InlineData(1800000, true)]
    [InlineData(1800001, false)]
    public void RvrLocationsUnlockAfterObserversCurrentSessionExceedsThirtyMinutes(long elapsed, bool hidden)
    {
        GamePlayer observer = CreatePlayer();
        observer.EnteredGame = true;
        GamePlayer target = CreatePlayer(inRvr: true);

        Assert.Equal(hidden, WhoCommandHandler.ShouldHideLocation(target, observer.Client, observer.EnteredGameTime + elapsed));
        // The exemption is specific to /who; other location consumers keep their privacy rules.
        Assert.True(target.HidesLocationFrom(observer));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExplicitLocationAnonymityStillAppliesAfterWarmup(bool inRvr)
    {
        GamePlayer observer = CreatePlayer();
        observer.EnteredGame = true;
        GamePlayer target = CreatePlayer(inRvr);
        target.AnonymousMode = eAnonymousMode.Location;

        Assert.True(WhoCommandHandler.ShouldHideLocation(target, observer.Client, observer.EnteredGameTime + 3600000));
    }

    [Theory]
    [InlineData(1799999, false)]
    [InlineData(1800000, false)]
    [InlineData(1800001, true)]
    public void OnlineAndSearchCountsUnlockAtTheSameBoundaryAsLocations(long elapsed, bool unlocked)
    {
        GamePlayer observer = CreatePlayer();
        observer.EnteredGame = true;
        var command = new RecordingWhoCommand();
        long now = observer.EnteredGameTime + elapsed;

        command.DisplayOnlineCount(observer.Client, 42, now);
        command.DisplayResultCount(observer.Client, 42, 20, now);

        if (unlocked)
        {
            Assert.Equal(new[] { "42 players currently online.", "42 players matched your search. Showing the first 20." }, command.Messages);
        }
        else
        {
            Assert.Equal(new[] { "Too many results." }, command.Messages);
        }
    }

    [Theory]
    [InlineData(0, "No Matches.")]
    [InlineData(1, "1 player matched your search.")]
    [InlineData(20, "20 players matched your search.")]
    public void SearchSummariesHandleEmptyAndUntruncatedResults(int count, string expected)
    {
        GamePlayer observer = CreatePlayer();
        observer.EnteredGame = true;
        var command = new RecordingWhoCommand();

        command.DisplayResultCount(observer.Client, count, count, observer.EnteredGameTime + 1800001);

        Assert.Equal(new[] { expected }, command.Messages);
    }

    [Fact]
    public void StaffCanSeeCountsWithoutWaiting()
    {
        GamePlayer observer = CreatePlayer();
        observer.Client.Account.PrivLevel = (uint)ePrivLevel.GM;
        var command = new RecordingWhoCommand();

        command.DisplayOnlineCount(observer.Client, 1, 0);

        Assert.Equal(new[] { "1 player currently online." }, command.Messages);
    }

    [Fact]
    public void FullAnonymityStillHidesThePlayerAfterWarmup()
    {
        GamePlayer observer = CreatePlayer();
        observer.EnteredGame = true;
        GamePlayer target = CreatePlayer(inRvr: true);
        target.AnonymousMode = eAnonymousMode.Full;

        Assert.True(target.IsAnonymousTo(observer));
    }

    [Fact]
    public void PriorPlayedTimeDoesNotUnlockANewSession()
    {
        GamePlayer observer = CreatePlayer();
        observer.DBCharacter.PlayedTime = 86400;
        GamePlayer target = CreatePlayer(inRvr: true);

        Assert.True(WhoCommandHandler.ShouldHideLocation(target, observer.Client, 3600000));
        observer.EnteredGame = true;
        Assert.True(WhoCommandHandler.ShouldHideLocation(target, observer.Client, observer.EnteredGameTime));
    }

    [Fact]
    public void RepeatedWorldEntryDoesNotRestartWarmup()
    {
        GamePlayer observer = CreatePlayer();
        observer.EnteredGame = true;
        long sessionStart = observer.EnteredGameTime;
        observer.EnteredGame = true;

        Assert.Equal(sessionStart, observer.EnteredGameTime);
        Assert.False(WhoCommandHandler.ShouldHideLocation(CreatePlayer(inRvr: true), observer.Client, sessionStart + 1800001));
    }

    [Fact]
    public void StaffSelfAndPveLocationsRemainVisibleBeforeWarmup()
    {
        GamePlayer observer = CreatePlayer(inRvr: true);
        Assert.False(WhoCommandHandler.ShouldHideLocation(observer, observer.Client, 0));
        Assert.False(WhoCommandHandler.ShouldHideLocation(CreatePlayer(), observer.Client, 0));

        observer.Client.Account.PrivLevel = (uint)ePrivLevel.GM;
        Assert.False(WhoCommandHandler.ShouldHideLocation(CreatePlayer(inRvr: true), observer.Client, 0));
    }

    private sealed class RecordingWhoCommand : WhoCommandHandler
    {
        public List<string> Messages { get; } = [];
        public override void DisplayMessage(GameClient client, string message) => Messages.Add(message);
    }

    private static GamePlayer CreatePlayer(bool inRvr = false)
    {
        var client = new GameClient(null)
        {
            Account = new DbAccount { Name = "who-test", PrivLevel = (uint)ePrivLevel.Player, Language = "EN", Characters = [] },
            Out = new DummyPacketLib()
        };
        var player = new GamePlayer(client, new DbCoreCharacter { Name = "WhoTest", Level = 50 });
        client.Player = player;
        var region = new Region(new RegionData { Id = 1, Name = "Who test", Description = "Who test", Mobs = [] });
        ushort zoneId = inRvr ? (ushort)15 : (ushort)1;
        region.Zones.Add(new Zone(region, zoneId, "Who test", 0, 0, 65536, 65536,
            zoneId, false, 0, false, 0, 0, 0, 0, 0, true));
        player.CurrentRegion = region;
        return player;
    }
}
