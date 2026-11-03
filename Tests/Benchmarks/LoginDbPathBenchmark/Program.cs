// Measures the database path of a character login (WorldInitRequest from the character screen)
// through the real production code: WorldInitRequestHandler -> GameClient.LoadPlayer ->
// GamePlayer/BTPlayer.LoadFromDatabaseAsync -> AddToWorld, against a SQLite database.
//
// The packet is handled inside a simulated ClientService tick with the real
// GameServiceSynchronizationContext, so every await that yields resumes on a later tick, exactly as
// on the live server. Ticks are paced at 30Hz. Every SELECT the database executes is counted and
// attributed to the game-loop thread or to a worker thread, and delayed by a simulated round trip.
//
// Reported per login:
//   resumes/login - continuations the login posted back to the game loop (each one waits for a tick)
//   ticks/login   - game-loop ticks between the packet and the end of world entry (timing dependent)
//   queries/login - SELECT round trips executed synchronously on the game-loop thread
//   ms/login      - wall-clock latency from the packet to the end of world entry
using System.Data;
using System.Diagnostics;
using System.Net.Sockets;
using System.Reflection;
using System.Text.Json;
using DOL.Database;
using DOL.Database.Attributes;
using DOL.Database.Connection;
using DOL.Database.Handlers;
using DOL.GS;
using DOL.GS.PacketHandler;
using DOL.GS.PacketHandler.Client.v168;
using DOL.GS.ServerProperties;
using DOL.Language;
using DOL.Logging;
using DOL.Network;

int samples = args.Length > 0 ? int.Parse(args[0]) : 9;
double rttMs = args.Length > 1 ? double.Parse(args[1], System.Globalization.CultureInfo.InvariantCulture) : 1.0;
const int tickRate = 30;
const ushort regionId = 900;

// Keep stdout for the JSON lines only; anything the server prints goes to stderr.
TextWriter json = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };
Console.SetOut(Console.Error);
LoggerManager.InitializeWithExplicitLibrary(string.Empty, Environment.GetEnvironmentVariable("BENCH_LOG") == "1" ? LogLibrary.Console : LogLibrary.None);

string root = Path.Combine(Path.GetTempPath(), "login-db-path-bench-" + Environment.ProcessId);
Directory.CreateDirectory(root);
string dbPath = Path.Combine(root, "bench.sqlite3.db");
BenchServer.Install(root, $"Data Source={dbPath};Version=3;Pooling=True;Journal Mode=Off;Synchronous=Off;Foreign Keys=True;Default Timeout=60");
CountingDatabase db = (CountingDatabase) GameServer.Database;

Properties.InitProperties();
Properties.PLAYER_CLASS = typeof(BTPlayer).FullName;
LanguageMgr.LoadTestDouble(new PassThroughLanguage());
GameLiving.LoadCalculators();
SkillBase.GetSpellLine(GlobalSpellsLines.Mob_Spells, true);
WorldMgr.Init([]);
Region region = WorldMgr.GetRegion(regionId) ?? WorldMgr.RegisterRegion(new RegionData { Id = regionId, Name = "bench", Description = "bench" });
if (region.Zones.Count == 0)
    region.Zones.Add(new Zone(region, regionId, "bench-zone", 0, 0, 65536, 65536, 0, false, 0, false, 0, 0, 0, 0, 0, true));

// No houses in this world; the handler only needs the (normally startup-built) house list to exist.
typeof(DOL.GS.Housing.HouseMgr).GetField("_houseList", BindingFlags.NonPublic | BindingFlags.Static)!
    .SetValue(null, new Dictionary<ushort, Dictionary<int, DOL.GS.Housing.House>>());

using IDisposable manual = GameLoop.BeginManualMode(degreeOfParallelism: 1);
CompletionContext context = new(ClientService.Instance);
SynchronizationContext.SetSynchronizationContext(context);
db.LoopThread = Thread.CurrentThread;
db.SimulatedRoundTrip = TimeSpan.FromMilliseconds(rttMs);
SessionIdAllocator sessions = new();
System.Net.Sockets.TcpListener listener = new(System.Net.IPAddress.Loopback, 0);
listener.Start();

