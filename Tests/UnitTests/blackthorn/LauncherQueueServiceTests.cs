using System.Collections;
using System.Reflection;
using DOL.GS;
using DOL.GS.ServerProperties;

namespace Blackthorn.UnitTests;

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class LoginQueueCollection
{
    public const string Name = "LoginQueue";
}

/// <summary>
/// Login queue (enable_login_queue) admission rules. Each test gets its own service instance; the
/// queue reads its settings from static server properties, so these tests run serially and restore
/// the properties afterwards. No game clients exist, so the active player count is always 0.
/// </summary>
[Collection(LoginQueueCollection.Name)]
public sealed class LauncherQueueServiceTests : IDisposable
{
    private readonly bool _enabled = Properties.ENABLE_LOGIN_QUEUE;
    private readonly int _maxPlayers = Properties.MAX_PLAYERS;
    private readonly int _concurrent = Properties.LOGIN_QUEUE_CONCURRENT_LOGINS;
    private readonly int _grant = Properties.LOGIN_QUEUE_GRANT_SECONDS;
    private readonly int _stale = Properties.LOGIN_QUEUE_STALE_SECONDS;
    private readonly int _reconnect = Properties.LOGIN_QUEUE_RECONNECT_RESERVATION_SECONDS;
    private readonly LauncherQueueService _queue;

    public LauncherQueueServiceTests()
    {
        Properties.ENABLE_LOGIN_QUEUE = true;
        Properties.MAX_PLAYERS = -1;
        Properties.LOGIN_QUEUE_CONCURRENT_LOGINS = 2;
        Properties.LOGIN_QUEUE_GRANT_SECONDS = 300;
        Properties.LOGIN_QUEUE_STALE_SECONDS = 300;
        Properties.LOGIN_QUEUE_RECONNECT_RESERVATION_SECONDS = 300;

        _queue = (LauncherQueueService)Activator.CreateInstance(typeof(LauncherQueueService), nonPublic: true)!;
        // Stop the 5 s maintenance timer so it cannot change state mid-test.
        ((Timer)Field("_maintenanceTimer").GetValue(_queue)!).Dispose();
    }

    public void Dispose()
    {
        Properties.ENABLE_LOGIN_QUEUE = _enabled;
        Properties.MAX_PLAYERS = _maxPlayers;
        Properties.LOGIN_QUEUE_CONCURRENT_LOGINS = _concurrent;
        Properties.LOGIN_QUEUE_GRANT_SECONDS = _grant;
        Properties.LOGIN_QUEUE_STALE_SECONDS = _stale;
        Properties.LOGIN_QUEUE_RECONNECT_RESERVATION_SECONDS = _reconnect;
    }

    // ---- disabled ----

