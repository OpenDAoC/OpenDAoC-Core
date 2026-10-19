using System.Collections.Concurrent;
using System.Data;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using DOL.Database;
using DOL.GS;
using DOL.GS.ServerProperties;

// Measures what a single exploration discovery (ExplorationStorageService.TryMarkExplored, the path behind
// mob examine / capital visit / named kill) costs the CALLING thread - i.e. the game loop - against a
// database whose every round trip takes a simulated RTT. Both write stores are enabled, so the base code
// shows the worst case of the brief: legacy AddObject + exploration_entity INSERT/SELECT + character_explored INSERT.
//
// cases (x-axis param = simulated DB round-trip time in microseconds):
//   new-entity      first time any player discovers this key (entity id not cached yet)
//   known-entity    key already resolved to an entity id by another player
//   already-explored key already in the player's ExploreList (early-out)
// Output units: queries/discovery (DB calls on the calling thread), us/discovery (calling-thread latency),
// and total-queries (DB calls on all threads once background writes drain - shows no work was dropped).

int samples = args.Length > 0 ? int.Parse(args[0]) : 7;
// Production code logs through LoggerManager; a no-op library keeps stdout pure JSON lines.
TextWriter stdout = Console.Out;
Console.SetOut(TextWriter.Null);
DOL.Logging.LoggerManager.InitializeWithExplicitLibrary(null, DOL.Logging.LogLibrary.None);
Console.SetOut(stdout);
Properties.EXPLORATION_LEGACY_WRITE_ENABLED = true;
Properties.EXPLORATION_NORMALIZED_WRITE_ENABLED = true;
Properties.EXPLORATION_NORMALIZED_READ_ENABLED = true;