DbItemTemplate template = new() { AllowAdd = true, Id_nb = "bench_item", Name = "bench item", Object_Type = (int) eObjectType.GenericItem, Item_Type = 0, Weight = 1, Model = 488 };
db.AddObject(template);
db.UpdateInCache<DbItemTemplate>(template.Id_nb); // ItemTemplate is pre-cached; relation fills read the cache.

if (Environment.GetEnvironmentVariable("BENCH_PERF") == "1")
    typeof(ECS.Debug.Diagnostics).GetField("_perfCountersEnabled", BindingFlags.NonPublic | BindingFlags.Static)!.SetValue(null, true);
Console.Error.WriteLine($"runtime={Environment.Version} cpus={Environment.ProcessorCount} samples={samples} rttMs={rttMs}");
int characterCounter = 0;

foreach (int items in new[] { 0, 50, 300 })
{
    const int warmups = 2;
    double[] ticks = new double[samples];
    double[] resumes = new double[samples];
    double[] loopQueries = new double[samples];
    double[] ms = new double[samples];
    long[] bytes = new long[samples];

    for (int run = -warmups; run < samples; run++)
    {
        (GameClient client, GSPacketIn packet) = CreateLogin(items);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        LoginResult result = Login(client, packet);
        packet.Dispose();

        if (run < 0)
            continue;

        ticks[run] = result.Ticks;
        resumes[run] = result.Resumes;
        loopQueries[run] = result.LoopQueries;
        ms[run] = result.Milliseconds;
        bytes[run] = result.LoopBytes;
        Console.Error.WriteLine($"items={items} run={run} resumes={result.Resumes} ticks={result.Ticks} loopQueries={result.LoopQueries} workerQueries={result.WorkerQueries} ms={result.Milliseconds:F1} inventory={client.Player?.Inventory?.AllItems.Count}");
    }

    double bytesPerOp = Median(bytes.Select(b => (double) b).ToArray());
    json.WriteLine(JsonSerializer.Serialize(new { bench = "LoginDbPath", @case = "resumes/login", param = items, unit = "resumes/login", samples = resumes, bytesPerOp = (double?) null }));
    json.WriteLine(JsonSerializer.Serialize(new { bench = "LoginDbPath", @case = "ticks/login", param = items, unit = "ticks/login", samples = ticks, bytesPerOp = (double?) null }));
    json.WriteLine(JsonSerializer.Serialize(new { bench = "LoginDbPath", @case = "queries/login", param = items, unit = "queries/login", samples = loopQueries, bytesPerOp = (double?) null }));
    json.WriteLine(JsonSerializer.Serialize(new { bench = "LoginDbPath", @case = "ms/login", param = items, unit = "ms/login", samples = ms, bytesPerOp = (double?) bytesPerOp }));
}

return 0;

