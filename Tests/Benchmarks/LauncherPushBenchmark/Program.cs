using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using Blackthorn.GameLab;
using BlackthornLauncher;
using DOL.Database;
using DOL.GS;
using DOL.GS.API.Realtime;

// Measures the launcher push helpers that run on every hit, every position packet and every SendUpdatePlayer,
// through the real PlayerWebSocket / BlackthornWebSocket / LauncherHubConnectionStore code. The player is a real
// GameLab BTPlayer (in-memory database, no server), ClientService holds N synthetic connected clients, and the
// SignalR hub is not configured, so a push that gets as far as the notifier stops there instead of hitting a socket.
//
// One JSON object per line:
// {"bench":"LauncherPush","case":...,"param":<connected clients or launcher connections>,"unit":...,"samples":[...],"bytesPerOp":...}

int samples = args.Length > 0 ? int.Parse(args[0]) : 9;

using GameLabWorld world = GameLabWorld.Start();
BTPlayer player = (BTPlayer)world.SpawnPlayer(new GameLabPlayerSpec("Benchtarget")).Value;
GameClient targetClient = player.Client;
DbAccount targetAccount = targetClient.Account;
const string TargetToken = "bench-target-token";

// The production store is internal; bind its methods once so the measured calls are ordinary delegate calls.
Type storeType = typeof(LauncherSignalRNotifier).Assembly.GetType("DOL.GS.API.Realtime.LauncherHubConnectionStore", true)!;
var addConnection = Bind<Action<string, string, string>>("AddConnection");
var removeConnection = Bind<Action<string>>("RemoveConnection");
var setWindowOpen = Bind<Action<string, string, bool>>("SetWindowOpen");
var hasOpenMapWindowForAccount = Bind<Func<string, bool>>("HasOpenMapWindowForAccount");
List<string> storeConnections = new();

FieldInfo viewField = typeof(ClientService).GetField("_view", BindingFlags.Instance | BindingFlags.NonPublic)!;

bool playerInfoWorks;
try
{
    player.GetBTPlayerInfo();
    playerInfoWorks = true;
}
catch (Exception ex)
{
    Console.Error.WriteLine($"# GetBTPlayerInfo unavailable on the GameLab player, skipping player-info cases: {ex.GetType().Name}: {ex.Message}");
    playerInfoWorks = false;
}

const int OtherLaunchers = 50;

foreach (int clientCount in new[] { 50, 500, 2000 })
{
    PopulateClients(clientCount);

    foreach (string scenario in new[] { "no-launcher", "no-launcher-no-token", "launcher" })
    {
        ResetStore();
        for (int i = 0; i < OtherLaunchers; i++)
            AddStoreConnection($"bench-{i}", $"bench-token-{i}", $"bench-conn-{i}");

        // A player who has used the launcher before keeps an AccessToken on the account even with it closed;
        // one who never has has none, which sends GetAccountToken to the database.
        targetAccount.AccessToken = scenario == "no-launcher-no-token" ? string.Empty : TargetToken;
        if (scenario == "launcher")
            AddStoreConnection(targetAccount.Name, TargetToken, "bench-target-conn");

        // Calling-thread cost: what the game loop pays per hit/miss/block event.
        Emit($"floating-ui-caller/{scenario}", clientCount, "ns/op",
            MeasureCaller(20_000, () => player.WebSocket.SendFloatingUiEvent(FloatingUiEventType.DamageTaken, 42), out double callerBytes), callerBytes);

        // Everything the event allocates on any thread, including the pool-side token lookup and cache refresh.
        double[] allBytes = MeasureAllThreadsBytes(20_000, () => player.WebSocket.SendFloatingUiEvent(FloatingUiEventType.DamageTaken, 42));
        Emit($"floating-ui-all-threads/{scenario}", clientCount, "bytes/op", allBytes, Median(allBytes));

        // The token lookup each push ran on a pool thread (scan of every connected client under the client lock).
        Emit($"player-token/{scenario}", clientCount, "ns/op",
            MeasureCaller(20_000, () => BlackthornWebSocket.GetPlayerToken(player), out double tokenBytes), tokenBytes);

        if (playerInfoWorks)
        {
            Emit($"player-info-caller/{scenario}", clientCount, "ns/op",
                MeasureCaller(2_000, () => player.WebSocket.SendPlayerInfo(), out double infoBytes), infoBytes);
            double[] infoAllBytes = MeasureAllThreadsBytes(2_000, () => player.WebSocket.SendPlayerInfo());
            Emit($"player-info-all-threads/{scenario}", clientCount, "bytes/op", infoAllBytes, Median(infoAllBytes));
        }
    }
}