var db = new FakeExplorationDatabase();
var server = (GameServer)RuntimeHelpers.GetUninitializedObject(typeof(GameServer));
typeof(GameServer).GetField("m_database", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(server, db);
GameServer.LoadTestDouble(server);

// Optional hook: fixed code exposes a drain so the next sample starts with an idle writer. Base code has none.
MethodInfo? drain = typeof(ExplorationStorageService).GetMethod("FlushPendingWrites", BindingFlags.Public | BindingFlags.Static);
void Drain()
{
    drain?.Invoke(null, new object[] { TimeSpan.FromSeconds(60) });
}

int keySeq = 0;
string NextKey() => $"mobexamine_bench_{Interlocked.Increment(ref keySeq)}";

foreach (int rttUs in new[] { 0, 500, 2000 })
{
    db.RoundTripUs = rttUs;
    int iterations = rttUs == 0 ? 2000 : 64;
    foreach (string scenario in new[] { "new-entity", "known-entity", "already-explored" })
    {
        double[] queries = new double[samples];
        double[] latency = new double[samples];
        double[] total = new double[samples];
        double[] bytes = new double[samples];
        for (int sample = -1; sample < samples; sample++) // sample -1 = warmup
        {
            string[] keys = new string[iterations];
            for (int i = 0; i < keys.Length; i++) keys[i] = NextKey();
            BTPlayer player = CreatePlayer();
            if (scenario == "known-entity")
            {
                // Another player discovers the same keys first, so their entity ids are resolved and cached.
                BTPlayer seeder = CreatePlayer();
                for (int i = 0; i < keys.Length; i++)
                    if (!ExplorationStorageService.TryMarkExplored(seeder, keys[i], "mobexamine")) throw new InvalidOperationException("seed failed");
                Drain();
            }
            else if (scenario == "already-explored")
            {
                for (int i = 0; i < keys.Length; i++) player.ExploreList.Add(keys[i]);
            }

            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            long totalBefore = db.TotalCalls;
            FakeExplorationDatabase.CallingThreadCalls = 0;
            long beforeBytes = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            for (int i = 0; i < keys.Length; i++)
            {
                bool marked = ExplorationStorageService.TryMarkExplored(player, keys[i], "mobexamine");
                if (marked != (scenario != "already-explored")) throw new InvalidOperationException($"unexpected result {marked} for {scenario}");
            }
            double elapsedUs = Stopwatch.GetElapsedTime(start).TotalMicroseconds;
            long allocated = GC.GetAllocatedBytesForCurrentThread() - beforeBytes;
            long callingCalls = FakeExplorationDatabase.CallingThreadCalls;
            Drain();
            WaitForRows(db, player, scenario == "already-explored" ? 0 : keys.Length);
            long totalCalls = db.TotalCalls - totalBefore;

            for (int i = 0; i < keys.Length; i++)
                if (!player.ExploreList.Contains(keys[i])) throw new InvalidOperationException("key missing from ExploreList");

            if (sample < 0) continue;
            queries[sample] = (double)callingCalls / keys.Length;
            latency[sample] = elapsedUs / keys.Length;
            total[sample] = (double)totalCalls / keys.Length;
            bytes[sample] = (double)allocated / keys.Length;
        }

        double bytesPerOp = Median(bytes);
        Emit(scenario + "/calling-thread-queries", rttUs, "queries/discovery", queries, bytesPerOp);
        Emit(scenario + "/calling-thread-latency", rttUs, "us/discovery", latency, bytesPerOp);
        Emit(scenario + "/total-queries", rttUs, "queries/discovery", total, null);
    }
}
return;

static void Emit(string scenario, int param, string unit, double[] values, double? bytesPerOp)
{
    Console.WriteLine(JsonSerializer.Serialize(new Dictionary<string, object?>
    {
        ["bench"] = "ExplorationDiscovery",
        ["case"] = scenario,
        ["param"] = param,
        ["unit"] = unit,
        ["samples"] = values.Select(v => Math.Round(v, 3)).ToArray(),
        ["bytesPerOp"] = bytesPerOp.HasValue ? Math.Round(bytesPerOp.Value, 1) : null
    }));
}

static double Median(double[] values)
{
    double[] sorted = (double[])values.Clone();
    Array.Sort(sorted);
    return sorted[sorted.Length / 2];
}

static void WaitForRows(FakeExplorationDatabase db, BTPlayer player, int expected)
{
    // Every discovery must eventually reach both stores, whichever thread writes it.
    var timer = Stopwatch.StartNew();
    while (db.CharacterRows(player.DBCharacter.ObjectId) != expected || db.LegacyRows(player.DBCharacter.ObjectId) != expected)
    {
        if (timer.Elapsed > TimeSpan.FromSeconds(60))
            throw new InvalidOperationException($"persisted rows {db.CharacterRows(player.DBCharacter.ObjectId)}/{db.LegacyRows(player.DBCharacter.ObjectId)} != {expected}");
        Thread.Sleep(1);
    }
}

static BTPlayer CreatePlayer()
{
    var player = (BTPlayer)RuntimeHelpers.GetUninitializedObject(typeof(BTPlayer));
    var character = new DbCoreCharacter { ObjectId = Guid.NewGuid().ToString(), AccountName = "bench-" + Guid.NewGuid().ToString("N") };
    typeof(GamePlayer).GetField("m_dbCharacter", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(player, character);
    player.ExploreList = new HashSet<string>(StringComparer.Ordinal);
    return player;
}

/// <summary>
/// Counting, latency-injecting stand-in for MariaDB that understands exactly the statements
/// ExplorationStorageService issues. Every call spins for RoundTripUs to model a network round trip.
/// </summary>
sealed class FakeExplorationDatabase : IObjectDatabase
{
    [ThreadStatic] public static long CallingThreadCalls;
    private long _totalCalls;
    private uint _nextEntityId = 1;
    private readonly ConcurrentDictionary<string, uint> _entities = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<(string, uint), byte> _characterRows = new();
    private readonly ConcurrentDictionary<string, int> _characterRowCounts = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, int> _legacyRowCounts = new(StringComparer.Ordinal);
    public int RoundTripUs;
    public long TotalCalls => Interlocked.Read(ref _totalCalls);
    public int CharacterRows(string characterId) => _characterRowCounts.TryGetValue(Normalize(characterId), out int n) ? n : 0;
    public int LegacyRows(string characterId) => _legacyRowCounts.TryGetValue(characterId, out int n) ? n : 0;

    private static string Normalize(string id) => id.Replace("-", "").ToUpperInvariant();

    private void RoundTrip()
    {
        CallingThreadCalls++;
        Interlocked.Increment(ref _totalCalls);
        if (RoundTripUs <= 0) return;
        long until = Stopwatch.GetTimestamp() + RoundTripUs * Stopwatch.Frequency / 1_000_000;
        while (Stopwatch.GetTimestamp() < until) Thread.SpinWait(20);
    }

    private static object Param(IEnumerable<QueryParameter> parameters, string name)
    {
        foreach (QueryParameter p in parameters) if (p.Name == name) return p.Value;
        throw new InvalidOperationException("missing parameter " + name);
    }

    public bool AddObject(DataObject dataObject)
    {
        RoundTrip();
        if (dataObject is DBPlayerExplored row) _legacyRowCounts.AddOrUpdate(row.PlayerID, 1, (_, n) => n + 1);
        return true;
    }

    public bool ExecuteNonQuery(string rawQuery, IEnumerable<QueryParameter> parameters)
    {
        RoundTrip();
        if (rawQuery.Contains("INTO exploration_entity", StringComparison.Ordinal))
        {
            string key = (string)Param(parameters, "@entityKey");
            lock (_entities)
            {
                if (_entities.ContainsKey(key)) return false;
                _entities[key] = _nextEntityId++;
                return true;
            }
        }
        if (rawQuery.Contains("INTO character_explored", StringComparison.Ordinal))
        {
            string characterId = Normalize((string)Param(parameters, "@characterId"));
            uint entityId = Convert.ToUInt32(Param(parameters, "@entityId"));
            if (!_characterRows.TryAdd((characterId, entityId), 0)) return false;
            _characterRowCounts.AddOrUpdate(characterId, 1, (_, n) => n + 1);
            return true;
        }
        if (rawQuery.Contains("INTO account_explored", StringComparison.Ordinal)) return true;
        throw new NotSupportedException(rawQuery);
    }

    public void ExecuteReader(string rawQuery, IEnumerable<QueryParameter> parameters, Action<IDataReader> read)
    {
        RoundTrip();
        var table = new DataTable();
        if (rawQuery.Contains("SELECT entity_id, entity_key FROM exploration_entity", StringComparison.Ordinal))
        {
            table.Columns.Add("entity_id", typeof(uint));
            table.Columns.Add("entity_key", typeof(string));
            foreach (KeyValuePair<string, uint> e in _entities) table.Rows.Add(e.Value, e.Key);
        }
        else if (rawQuery.Contains("SELECT entity_id FROM exploration_entity", StringComparison.Ordinal))
        {
            table.Columns.Add("entity_id", typeof(uint));
            if (_entities.TryGetValue((string)Param(parameters, "@entityKey"), out uint id)) table.Rows.Add(id);
        }
        else if (rawQuery.Contains("FROM character_explored WHERE", StringComparison.Ordinal))
        {
            table.Columns.Add("x", typeof(int));
            if (_characterRows.ContainsKey((Normalize((string)Param(parameters, "@characterId")), Convert.ToUInt32(Param(parameters, "@entityId")))))
                table.Rows.Add(1);
        }
        else
        {
            throw new NotSupportedException(rawQuery);
        }
        using IDataReader reader = table.CreateDataReader();
        read(reader);
    }

    public bool AddObject(IEnumerable<DataObject> dataObjects) { bool ok = true; foreach (DataObject o in dataObjects) ok &= AddObject(o); return ok; }
    public bool SaveObject(DataObject dataObject) => throw new NotSupportedException();
    public bool SaveObject(IEnumerable<DataObject> dataObjects) => throw new NotSupportedException();
    public bool DeleteObject(DataObject dataObject) => throw new NotSupportedException();
    public bool DeleteObject(IEnumerable<DataObject> dataObjects) => throw new NotSupportedException();
    public TObject FindObjectByKey<TObject>(object key) where TObject : DataObject => throw new NotSupportedException();
    public TObject FindObjectByKey<TObject>(object key, bool loadRelations = true) where TObject : DataObject => throw new NotSupportedException();
    public List<TObject> FindObjectsByKey<TObject>(IEnumerable<object> keys) where TObject : DataObject => throw new NotSupportedException();
    public TObject SelectObject<TObject>(WhereClause whereClause) where TObject : DataObject => throw new NotSupportedException();
    public List<TObject> SelectObjects<TObject>(WhereClause whereClause) where TObject : DataObject => throw new NotSupportedException();
    public List<TObject> SelectObjectsRaw<TObject>(string rawWhere) where TObject : DataObject => throw new NotSupportedException();
    public List<List<TObject>> MultipleSelectObjects<TObject>(IEnumerable<WhereClause> whereClauseBatch) where TObject : DataObject => throw new NotSupportedException();
    public List<TObject> SelectAllObjects<TObject>() where TObject : DataObject => throw new NotSupportedException();
    public int GetObjectCount<TObject>() where TObject : DataObject => throw new NotSupportedException();
    public int GetObjectCount<TObject>(string whereExpression) where TObject : DataObject => throw new NotSupportedException();
    public void RegisterDataObject(Type dataObjectType) { }
    public bool UpdateInCache<TObject>(object key) where TObject : DataObject => false;
    public bool UpdateObjsInCache<TObject>(IEnumerable<object> keys) where TObject : DataObject => false;
    public void FillObjectRelations(DataObject dataObject) { }
    public void FillObjectRelations(IEnumerable<DataObject> dataObjects) { }
    public string Escape(string rawInput) => rawInput;
    public bool ExecuteNonQuery(string rawQuery) => throw new NotSupportedException();
}