(GameClient, GSPacketIn) CreateLogin(int itemCount)
{
    int index = Interlocked.Increment(ref characterCounter);
    string accountName = $"benchacct{index}";
    DbAccount account = new() { Name = accountName, Password = "x", PrivLevel = 1, Realm = (int) eRealm.Albion, CreationDate = DateTime.Now, LastLogin = DateTime.Now };
    db.AddObject(account);

    DbCoreCharacter character = new()
    {
        Name = $"Benchplayer{index}",
        AccountName = accountName,
        AccountSlot = (int) eRealm.Albion * 100,
        Realm = (int) eRealm.Albion,
        Class = 1,
        Race = 1,
        Level = 50,
        Region = regionId,
        Xpos = 10000 + index * 10,
        Ypos = 10000,
        Zpos = 0,
        LastPlayed = DateTime.Now,
        CreationDate = DateTime.Now
    };
    db.AddObject(character);

    // An existing character: rows a first login creates (settings, specs) are already there.
    db.AddObject(new DBPlayerSettings { PlayerID = character.ObjectId });
    db.AddObject(new DbRestedExperience { CharacterId = character.ObjectId, LastLogoutTime = DateTime.Now, RestedBuffer = 0 });
    db.AddObject(new DBSpec { DOLCharacters_ID = character.ObjectId, SpecId = 1, Active = true, SerializedSpecs = string.Empty, SerializedRealmAbilities = string.Empty, AutomaticBackupStyles = string.Empty });

    // Rows the login path reads; their presence makes the reads realistic.
    db.AddObject(new DbCoreCharacterXCustomParam(character.ObjectId, "PvP_ELO_Rating", "1234"));
    db.AddObject(new DbCoreCharacterXCustomParam(character.ObjectId, "PvP_ELO_Matches", "7"));

    List<DataObject> inventory = new(itemCount);
    for (int i = 0; i < itemCount; i++)
    {
        inventory.Add(new DbInventoryItem(template)
        {
            AllowAdd = true,
            OwnerID = character.ObjectId,
            SlotPosition = InventorySlot(i),
            Count = 1
        });
    }

    if (inventory.Count > 0 && !db.AddObject(inventory))
        throw new InvalidOperationException("Could not add inventory rows.");

    // What the login handler leaves on the client: the account with its characters and their relations.
    GameClient client = new(ConnectedSocket());
    client.Out = new PacketLib1129(client);
    client.PacketProcessor = new PacketProcessor(client);
    client.Account = db.FindObjectByKey<DbAccount>(accountName);
    client.OnConnect(new SessionId(sessions));
    client.ClientState = GameClient.eClientState.CharScreen;
    RunTick();

    GSPacketIn packet = new(4);
    packet.WriteByte(0); // Character select index 0 -> account slot 100 (Albion).
    packet.Position = 0;
    return (client, packet);
}