// The map check runs on every position packet; it does not depend on the client list, so its x-axis is the
// number of launcher connections in the store. The target account has one launcher connection.
PopulateClients(500);
targetAccount.AccessToken = TargetToken;
player.LastTrackPositionChangeTime = long.MinValue / 2; // legacy HTTP map lease expired
foreach (int storeSize in new[] { 0, 50, 500 })
{
    foreach (string scenario in new[] { "no-launcher", "launcher-map-closed", "launcher-map-open" })
    {
        ResetStore();
        for (int i = 0; i < storeSize; i++)
        {
            AddStoreConnection($"bench-{i}", $"bench-token-{i}", $"bench-conn-{i}");
            setWindowOpen($"bench-conn-{i}", i % 2 == 0 ? "map" : "inventory", true);
        }

        if (scenario != "no-launcher")
        {
            AddStoreConnection(targetAccount.Name, TargetToken, "bench-target-conn");
            setWindowOpen("bench-target-conn", "inventory", true);
            if (scenario == "launcher-map-open")
                setWindowOpen("bench-target-conn", "map", true);
        }

        bool expected = scenario == "launcher-map-open";
        if (hasOpenMapWindowForAccount(targetAccount.Name) != expected)
            throw new InvalidOperationException($"HasOpenMapWindowForAccount wrong for {scenario}");

        string accountName = targetAccount.Name;
        Emit($"map-window-check/{scenario}", storeSize, "ns/op",
            MeasureCaller(200_000, () => hasOpenMapWindowForAccount(accountName), out double mapBytes), mapBytes);

        if (!expected)
        {
            // The whole per-position-packet entry point with the map closed.
            Emit($"update-map-markers/{scenario}", storeSize, "ns/op",
                MeasureCaller(200_000, player.UpdateMapMarkers, out double markerBytes), markerBytes);
        }
    }
}

ResetStore();
return;

TDelegate Bind<TDelegate>(string name) where TDelegate : Delegate =>
    (TDelegate)Delegate.CreateDelegate(typeof(TDelegate), storeType.GetMethod(name, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!);

void AddStoreConnection(string account, string token, string connectionId)
{
    addConnection(account, token, connectionId);
    storeConnections.Add(connectionId);
}

void ResetStore()
{
    foreach (string connectionId in storeConnections)
    {
        setWindowOpen(connectionId, "map", false);
        setWindowOpen(connectionId, "inventory", false);
        removeConnection(connectionId);
    }

    storeConnections.Clear();
}

void PopulateClients(int count)
{
    // The target sits in the middle of the client list, the average position for an account-name scan.
    var clients = new List<GameClient>(count);
    for (int i = 0; i < count - 1; i++)
    {
        clients.Add(new GameClient(null)
        {
            Account = new DbAccount { Name = $"bench-{i}", AccessToken = $"bench-token-{i}", Characters = [] }
        });
    }

    clients.Insert(clients.Count / 2, targetClient);
    viewField.SetValue(ClientService.Instance, new ServiceObjectView<GameClient>(clients, clients.Count));
}

double[] MeasureCaller(int iterations, Action op, out double bytesPerOp)
{
    for (int i = 0; i < Math.Min(iterations, 2_000); i++)
        op();
    Drain();

    double[] ns = new double[samples];
    long totalBytes = 0;
    for (int sample = 0; sample < samples; sample++)
    {
        Drain();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        long before = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        for (int i = 0; i < iterations; i++)
            op();
        long elapsed = Stopwatch.GetTimestamp() - start;
        totalBytes += GC.GetAllocatedBytesForCurrentThread() - before;
        ns[sample] = elapsed * (1_000_000_000.0 / Stopwatch.Frequency) / iterations;
    }

    Drain();
    bytesPerOp = totalBytes / (double)((long)iterations * samples);
    return ns;
}

double[] MeasureAllThreadsBytes(int iterations, Action op)
{
    for (int i = 0; i < Math.Min(iterations, 2_000); i++)
        op();
    Drain();

    double[] bytes = new double[samples];
    for (int sample = 0; sample < samples; sample++)
    {
        Drain();
        long before = GC.GetTotalAllocatedBytes(true);
        for (int i = 0; i < iterations; i++)
            op();
        Drain();
        bytes[sample] = (GC.GetTotalAllocatedBytes(true) - before) / (double)iterations;
    }

    return bytes;
}

static void Drain()
{
    // Let queued pushes finish so one measurement's pool work does not bleed into the next.
    Stopwatch wait = Stopwatch.StartNew();
    while (ThreadPool.PendingWorkItemCount > 0 && wait.ElapsedMilliseconds < 60_000)
        Thread.Sleep(1);
    Thread.Sleep(25);
}

static double Median(double[] values)
{
    double[] sorted = (double[])values.Clone();
    Array.Sort(sorted);
    return sorted[sorted.Length / 2];
}

static void Emit(string scenario, double? param, string unit, double[] values, double? bytesPerOp)
{
    Console.WriteLine(JsonSerializer.Serialize(new
    {
        bench = "LauncherPush",
        @case = scenario,
        param,
        unit,
        samples = values.Select(v => Math.Round(v, 2)).ToArray(),
        bytesPerOp = bytesPerOp.HasValue ? Math.Round(bytesPerOp.Value, 2) : (double?)null
    }));
}