    [Fact]
    [Trait("Category", "Unit")]
    public void Disabled_NobodyQueues()
    {
        Properties.ENABLE_LOGIN_QUEUE = false;
        Properties.LOGIN_QUEUE_CONCURRENT_LOGINS = 0; // would block everything if the queue were on

        for (int i = 0; i < 5; i++)
        {
            var snap = Enter($"acct{i}");
            Assert.False(snap.QueueEnabled);
            Assert.False(snap.InQueue);
            Assert.True(snap.ReadyToEnter);
            Assert.True(_queue.CanAttemptLogin($"acct{i}", false));
            Assert.True(_queue.TryAuthorizeLogin($"acct{i}", false));
        }
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Disabled_MaxPlayersZeroStillDeniesDirectLogin()
    {
        Properties.ENABLE_LOGIN_QUEUE = false;
        Properties.MAX_PLAYERS = 0;

        Assert.False(_queue.CanAttemptLogin("acct", false));
        Assert.False(_queue.TryAuthorizeLogin("acct", false));
        Assert.True(_queue.TryAuthorizeLogin("gm", bypassQueue: true));
    }

    // ---- throttling ----

    [Fact]
    [Trait("Category", "Unit")]
    public void Enabled_OnlyConcurrentLimitGetsGrants_RestWaitInOrder()
    {
        var a = Enter("a");
        var b = Enter("b");
        var c = Enter("c");
        var d = Enter("d");

        Assert.True(a.ReadyToEnter);
        Assert.True(b.ReadyToEnter);
        Assert.True(c.InQueue);
        Assert.Equal(1, c.Position);
        Assert.True(d.InQueue);
        Assert.Equal(2, d.Position);
        Assert.Equal(2, d.WaitingCount);

        var status = _queue.GetAdminStatus();
        Assert.Equal(2, status.QueuedPlayers);
        Assert.Equal(2, status.ReadyPlayers);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Waiting_PlayerCannotLogIn_GrantedPlayerCan()
    {
        Enter("a");
        Enter("b");
        Enter("c");

        Assert.False(_queue.CanAttemptLogin("c", false));
        Assert.False(_queue.TryAuthorizeLogin("c", false));

        Assert.True(_queue.CanAttemptLogin("a", false));
        Assert.True(_queue.TryAuthorizeLogin("a", false));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void FinishedLogin_FreesSlot_NextInLineIsPromoted()
    {
        Enter("a");
        Enter("b");
        Enter("c");
        Enter("d");

        Login("a");
        Assert.True(Snapshot("c").InQueue); // a is still logging in, holds its slot

        _queue.ReleaseLoginAdmission("a"); // a reached the character screen

        Assert.True(Snapshot("c").ReadyToEnter);
        var d = Snapshot("d");
        Assert.True(d.InQueue);
        Assert.Equal(1, d.Position);
        Assert.True(_queue.TryAuthorizeLogin("c", false));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void FailedLogin_FreesSlot()
    {
        Enter("a");
        Enter("b");
        Enter("c");
        Login("a");

        // LoginRequestHandler's finally block on a failed/denied login
        _queue.ReleaseLoginAdmission("a", preserveReconnectReservation: true);

        Assert.True(Snapshot("c").ReadyToEnter);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Leave_RemovesPlayer_AndPromotesNext()
    {
        Enter("a");
        Enter("b");
        Enter("c");
        Enter("d");
        Enter("e");

        _queue.Leave("d");
        Assert.Equal(2, Snapshot("e").Position);

        _queue.Leave("a");
        Assert.True(Snapshot("c").ReadyToEnter);
        Assert.Equal(1, Snapshot("e").Position);
        Assert.False(_queue.CanAttemptLogin("a", false)); // a gave up its place
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void PromotionIsFirstInFirstOut()
    {
        Properties.LOGIN_QUEUE_CONCURRENT_LOGINS = 1;
        string[] names = Enumerable.Range(0, 20).Select(i => $"p{i:00}").ToArray();
        foreach (string name in names)
            Enter(name);

        var admitted = new List<string>();
        for (int round = 0; round < names.Length; round++)
        {
            string[] ready = names.Where(n => !admitted.Contains(n) && Snapshot(n).ReadyToEnter).ToArray();
            Assert.Single(ready);
            admitted.Add(ready[0]);
            Login(ready[0]);
            _queue.ReleaseLoginAdmission(ready[0]);
        }

        Assert.Equal(names, admitted);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void RepeatedEnter_KeepsPlaceInLine()
    {
        Enter("a");
        Enter("b");
        Enter("c");
        Enter("d");

        for (int i = 0; i < 5; i++)
        {
            Assert.Equal(1, Enter("c").Position);
            Assert.Equal(2, Enter("d").Position);
        }

        Assert.Equal(2, _queue.GetAdminStatus().QueuedPlayers);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void AccountNamesAreCaseInsensitive()
    {
        Enter("Alice");
        Enter("b");
        Enter("c");

        Assert.True(_queue.TryAuthorizeLogin("alice", false));
        Assert.False(_queue.TryAuthorizeLogin("C", false));
    }

    // ---- direct logins (no launcher) ----

    [Fact]
    [Trait("Category", "Unit")]
    public void DirectLogin_AllowedWhenNoQueueAndSpareCapacity()
    {
        Assert.True(_queue.CanAttemptLogin("direct", false));
        Assert.True(_queue.TryAuthorizeLogin("direct", false));
        Assert.Equal(1, _queue.GetAdminStatus().LoggingInPlayers);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void DirectLogin_CannotSkipPeopleWaiting()
    {
        Enter("a");
        Enter("b");
        Enter("c");
        Login("a");
        _queue.ReleaseLoginAdmission("a");
        // c now holds a grant; a direct login must not take it.
        Assert.False(_queue.CanAttemptLogin("direct", false));
        Assert.False(_queue.TryAuthorizeLogin("direct", false));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void DirectLogins_AreThrottledToo()
    {
        Assert.True(_queue.TryAuthorizeLogin("x1", false));
        Assert.True(_queue.TryAuthorizeLogin("x2", false));
        Assert.False(_queue.CanAttemptLogin("x3", false));
        Assert.False(_queue.TryAuthorizeLogin("x3", false));

        _queue.ReleaseLoginAdmission("x1");
        Assert.True(_queue.TryAuthorizeLogin("x3", false));
    }

    // ---- staff bypass ----

    [Fact]
    [Trait("Category", "Unit")]
    public void Staff_BypassEvenWhenFullOrClosed()
    {
        Enter("a");
        Enter("b");
        Enter("c");
        Properties.LOGIN_QUEUE_CONCURRENT_LOGINS = 0;

        var gm = _queue.RequestAdmission("gm", "token-gm", bypassQueue: true);
        Assert.True(gm.BypassQueue);
        Assert.True(gm.ReadyToEnter);
        Assert.True(_queue.CanAttemptLogin("gm", true));
        Assert.True(_queue.TryAuthorizeLogin("gm", true));
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(2, true)]
    [InlineData(3, true)]
    public void BypassIsForPrivLevelAbovePlayer(int privLevel, bool bypass)
    {
        Assert.Equal(bypass, LauncherQueueService.IsQueueBypassPrivilege(privLevel));
        Assert.Equal(bypass, LauncherQueueService.IsQueueBypassPrivilege((uint)privLevel));
    }

    // ---- runtime setting changes ----

    [Fact]
    [Trait("Category", "Unit")]
    public void ConcurrentZero_BlocksEveryone_IncludingExistingGrants()
    {
        Enter("a");
        Enter("b");
        Enter("c");

        Properties.LOGIN_QUEUE_CONCURRENT_LOGINS = 0;

        Assert.False(_queue.CanAttemptLogin("a", false));
        Assert.False(_queue.TryAuthorizeLogin("a", false));
        Assert.True(Enter("a").InQueue);
        Assert.False(_queue.TryAuthorizeLogin("direct", false));
        Assert.Equal(0, _queue.GetAdminStatus().ReadyPlayers);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void RaisingConcurrentLimit_PromotesWaitingPlayers()
    {
        Properties.LOGIN_QUEUE_CONCURRENT_LOGINS = 0;
        foreach (string n in new[] { "a", "b", "c", "d" })
            Assert.True(Enter(n).InQueue);

        Properties.LOGIN_QUEUE_CONCURRENT_LOGINS = 3;
        _queue.GetAdminStatus(); // any queue call promotes; the server also does it every 5 s

        Assert.True(Snapshot("a").ReadyToEnter);
        Assert.True(Snapshot("b").ReadyToEnter);
        Assert.True(Snapshot("c").ReadyToEnter);
        Assert.True(Snapshot("d").InQueue);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void LoweringConcurrentLimit_RequeuesNewestGrantsFirst()
    {
        Properties.LOGIN_QUEUE_CONCURRENT_LOGINS = 4;
        foreach (string n in new[] { "a", "b", "c", "d" })
            Assert.True(Enter(n).ReadyToEnter);

        Properties.LOGIN_QUEUE_CONCURRENT_LOGINS = 2;
        _queue.GetSnapshot("a", "token-a"); // revalidates grants

        Assert.True(Snapshot("a").ReadyToEnter);
        Assert.True(Snapshot("b").ReadyToEnter);
        Assert.True(Snapshot("c").InQueue);
        Assert.True(Snapshot("d").InQueue);
        Assert.False(_queue.TryAuthorizeLogin("d", false));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void MaxPlayers_CapsAdmissionsWhenThrottleOff()
    {
        Properties.LOGIN_QUEUE_CONCURRENT_LOGINS = -1;
        Properties.MAX_PLAYERS = 2;

        Assert.True(Enter("a").ReadyToEnter);
        Assert.True(Enter("b").ReadyToEnter);
        Assert.True(Enter("c").InQueue);

        Login("a");
        Login("b");
        Assert.True(Snapshot("c").InQueue);
        Assert.Equal(2, _queue.GetAdminStatus().LoggingInPlayers);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void TurningQueueOff_LetsEveryoneIn()
    {
        Enter("a");
        Enter("b");
        Enter("c");
        Assert.False(_queue.TryAuthorizeLogin("c", false));

        Properties.ENABLE_LOGIN_QUEUE = false;

        Assert.True(_queue.CanAttemptLogin("c", false));
        Assert.True(_queue.TryAuthorizeLogin("c", false));
        Assert.True(_queue.TryAuthorizeLogin("someone", false));
    }

    // ---- timeouts ----

    [Fact]
    [Trait("Category", "Unit")]
    public void UnusedGrant_ExpiresAndGoesToNextPlayer()
    {
        Enter("a");
        Enter("b");
        Enter("c");

        SetEntry("a", "GrantExpiresAtUtc", (DateTime?)DateTime.UtcNow.AddSeconds(-1));

        Assert.False(_queue.TryAuthorizeLogin("a", false));
        Assert.True(Snapshot("c").ReadyToEnter);
        var a = Snapshot("a");
        Assert.True(a.InQueue);
        Assert.Equal(1, a.Position); // back of the line
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void StaleWaitingEntry_IsDropped()
    {
        Enter("a");
        Enter("b");
        Enter("c");
        Enter("d");

        SetEntry("c", "LastTouchedUtc", DateTime.UtcNow.AddMinutes(-10));

        var status = _queue.GetAdminStatus();
        Assert.Equal(1, status.QueuedPlayers);
        Assert.Equal(1, Snapshot("d").Position);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void AbandonedLoginAdmission_ExpiresAfterGrantSeconds()
    {
        Assert.True(_queue.TryAuthorizeLogin("x1", false));
        Assert.True(_queue.TryAuthorizeLogin("x2", false));
        Assert.False(_queue.TryAuthorizeLogin("x3", false));

        // The client never reached the character screen and never disconnected cleanly.
        var expirations = (IDictionary)Field("_loginAdmissionExpirations").GetValue(_queue)!;
        expirations["x1"] = DateTime.UtcNow.AddSeconds(-1);

        Assert.True(_queue.TryAuthorizeLogin("x3", false));
    }

    // ---- stress ----

    [Fact]
    [Trait("Category", "Unit")]
    public void ManyThreads_NeverExceedConcurrentLimit_AndEveryoneGetsIn()
    {
        const int players = 200;
        const int limit = 5;
        Properties.LOGIN_QUEUE_CONCURRENT_LOGINS = limit;

        int inLogin = 0;
        int peak = 0;
        int admitted = 0;
        int violations = 0;

        Parallel.For(0, players, new ParallelOptions { MaxDegreeOfParallelism = 32 }, i =>
        {
            string name = $"load{i:000}";
            string token = $"token-{name}";
            var deadline = DateTime.UtcNow.AddSeconds(30);

            _queue.RequestAdmission(name, token, false);
            while (DateTime.UtcNow < deadline)
            {
                var snap = _queue.GetSnapshot(name, token);
                if (snap.ReadyToEnter && _queue.CanAttemptLogin(name, false) && _queue.TryAuthorizeLogin(name, false))
                {
                    int now = Interlocked.Increment(ref inLogin);
                    if (now > limit)
                        Interlocked.Increment(ref violations);
                    InterlockedMax(ref peak, now);
                    var status = _queue.GetAdminStatus();
                    if (status.LoggingInPlayers + status.ReadyPlayers > limit)
                        Interlocked.Increment(ref violations);
                    Thread.Sleep(Random.Shared.Next(1, 5));
                    Interlocked.Decrement(ref inLogin);
                    _queue.ReleaseLoginAdmission(name);
                    Interlocked.Increment(ref admitted);
                    return;
                }

                Thread.Sleep(1);
            }
        });

        Assert.Equal(0, violations);
        Assert.Equal(players, admitted);
        Assert.InRange(peak, 1, limit);
        var status = _queue.GetAdminStatus();
        Assert.Equal(0, status.QueuedPlayers);
        Assert.Equal(0, status.LoggingInPlayers);
        Assert.Equal(0, status.WaitListNodes);
    }

    // ---- stuck launcher fixes ----

    [Fact]
    [Trait("Category", "Unit")]
    public void Grant_CarriesRemainingTime_SoLauncherClockDoesNotMatter()
    {
        var a = Enter("a");
        Assert.True(a.ReadyToEnter);
        Assert.NotNull(a.GrantRemainingMs);
        Assert.InRange(a.GrantRemainingMs!.Value, 295_000, 300_000);

        Enter("b");
        var c = Enter("c");
        Assert.True(c.InQueue);
        Assert.Null(c.GrantRemainingMs);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void StaleRemoval_QueuesNotQueuedResetForLauncher()
    {
        Enter("a");
        Enter("b");
        Enter("c");
        SetEntry("c", "LastTouchedUtc", DateTime.UtcNow.AddMinutes(-10));

        _queue.GetAdminStatus(); // runs stale removal

        Assert.False(Entries().Contains("c"));
        object reset = ResetNotifications()["c"]!;
        Assert.True((bool)reset.GetType().GetProperty("IsStaleRemoval")!.GetValue(reset)!);
        var message = (DOL.GS.API.Realtime.QueueStateUpdateMessage)reset.GetType().GetProperty("Message")!.GetValue(reset)!;
        Assert.True(message.QueueEnabled);
        Assert.False(message.InQueue);
        Assert.False(message.ReadyToEnter);
        Assert.Equal(0, message.Position);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void StaleReset_ClearedWhenPlayerQueuesAgain()
    {
        Enter("a");
        Enter("b");
        Enter("c");
        SetEntry("c", "LastTouchedUtc", DateTime.UtcNow.AddMinutes(-10));
        _queue.GetAdminStatus();
        Assert.True(ResetNotifications().Contains("c"));

        var again = Enter("c");

        Assert.True(again.InQueue);
        Assert.False(ResetNotifications().Contains("c"));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void StaleReset_ClearedByRefreshThatAnswersNotQueued()
    {
        Enter("a");
        Enter("b");
        Enter("c");
        SetEntry("c", "LastTouchedUtc", DateTime.UtcNow.AddMinutes(-10));
        _queue.GetAdminStatus();

        var refreshed = _queue.RefreshLauncherQueueState("c", "token-c");

        Assert.False(refreshed.InQueue);
        Assert.False(refreshed.ReadyToEnter);
        Assert.False(ResetNotifications().Contains("c"));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void StaleReset_ExpiresIfLauncherNeverReturns()
    {
        Enter("a");
        Enter("b");
        Enter("c");
        SetEntry("c", "LastTouchedUtc", DateTime.UtcNow.AddMinutes(-10));
        _queue.GetAdminStatus();

        object reset = ResetNotifications()["c"]!;
        var aged = Activator.CreateInstance(reset.GetType())!;
        foreach (var property in reset.GetType().GetProperties())
            property.SetValue(aged, property.Name == "CreatedAtUtc" ? DateTime.UtcNow.AddMinutes(-10) : property.GetValue(reset));
        ResetNotifications()["c"] = aged;

        _queue.GetAdminStatus();

        Assert.False(ResetNotifications().Contains("c"));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void RefreshTouchesEntry_SoPollingLauncherIsNeverStale()
    {
        Enter("a");
        Enter("b");
        Enter("c");
        SetEntry("c", "LastTouchedUtc", DateTime.UtcNow.AddMinutes(-4));

        var refreshed = _queue.RefreshLauncherQueueState("c", "token-c");
        Assert.True(refreshed.InQueue);
        Assert.Equal(1, refreshed.Position);

        SetEntry("a", "LastTouchedUtc", DateTime.UtcNow); // keep the others fresh too
        _queue.GetAdminStatus();
        Assert.True(Entries().Contains("c"));
    }

    // ---- helpers ----

    private DOL.GS.API.Realtime.QueueStateUpdateMessage Enter(string account) =>
        _queue.RequestAdmission(account, $"token-{account}", bypassQueue: false);

    private DOL.GS.API.Realtime.QueueStateUpdateMessage Snapshot(string account) =>
        _queue.GetSnapshot(account, $"token-{account}");

    private void Login(string account)
    {
        Assert.True(_queue.CanAttemptLogin(account, false), $"{account} CanAttemptLogin");
        Assert.True(_queue.TryAuthorizeLogin(account, false), $"{account} TryAuthorizeLogin");
    }

    private void SetEntry(string account, string property, object? value)
    {
        var entries = (IDictionary)Field("_entries").GetValue(_queue)!;
        object entry = entries[account]!;
        entry.GetType().GetProperty(property)!.SetValue(entry, value);
    }

    private IDictionary Entries() => (IDictionary)Field("_entries").GetValue(_queue)!;

    private IDictionary ResetNotifications() => (IDictionary)Field("_queueResetNotifications").GetValue(_queue)!;

    private static FieldInfo Field(string name) =>
        typeof(LauncherQueueService).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!;

    private static void InterlockedMax(ref int target, int value)
    {
        int current;
        while (value > (current = Volatile.Read(ref target)) &&
               Interlocked.CompareExchange(ref target, value, current) != current)
        {
        }
    }
}