// A connected loopback socket so the client is not dropped as disconnected; the peer end discards what the server sends.
Socket ConnectedSocket()
{
    Socket peer = new(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
    peer.Connect((System.Net.IPEndPoint) listener.LocalEndpoint);
    Socket server = listener.AcceptSocket();
    Thread drain = new(() =>
    {
        byte[] buffer = new byte[65536];
        try { while (peer.Receive(buffer) > 0) { } } catch { }
    }) { IsBackground = true };
    drain.Start();
    return server;
}

static int InventorySlot(int i)
{
    // Backpack, horse bags, vault, then the 500-599 range the load query also reads. Beyond the
    // 96 slots a player can hold, rows still come back from the query (same transfer cost) but are skipped on load.
    int[] ranges = [40, 79, 80, 95, 110, 149, 500, 599];
    int remaining = i;
    for (int r = 0; r < ranges.Length; r += 2)
    {
        int size = ranges[r + 1] - ranges[r] + 1;
        if (remaining < size)
            return ranges[r] + remaining;
        remaining -= size;
    }

    return 40 + remaining % 40;
}

LoginResult Login(GameClient client, GSPacketIn packet)
{
    double tickMs = 1000.0 / tickRate;
    db.ResetCounters();
    context.Reset();
    if (Environment.GetEnvironmentVariable("BENCH_TRACE") == "1")
        Console.Error.WriteLine("=== LOGIN START");
    long start = Stopwatch.GetTimestamp();
    long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
    int ticks = 0;

    // Tick 0: the packet is handled during ClientService.BeginTick, as on the live server.
    ClientService.Instance.Post(static state => new WorldInitRequestHandler().HandlePacket(state.client, state.packet), (client, packet));
    RunTick();

    while (!context.Completed)
    {
        ticks++;
        if (ticks > 1000)
            throw new InvalidOperationException("Login did not complete.");

        // Wait for the next tick boundary, then tick.
        long due = start + (long) (ticks * tickMs * Stopwatch.Frequency / 1000.0);
        while (Stopwatch.GetTimestamp() < due)
        {
            double remaining = (due - Stopwatch.GetTimestamp()) * 1000.0 / Stopwatch.Frequency;
            if (remaining > 2)
                Thread.Sleep(1);
            else
                Thread.SpinWait(64);
        }

        RunTick();
    }

    double elapsed = Stopwatch.GetElapsedTime(start, context.CompletedAt).TotalMilliseconds;
    if (client.Player == null || client.Player.ObjectState != GameObject.eObjectState.Active)
        throw new InvalidOperationException($"Login did not reach the world: player={client.Player?.Name} state={client.Player?.ObjectState}");

    return new LoginResult(context.Posts, ticks, db.LoopSelects, db.WorkerSelects, elapsed, GC.GetAllocatedBytesForCurrentThread() - allocatedBefore);
}

void RunTick()
{
    TestTime.Advance(1000 / tickRate);
    SynchronizationContext.SetSynchronizationContext(context);
    long tickStart = Stopwatch.GetTimestamp();
    ClientService.Instance.BeginTick();
    ClientService.Instance.EndTick();
    if (Environment.GetEnvironmentVariable("BENCH_TRACE") == "1")
        Console.Error.WriteLine($"=== TICK {Stopwatch.GetElapsedTime(tickStart).TotalMilliseconds:F1}ms loopSelects={db.LoopSelects}");
}

static double Median(double[] values)
{
    double[] copy = (double[]) values.Clone();
    Array.Sort(copy);
    return copy.Length == 0 ? 0 : copy[copy.Length / 2];
}

record LoginResult(int Resumes, int Ticks, int LoopQueries, int WorkerQueries, double Milliseconds, long LoopBytes);

static class TestTime
{
    private static readonly PropertyInfo GameLoopTime = typeof(GameLoop).GetProperty(nameof(GameLoop.GameLoopTime), BindingFlags.Public | BindingFlags.Static);

    public static void Advance(int ms) => GameLoopTime.SetValue(null, GameLoop.GameLoopTime + ms);
}

/// <summary>
/// The ClientService context, plus completion tracking: an async void handler reports
/// OperationStarted/OperationCompleted on the context it started on.
/// </summary>
sealed class CompletionContext(IGameService service) : GameServiceSynchronizationContext(service)
{
    private int _pending;
    private int _posts;
    public bool Completed { get; private set; }
    public int Posts => Volatile.Read(ref _posts);
    public long CompletedAt { get; private set; }

    public void Reset()
    {
        _pending = 0;
        _posts = 0;
        Completed = false;
    }

    public override void Post(SendOrPostCallback d, object state)
    {
        if (!Completed)
            Interlocked.Increment(ref _posts);

        base.Post(d, state);
    }

    public override void OperationStarted() => Interlocked.Increment(ref _pending);

    public override void OperationCompleted()
    {
        if (Interlocked.Decrement(ref _pending) == 0)
        {
            CompletedAt = Stopwatch.GetTimestamp();
            Completed = true;
        }
    }

    public override SynchronizationContext CreateCopy() => this;
}

sealed class PassThroughLanguage : LanguageMgr
{
    protected override bool TryGetRawTranslation(out DbLanguageSystem translationObject, string language, string translationId)
    {
        translationObject = new DbLanguageSystem { TranslationId = translationId, Text = translationId };
        translationObject.PrepareForFormatting();
        return true;
    }
}

/// <summary>SQLite database that counts SELECT round trips per thread and simulates network latency.</summary>
sealed class CountingDatabase(string connectionString) : SqliteObjectDatabase(connectionString)
{
    public Thread LoopThread;
    public TimeSpan SimulatedRoundTrip;
    private int _loopSelects;
    private int _workerSelects;
    // SQLite answers concurrent readers by busy-waiting on its file lock, which would swamp the
    // measurement; a real database server does not. Serialise SQLite access (cheap, in-process)
    // and model the network round trip outside the lock so concurrent queries overlap as they would.
    private readonly object _sqliteLock = new();
    private static readonly bool Trace = Environment.GetEnvironmentVariable("BENCH_TRACE") == "1";

    public int LoopSelects => Volatile.Read(ref _loopSelects);
    public int WorkerSelects => Volatile.Read(ref _workerSelects);

    public void ResetCounters()
    {
        _loopSelects = 0;
        _workerSelects = 0;
    }

    private void Count(string sql)
    {
        if (LoopThread == null)
            return;

        if (Thread.CurrentThread == LoopThread)
        {
            Interlocked.Increment(ref _loopSelects);
            if (Trace)
                Console.Error.WriteLine($"LOOP SELECT: {sql}\n{new StackTrace(2, false)}");
        }
        else
            Interlocked.Increment(ref _workerSelects);

        if (SimulatedRoundTrip > TimeSpan.Zero)
        {
            long until = Stopwatch.GetTimestamp() + (long) (SimulatedRoundTrip.TotalSeconds * Stopwatch.Frequency);
            while (Stopwatch.GetTimestamp() < until)
                Thread.SpinWait(32);
        }
    }

    protected override void ExecuteSelectImpl(string query, Action<IDataReader> reader)
    {
        Count(query);
        long t = Stopwatch.GetTimestamp();
        lock (_sqliteLock) base.ExecuteSelectImpl(query, reader);
        if (Trace)
            Console.Error.WriteLine($"SELECT TIME {Stopwatch.GetElapsedTime(t).TotalMilliseconds:F2}ms thread={Environment.CurrentManagedThreadId} {query[..Math.Min(60, query.Length)]}");
    }

    protected override void ExecuteSelectImpl(string sqlCommand, IEnumerable<IEnumerable<QueryParameter>> parameters, Action<IDataReader> reader)
    {
        Count(sqlCommand);
        long t = Stopwatch.GetTimestamp();
        lock (_sqliteLock) base.ExecuteSelectImpl(sqlCommand, parameters, reader);
        if (Trace)
            Console.Error.WriteLine($"SELECT TIME {Stopwatch.GetElapsedTime(t).TotalMilliseconds:F2}ms thread={Environment.CurrentManagedThreadId} {sqlCommand[..Math.Min(60, sqlCommand.Length)]}");
    }

    protected override void ExecuteSelectImpl(string selectFromExpression, IEnumerable<WhereClause> whereClauseBatch, Action<IDataReader> reader)
    {
        Count(selectFromExpression);
        long t = Stopwatch.GetTimestamp();
        lock (_sqliteLock) base.ExecuteSelectImpl(selectFromExpression, whereClauseBatch, reader);
        if (Trace)
            Console.Error.WriteLine($"SELECT TIME {Stopwatch.GetElapsedTime(t).TotalMilliseconds:F2}ms thread={Environment.CurrentManagedThreadId} {selectFromExpression[..Math.Min(60, selectFromExpression.Length)]}");
    }

    protected override IEnumerable<int> ExecuteNonQueryImpl(string sqlCommand, IEnumerable<IEnumerable<QueryParameter>> parameters)
    {
        lock (_sqliteLock)
            return base.ExecuteNonQueryImpl(sqlCommand, parameters).ToList();
    }

    protected override object[] ExecuteScalarImpl(string sqlCommand, IEnumerable<IEnumerable<QueryParameter>> parameters, bool retrieveLastInsertID)
    {
        lock (_sqliteLock)
            return base.ExecuteScalarImpl(sqlCommand, parameters, retrieveLastInsertID);
    }
}

sealed class BenchServer : GameServer
{
    private BenchServer(GameServerConfiguration config) : base(config) { }

    public static void Install(string root, string connectionString)
    {
        GameServerConfiguration config = new()
        {
            RootDirectory = root,
            DBType = EConnectionType.DATABASE_SQLITE,
            DBConnectionString = connectionString
        };
        m_instance = new BenchServer(config);
    }

    protected override void CheckAndInitDB()
    {
        CountingDatabase database = new(Configuration.DBConnectionString);
        m_database = database;

        foreach (Assembly assembly in new[] { typeof(DataObject).Assembly, typeof(GameServer).Assembly })
        {
            foreach (Type type in assembly.GetTypes())
            {
                if (type.IsClass && !type.IsAbstract && type.GetCustomAttributes<DOL.Database.Attributes.DataTable>(false).Any())
                    database.RegisterDataObject(type);
            }
        }
    }
}
