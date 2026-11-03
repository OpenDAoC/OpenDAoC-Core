using System.Collections.Concurrent;
using System.Data;
using System.Reflection;
using System.Runtime.CompilerServices;
using DOL.Database;
using DOL.GS;
using DOL.GS.ServerProperties;

namespace Blackthorn.UnitTests;

[CollectionDefinition(CollectionName, DisableParallelization = true)]
public sealed class ExplorationStorageCollection
{
    public const string CollectionName = "Exploration storage";
}

[Collection(ExplorationStorageCollection.CollectionName)]
public sealed class ExplorationStorageServiceTests : IDisposable
{
    private static readonly TimeSpan FlushTimeout = TimeSpan.FromSeconds(30);
    private readonly GameServer? _previousServer = GameServer.Instance;
    private readonly bool _legacyWrite = Properties.EXPLORATION_LEGACY_WRITE_ENABLED;
    private readonly bool _normalizedWrite = Properties.EXPLORATION_NORMALIZED_WRITE_ENABLED;
    private readonly bool _normalizedRead = Properties.EXPLORATION_NORMALIZED_READ_ENABLED;
    private readonly RecordingDatabase _database = new();

    public ExplorationStorageServiceTests()
    {
        Properties.EXPLORATION_LEGACY_WRITE_ENABLED = true;
        Properties.EXPLORATION_NORMALIZED_WRITE_ENABLED = true;
        Properties.EXPLORATION_NORMALIZED_READ_ENABLED = false;
        var server = (GameServer)RuntimeHelpers.GetUninitializedObject(typeof(GameServer));
        typeof(GameServer).GetField("m_database", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(server, _database);
        GameServer.LoadTestDouble(server);
    }

    public void Dispose()
    {
        _database.Gate.Set();
        ExplorationStorageService.FlushPendingWrites(FlushTimeout);
        Properties.EXPLORATION_LEGACY_WRITE_ENABLED = _legacyWrite;
        Properties.EXPLORATION_NORMALIZED_WRITE_ENABLED = _normalizedWrite;
        Properties.EXPLORATION_NORMALIZED_READ_ENABLED = _normalizedRead;
        GameServer.LoadTestDouble(_previousServer!);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void TryMarkExplored_UpdatesExploreListWithoutDatabaseWorkOnCallingThread()
    {
        BTPlayer player = CreatePlayer();
        string key = UniqueKey();

        _database.Gate.Reset();
        _database.CallsOnThread(Environment.CurrentManagedThreadId, reset: true);
        Assert.True(ExplorationStorageService.TryMarkExplored(player, key, "mobexamine"));
        Assert.False(ExplorationStorageService.TryMarkExplored(player, key, "mobexamine"));

        Assert.Contains(key, player.ExploreList);
        Assert.Equal(0, _database.CallsOnThread(Environment.CurrentManagedThreadId, reset: false));

        _database.Gate.Set();
        Assert.True(ExplorationStorageService.FlushPendingWrites(FlushTimeout));
        Assert.Equal(1, _database.LegacyRows(player.DBCharacter.ObjectId, key));
        Assert.Equal(1, _database.CharacterRows(player.DBCharacter.ObjectId));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void LoadForPlayer_IncludesDiscoveriesNotYetWritten()
    {
        BTPlayer player = CreatePlayer();
        string key = UniqueKey();

        _database.Gate.Reset();
        Assert.True(ExplorationStorageService.TryMarkExplored(player, key, "mobexamine"));

        // Relog before the writer has stored the row: the reloaded set must still contain it.
        BTPlayer relogged = CreatePlayer(player.DBCharacter);
        var reloaded = new HashSet<string>(StringComparer.Ordinal);
        ExplorationStorageService.LoadForPlayer(relogged, reloaded);
        Assert.Contains(key, reloaded);

        relogged.ExploreList = reloaded;
        Assert.False(ExplorationStorageService.TryMarkExplored(relogged, key, "mobexamine"));

        _database.Gate.Set();
        Assert.True(ExplorationStorageService.FlushPendingWrites(FlushTimeout));
        Assert.Equal(1, _database.LegacyRows(player.DBCharacter.ObjectId, key));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void FailedNormalizedWrite_IsRetriedWithoutDuplicatingLegacyRow()
    {
        BTPlayer player = CreatePlayer();
        string key = UniqueKey();

        _database.FailCharacterInserts = 1;
        Assert.True(ExplorationStorageService.TryMarkExplored(player, key, "mobexamine"));
        Assert.True(ExplorationStorageService.FlushPendingWrites(FlushTimeout));

        Assert.Equal(1, _database.LegacyRows(player.DBCharacter.ObjectId, key));
        Assert.Equal(1, _database.CharacterRows(player.DBCharacter.ObjectId));
    }

    private static string UniqueKey() => "mobexamine_test_" + Guid.NewGuid().ToString("N");

    [Fact]
    [Trait("Category", "Unit")]
    public void AreaDiscovery_IsVisibleToRelogBeforeCharacterSave_AndWrittenInBackground()
    {
        BTPlayer player = CreatePlayer();
        string key = Guid.NewGuid().ToString(); // Areas use their persistent DbMob ID.
        _database.Gate.Reset();

        Assert.True(player.TryQueueExplorationForSave(key, "area"));
        Assert.False(player.TryQueueExplorationForSave(key, "area"));
        Assert.Equal(0, _database.CallsOnThread(Environment.CurrentManagedThreadId, reset: false));

        var reloaded = new HashSet<string>(StringComparer.Ordinal);
        ExplorationStorageService.LoadForPlayer(CreatePlayer(player.DBCharacter), reloaded);
        Assert.Contains(key, reloaded);

        _database.Gate.Set();
        Assert.True(ExplorationStorageService.FlushPendingWrites(FlushTimeout));
        Assert.Equal(1, _database.LegacyRows(player.DBCharacter.ObjectId, key));
        Assert.Equal(1, _database.CharacterRows(player.DBCharacter.ObjectId));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void AccountWideDiscoveryCoalescesAcrossCharactersWhileWriteIsPending()
    {
        BTPlayer first = CreatePlayer();
        BTPlayer second = CreatePlayer(new DbCoreCharacter
        {
            ObjectId = Guid.NewGuid().ToString(),
            AccountName = first.DBCharacter.AccountName
        });
        string key = UniqueKey();
        _database.Gate.Reset();

        Assert.True(ExplorationStorageService.TryMarkExplored(first, key, "zonetome", accountWide: true));
        Assert.True(ExplorationStorageService.TryMarkExplored(second, key, "zonetome", accountWide: true));

        _database.Gate.Set();
        Assert.True(ExplorationStorageService.FlushPendingWrites(FlushTimeout));
        Assert.Equal(1, _database.LegacyRows(first.DBCharacter.ObjectId, key));
        Assert.Equal(0, _database.LegacyRows(second.DBCharacter.ObjectId, key));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void AreaDiscovery_WithoutWritableStore_DoesNotMarkExplored()
    {
        Properties.EXPLORATION_LEGACY_WRITE_ENABLED = false;
        Properties.EXPLORATION_NORMALIZED_WRITE_ENABLED = false;
        BTPlayer player = CreatePlayer();
        string key = Guid.NewGuid().ToString();

        Assert.False(player.TryQueueExplorationForSave(key, "area"));
        Assert.DoesNotContain(key, player.ExploreList);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void AreaDiscovery_ReloadsFromNormalizedStoreAfterWriterDrains_WithoutRepeatCredit()
    {
        Properties.EXPLORATION_LEGACY_WRITE_ENABLED = false;
        Properties.EXPLORATION_NORMALIZED_READ_ENABLED = true;
        BTPlayer player = CreatePlayer();
        string key = Guid.NewGuid().ToString();
        Assert.True(player.TryQueueExplorationForSave(key, "area"));
        Assert.True(ExplorationStorageService.FlushPendingWrites(FlushTimeout));

        // The pending queue is empty: only the persisted rows can restore this discovery.
        BTPlayer relogged = CreatePlayer(player.DBCharacter);
        ExplorationStorageService.LoadForPlayer(relogged, relogged.ExploreList);
        Assert.Contains(key, relogged.ExploreList);
        Assert.False(relogged.TryQueueExplorationForSave(key, "area"));
        Assert.Equal(0, _database.LegacyRows(player.DBCharacter.ObjectId, key));
        Assert.Equal(1, _database.CharacterRows(player.DBCharacter.ObjectId));
    }

    private static BTPlayer CreatePlayer(DbCoreCharacter? character = null)
    {
        var player = (BTPlayer)RuntimeHelpers.GetUninitializedObject(typeof(BTPlayer));
        character ??= new DbCoreCharacter { ObjectId = Guid.NewGuid().ToString(), AccountName = "explore-" + Guid.NewGuid().ToString("N") };
        typeof(GamePlayer).GetField("m_dbCharacter", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(player, character);
        player.ExploreList = new HashSet<string>(StringComparer.Ordinal);
        return player;
    }

    private sealed class RecordingDatabase : IObjectDatabase
    {
        public readonly ManualResetEventSlim Gate = new(true);
        public int FailCharacterInserts;
        private readonly ConcurrentDictionary<int, int> _callsByThread = new();
        private readonly ConcurrentDictionary<string, uint> _entities = new(StringComparer.Ordinal);
        private readonly ConcurrentDictionary<string, int> _legacyRows = new(StringComparer.Ordinal);
        private readonly ConcurrentDictionary<string, int> _characterRows = new(StringComparer.Ordinal);
        private readonly ConcurrentDictionary<string, uint> _characterEntities = new(StringComparer.Ordinal);
        private int _nextEntityId;

        public int CallsOnThread(int threadId, bool reset)
        {
            if (reset)
                _callsByThread.TryRemove(threadId, out _);
            return _callsByThread.TryGetValue(threadId, out int calls) ? calls : 0;
        }

        public int LegacyRows(string characterId, string key) => _legacyRows.TryGetValue(characterId + "|" + key, out int n) ? n : 0;
        public int CharacterRows(string characterId) => _characterRows.TryGetValue(characterId.Replace("-", ""), out int n) ? n : 0;

        private void Call()
        {
            _callsByThread.AddOrUpdate(Environment.CurrentManagedThreadId, 1, (_, n) => n + 1);
            Gate.Wait();
        }

        private static object Param(IEnumerable<QueryParameter> parameters, string name)
        {
            foreach (QueryParameter parameter in parameters)
                if (parameter.Name == name)
                    return parameter.Value;
            throw new InvalidOperationException(name);
        }

        public bool AddObject(DataObject dataObject)
        {
            Call();
            if (dataObject is DBPlayerExplored row)
                _legacyRows.AddOrUpdate(row.PlayerID + "|" + row.EntityID, 1, (_, n) => n + 1);
            return true;
        }

        public bool ExecuteNonQuery(string rawQuery, IEnumerable<QueryParameter> parameters)
        {
            Call();
            if (rawQuery.Contains("INTO exploration_entity", StringComparison.Ordinal))
                return _entities.TryAdd((string)Param(parameters, "@entityKey"), (uint)Interlocked.Increment(ref _nextEntityId));
            if (rawQuery.Contains("INTO character_explored", StringComparison.Ordinal))
            {
                if (Interlocked.Decrement(ref FailCharacterInserts) >= 0)
                    return false; // simulated outage: no row, and the existence check finds none
                _characterRows.AddOrUpdate(((string)Param(parameters, "@characterId")).Replace("-", ""), 1, (_, n) => n + 1);
                _characterEntities.TryAdd((string)Param(parameters, "@characterId") + "|" + Param(parameters, "@entityId"), (uint)Param(parameters, "@entityId"));
                return true;
            }
            return true;
        }

        public void ExecuteReader(string rawQuery, IEnumerable<QueryParameter>? parameters, Action<IDataReader> read)
        {
            Call();
            var table = new DataTable();
            if (rawQuery.Contains("INNER JOIN exploration_entity", StringComparison.Ordinal))
            {
                table.Columns.Add("entity_key", typeof(string));
                string characterId = (string)Param(parameters!, "@characterId");
                foreach (KeyValuePair<string, uint> entity in _entities)
                    if (_characterEntities.ContainsKey(characterId + "|" + entity.Value))
                        table.Rows.Add(entity.Key);
                using IDataReader loaded = table.CreateDataReader();
                read(loaded);
                return;
            }
            table.Columns.Add("entity_id", typeof(uint));
            table.Columns.Add("entity_key", typeof(string));
            if (rawQuery.Contains("SELECT entity_id, entity_key", StringComparison.Ordinal))
            {
                foreach (KeyValuePair<string, uint> entity in _entities)
                    table.Rows.Add(entity.Value, entity.Key);
            }
            else if (rawQuery.Contains("SELECT entity_id FROM exploration_entity", StringComparison.Ordinal)
                && _entities.TryGetValue((string)Param(parameters!, "@entityKey"), out uint id))
            {
                table.Rows.Add(id, null);
            }
            using IDataReader reader = table.CreateDataReader();
            read(reader);
        }

        public List<TObject> SelectObjects<TObject>(WhereClause whereClause) where TObject : DataObject
        {
            // Login reads are not gated, so a relog can load while discovery writes are held back.
            return new List<TObject>();
        }

        public bool AddObject(IEnumerable<DataObject> dataObjects) => throw new NotSupportedException();
        public bool SaveObject(DataObject dataObject) => throw new NotSupportedException();
        public bool SaveObject(IEnumerable<DataObject> dataObjects) => throw new NotSupportedException();
        public bool DeleteObject(DataObject dataObject) => throw new NotSupportedException();
        public bool DeleteObject(IEnumerable<DataObject> dataObjects) => throw new NotSupportedException();
        public TObject FindObjectByKey<TObject>(object key) where TObject : DataObject => throw new NotSupportedException();
        public TObject FindObjectByKey<TObject>(object key, bool loadRelations = true) where TObject : DataObject => throw new NotSupportedException();
        public List<TObject> FindObjectsByKey<TObject>(IEnumerable<object> keys) where TObject : DataObject => throw new NotSupportedException();
        public TObject SelectObject<TObject>(WhereClause whereClause) where TObject : DataObject => throw new NotSupportedException();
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
}
