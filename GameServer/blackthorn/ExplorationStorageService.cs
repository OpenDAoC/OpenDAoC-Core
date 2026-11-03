using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Data;
using System.Threading;
using DOL.Database;
using DOL.Events;
using DOL.GS.ServerProperties;

namespace DOL.GS
{
    /// <summary>
    /// Cutover boundary between player_explored and the normalized exploration tables.
    /// Entity identifiers are loaded in bulk and reused for all discovery writes.
    /// Discoveries update the in-memory ExploreList immediately; their rows are written by a
    /// background writer so the game loop never waits on database round trips.
    /// </summary>
    public static class ExplorationStorageService
    {
        private static readonly Logging.Logger Log = Logging.LoggerManager.Create(typeof(ExplorationStorageService));
        private static readonly object EntityCacheLoadLock = new();
        private static readonly object EntityCreateLock = new();
        private static ConcurrentDictionary<string, uint> _entityIds = new(StringComparer.Ordinal);
        private static int _entityCacheLoaded;

        // Background discovery writer. Unpersisted holds every accepted discovery until its rows are
        // written, so a character that relogs before the writer catches up still loads it.
        private const int MaxWriteAttempts = 60;
        private const int RetryDelayMs = 5_000;
        private static readonly ConcurrentQueue<PendingDiscovery> PendingWrites = new();
        // Keep only one pending row for a character/account and entity. Account-wide
        // discoveries can be reported by several characters before the writer catches up.
        private static readonly ConcurrentDictionary<PendingDiscoveryKey, PendingDiscovery> Unpersisted = new();
        private static readonly AutoResetEvent WriterSignal = new(false);
        private static readonly object WriterLifecycleLock = new();
        private static Thread _writerThread;
        private static volatile bool _writerStopped;

        private sealed class PendingDiscovery
        {
            public string CharacterId;
            public string AccountName; // set only for account-wide discoveries
            public string EntityKey;
            public string SourceType;
            public DateTime DiscoveredAtUtc;
            public bool LegacyWritten;
            public bool NormalizedWritten;
            public int Attempts;
        }

        private readonly record struct PendingDiscoveryKey(string CharacterId, string AccountName, string EntityKey);

        private static PendingDiscoveryKey GetPendingKey(PendingDiscovery pending)
        {
            // Account-wide rows are unique by account and entity, not by the character
            // that happened to discover them. CharacterId remains on the value because
            // the legacy row still records the discovering character.
            return new PendingDiscoveryKey(
                pending.AccountName == null ? pending.CharacterId : null,
                pending.AccountName,
                pending.EntityKey);
        }

        private const string NormalizedLoadSql = @"
SELECT e.entity_key
FROM character_explored ce
INNER JOIN exploration_entity e ON e.entity_id = ce.entity_id
WHERE ce.character_id = UNHEX(REPLACE(@characterId, '-', ''))
UNION ALL
SELECT e.entity_key
FROM account_explored ae
INNER JOIN exploration_entity e ON e.entity_id = ae.entity_id
WHERE ae.account_name = @accountName;";

        private const string NormalizedAccountLoadSql = @"
SELECT e.entity_key
FROM account_explored ae
INNER JOIN exploration_entity e ON e.entity_id = ae.entity_id
WHERE ae.account_name = @accountName;";

        [GameServerStartedEvent]
        public static void OnServerStarted(DOLEvent e, object sender, EventArgs args)
        {
            if (!Properties.EXPLORATION_LEGACY_WRITE_ENABLED && !Properties.EXPLORATION_NORMALIZED_WRITE_ENABLED)
            {
                Log.Error("Both exploration write stores are disabled; new discoveries cannot be persisted.");
            }

            if (Properties.EXPLORATION_NORMALIZED_WRITE_ENABLED)
            {
                TryWarmEntityCache();
            }
        }

        public static bool TryMarkExplored(BTPlayer player, string entityKey, string sourceType, bool accountWide = false)
        {
            if (player == null || string.IsNullOrWhiteSpace(entityKey) || entityKey.Length > 255)
            {
                return false;
            }

            DbCoreCharacter character = player.DBCharacter;
            if (character == null)
            {
                return false;
            }

            player.ExploreList ??= new HashSet<string>(StringComparer.Ordinal);
            lock (player.ExploreList)
            {
                if (player.ExploreList.Contains(entityKey) || !CanPersist(character.ObjectId))
                {
                    return false;
                }

                if (_writerStopped)
                {
                    // Server shutdown has drained the writer; persist inline as before.
                    if (!PersistDiscovery(player, entityKey, sourceType, accountWide, DateTime.UtcNow))
                    {
                        return false;
                    }
                }
                else
                {
                    EnqueueWrite(new PendingDiscovery
                    {
                        CharacterId = character.ObjectId,
                        AccountName = accountWide ? character.AccountName : null,
                        EntityKey = entityKey,
                        SourceType = sourceType ?? string.Empty,
                        DiscoveredAtUtc = DateTime.UtcNow
                    });
                }

                player.ExploreList.Add(entityKey);
            }

            player.OnExplorationChanged();
            return true;
        }

        /// <summary>
        /// Mirrors the failures of PersistDiscovery that do not depend on the database, so a
        /// discovery that could never be stored is still rejected up front.
        /// </summary>
        private static bool CanPersist(string characterId)
        {
            if (!Properties.EXPLORATION_LEGACY_WRITE_ENABLED && !Properties.EXPLORATION_NORMALIZED_WRITE_ENABLED)
            {
                return false;
            }

            if (Properties.EXPLORATION_NORMALIZED_WRITE_ENABLED && !Guid.TryParse(characterId, out _))
            {
                Log.Error($"Cannot persist normalized exploration for invalid character UUID {characterId}.");
                return false;
            }

            return true;
        }

        /// <summary>
        /// Wakes the writer so queued and retrying discoveries are written now (logout, linkdeath, saves).
        /// </summary>
        public static void RequestFlush()
        {
            if (!Unpersisted.IsEmpty)
            {
                WriterSignal.Set();
            }
        }

        /// <summary>
        /// Wakes the writer and waits until every accepted discovery is written or the timeout passes.
        /// </summary>
        public static bool FlushPendingWrites(TimeSpan timeout)
        {
            long deadline = Environment.TickCount64 + (long)timeout.TotalMilliseconds;
            while (!Unpersisted.IsEmpty)
            {
                if (Environment.TickCount64 >= deadline)
                {
                    return false;
                }

                WriterSignal.Set();
                Thread.Sleep(1);
            }

            return true;
        }

        /// <summary>
        /// Called after players are saved during server shutdown. Later discoveries persist inline.
        /// </summary>
        public static void ShutdownWriter(TimeSpan timeout)
        {
            Thread writer;
            lock (WriterLifecycleLock)
            {
                _writerStopped = true;
                writer = _writerThread;
            }

            if (writer != null)
            {
                WriterSignal.Set();
                if (!writer.Join(timeout))
                {
                    Log.Error($"Exploration writer did not stop within {timeout.TotalSeconds:N0}s; {Unpersisted.Count} discoveries may be lost.");
                    return;
                }
            }

            // Anything enqueued while the writer was exiting gets one final inline attempt.
            DrainOnce(retry: null);
        }

        private static void EnqueueWrite(PendingDiscovery pending)
        {
            if (!Unpersisted.TryAdd(GetPendingKey(pending), pending))
                return;

            PendingWrites.Enqueue(pending);
            EnsureWriterStarted();
            WriterSignal.Set();
        }

        private static void EnsureWriterStarted()
        {
            if (Volatile.Read(ref _writerThread) != null)
            {
                return;
            }

            lock (WriterLifecycleLock)
            {
                if (_writerThread != null || _writerStopped)
                {
                    return;
                }

                var thread = new Thread(WriterLoop)
                {
                    Name = "ExplorationWriter",
                    IsBackground = true
                };
                thread.Start();
                Volatile.Write(ref _writerThread, thread);
            }
        }

        private static void WriterLoop()
        {
            var retry = new List<PendingDiscovery>();
            while (true)
            {
                bool stopping = _writerStopped;
                DrainOnce(stopping ? null : retry);
                if (stopping)
                {
                    return;
                }

                if (retry.Count == 0)
                {
                    WriterSignal.WaitOne();
                    continue;
                }

                // A failed write is retried after a delay, or sooner when a flush is requested.
                WriterSignal.WaitOne(RetryDelayMs);
                for (int i = 0; i < retry.Count; i++)
                {
                    PendingWrites.Enqueue(retry[i]);
                }

                retry.Clear();
            }
        }

        /// <summary>
        /// Writes everything queued, in order. Failures go to <paramref name="retry"/>; with no retry
        /// list (shutdown) this is the last attempt.
        /// </summary>
        private static void DrainOnce(List<PendingDiscovery> retry)
        {
            while (PendingWrites.TryDequeue(out PendingDiscovery pending))
            {
                bool written;
                try
                {
                    written = TryPersistPending(pending);
                }
                catch (Exception exception)
                {
                    Log.Error($"Exploration write failed for entity '{pending.EntityKey}'.", exception);
                    written = false;
                }

                if (written)
                {
                    Unpersisted.TryRemove(GetPendingKey(pending), out _);
                }
                else if (retry == null || ++pending.Attempts >= MaxWriteAttempts)
                {
                    Unpersisted.TryRemove(GetPendingKey(pending), out _);
                    Log.Error($"Giving up on exploration '{pending.EntityKey}' for character {pending.CharacterId}; it stays explored only until relog.");
                }
                else
                {
                    retry.Add(pending);
                }
            }
        }

        private static bool TryPersistPending(PendingDiscovery pending)
        {
            // Each store is tracked separately so a retry never duplicates a legacy row.
            bool success = true;
            if (Properties.EXPLORATION_LEGACY_WRITE_ENABLED && !pending.LegacyWritten)
            {
                pending.LegacyWritten = GameServer.Database.AddObject(CreateLegacyRow(
                    pending.CharacterId, pending.AccountName, pending.EntityKey, pending.SourceType, pending.DiscoveredAtUtc));
                success &= pending.LegacyWritten;
            }

            if (Properties.EXPLORATION_NORMALIZED_WRITE_ENABLED && !pending.NormalizedWritten)
            {
                pending.NormalizedWritten = TryWriteNormalized(
                    pending.CharacterId,
                    pending.AccountName,
                    pending.EntityKey,
                    SourceTypeToId(pending.SourceType),
                    pending.DiscoveredAtUtc);
                success &= pending.NormalizedWritten;
            }

            return success;
        }

        private static void MergeUnpersisted(string characterId, string accountName, HashSet<string> destination)
        {
            if (Unpersisted.IsEmpty)
            {
                return;
            }

            foreach (KeyValuePair<PendingDiscoveryKey, PendingDiscovery> entry in Unpersisted)
            {
                PendingDiscovery pending = entry.Value;
                bool matches = pending.AccountName != null
                    ? string.Equals(pending.AccountName, accountName, StringComparison.Ordinal)
                    : characterId != null && string.Equals(pending.CharacterId, characterId, StringComparison.Ordinal);
                if (matches)
                {
                    destination.Add(pending.EntityKey);
                }
            }
        }

        private static DBPlayerExplored CreateLegacyRow(
            string characterId,
            string accountName,
            string entityKey,
            string sourceType,
            DateTime discoveredAtUtc)
        {
            return new DBPlayerExplored
            {
                PlayerID = characterId,
                EntityID = entityKey,
                Type = sourceType ?? string.Empty,
                Date = discoveredAtUtc,
                AccountName = accountName,
                Dirty = true
            };
        }

        public static bool PersistDiscovery(
            BTPlayer player,
            string entityKey,
            string sourceType,
            bool accountWide,
            DateTime discoveredAtUtc)
        {
            if (player?.DBCharacter == null || string.IsNullOrWhiteSpace(entityKey) || entityKey.Length > 255)
            {
                return false;
            }

            bool hasWriteStore = false;
            bool success = true;

            if (Properties.EXPLORATION_LEGACY_WRITE_ENABLED)
            {
                hasWriteStore = true;
                success &= GameServer.Database.AddObject(CreateLegacyRow(
                    player.DBCharacter.ObjectId,
                    accountWide ? player.DBCharacter.AccountName : null,
                    entityKey,
                    sourceType,
                    discoveredAtUtc));
            }

            if (Properties.EXPLORATION_NORMALIZED_WRITE_ENABLED)
            {
                hasWriteStore = true;
                success &= TryWriteNormalized(
                    player.DBCharacter.ObjectId,
                    accountWide ? player.DBCharacter.AccountName : null,
                    entityKey,
                    SourceTypeToId(sourceType),
                    discoveredAtUtc);
            }

            return hasWriteStore && success;
        }

        private static bool TryWriteNormalized(
            string characterId,
            string accountName,
            string entityKey,
            byte sourceType,
            DateTime discoveredAtUtc)
        {
            try
            {
                return WriteNormalized(characterId, accountName, entityKey, sourceType, discoveredAtUtc);
            }
            catch (Exception exception)
            {
                Log.Error($"Normalized exploration write failed for entity '{entityKey}'.", exception);
                return false;
            }
        }

        public static void LoadForPlayer(BTPlayer player, HashSet<string> destination)
        {
            if (player?.DBCharacter == null || destination == null)
            {
                return;
            }

            // Merged before the read: a discovery still queued now is included here, and one
            // written after this point is already in the rows read below.
            MergeUnpersisted(player.DBCharacter.ObjectId, player.DBCharacter.AccountName, destination);

            if (!Properties.EXPLORATION_NORMALIZED_READ_ENABLED)
            {
                LoadLegacy(player, destination);
                return;
            }

            if (!Guid.TryParse(player.DBCharacter.ObjectId, out _))
            {
                Log.Error($"Cannot load normalized exploration for invalid character UUID {player.DBCharacter.ObjectId}.");
                return;
            }

            var parameters = new[]
            {
                new QueryParameter("@characterId", player.DBCharacter.ObjectId),
                new QueryParameter("@accountName", player.DBCharacter.AccountName)
            };
            GameServer.Database.ExecuteReader(NormalizedLoadSql, parameters, reader => AddEntityKeys(reader, destination));
        }

        public static HashSet<string> LoadForAccount(string accountName)
        {
            var result = new HashSet<string>(StringComparer.Ordinal);
            if (string.IsNullOrWhiteSpace(accountName))
            {
                return result;
            }

            MergeUnpersisted(characterId: null, accountName, result);

            if (!Properties.EXPLORATION_NORMALIZED_READ_ENABLED)
            {
                IList<DBPlayerExplored> legacyRows = GameServer.Database.SelectObjects<DBPlayerExplored>(
                    DB.Column(nameof(DBPlayerExplored.AccountName)).IsEqualTo(accountName));
                AddLegacyKeys(legacyRows, result);
                return result;
            }

            GameServer.Database.ExecuteReader(
                NormalizedAccountLoadSql,
                new[] { new QueryParameter("@accountName", accountName) },
                reader => AddEntityKeys(reader, result));
            return result;
        }

        private static void LoadLegacy(BTPlayer player, HashSet<string> destination)
        {
            IList<DBPlayerExplored> characterRows = GameServer.Database.SelectObjects<DBPlayerExplored>(
                DB.Column(nameof(DBPlayerExplored.PlayerID)).IsEqualTo(player.DBCharacter.ObjectId));
            AddLegacyKeys(characterRows, destination);

            IList<DBPlayerExplored> accountRows = GameServer.Database.SelectObjects<DBPlayerExplored>(
                DB.Column(nameof(DBPlayerExplored.AccountName)).IsEqualTo(player.DBCharacter.AccountName));
            AddLegacyKeys(accountRows, destination);
        }

        private static void AddLegacyKeys(IList<DBPlayerExplored> rows, HashSet<string> destination)
        {
            for (int i = 0; i < rows.Count; i++)
            {
                string key = rows[i]?.EntityID;
                if (!string.IsNullOrEmpty(key))
                {
                    destination.Add(key);
                }
            }
        }

        private static void AddEntityKeys(IDataReader reader, HashSet<string> destination)
        {
            while (reader.Read())
            {
                if (!reader.IsDBNull(0))
                {
                    destination.Add(reader.GetString(0));
                }
            }
        }

        private static bool WriteNormalized(
            string characterId,
            string accountName,
            string entityKey,
            byte sourceType,
            DateTime discoveredAtUtc)
        {
            if (!Guid.TryParse(characterId, out _))
            {
                Log.Error($"Cannot persist normalized exploration for invalid character UUID {characterId}.");
                return false;
            }

            if (!TryResolveEntityId(entityKey, out uint entityId))
            {
                return false;
            }

            if (!string.IsNullOrEmpty(accountName))
            {
                const string insertAccount = @"
INSERT IGNORE INTO account_explored (account_name, entity_id, explored_at, source_type)
VALUES (@accountName, @entityId, @exploredAt, @sourceType);";
                var parameters = new[]
                {
                    new QueryParameter("@accountName", accountName),
                    new QueryParameter("@entityId", entityId),
                    new QueryParameter("@exploredAt", discoveredAtUtc),
                    new QueryParameter("@sourceType", sourceType)
                };
                return ExecuteIdempotentInsert(
                    insertAccount,
                    parameters,
                    "SELECT 1 FROM account_explored WHERE account_name = @accountName AND entity_id = @entityId LIMIT 1;");
            }

            const string insertCharacter = @"
INSERT IGNORE INTO character_explored (character_id, entity_id, explored_at, source_type)
VALUES (UNHEX(REPLACE(@characterId, '-', '')), @entityId, @exploredAt, @sourceType);";
            var characterParameters = new[]
            {
                new QueryParameter("@characterId", characterId),
                new QueryParameter("@entityId", entityId),
                new QueryParameter("@exploredAt", discoveredAtUtc),
                new QueryParameter("@sourceType", sourceType)
            };
            return ExecuteIdempotentInsert(
                insertCharacter,
                characterParameters,
                "SELECT 1 FROM character_explored WHERE character_id = UNHEX(REPLACE(@characterId, '-', '')) AND entity_id = @entityId LIMIT 1;");
        }

        private static bool ExecuteIdempotentInsert(
            string insertSql,
            QueryParameter[] parameters,
            string existenceSql)
        {
            if (GameServer.Database.ExecuteNonQuery(insertSql, parameters))
            {
                return true;
            }

            bool exists = false;
            GameServer.Database.ExecuteReader(existenceSql, parameters, reader => exists = reader.Read());
            return exists;
        }

        private static bool TryResolveEntityId(string entityKey, out uint entityId)
        {
            EnsureEntityCacheLoaded();
            if (_entityIds.TryGetValue(entityKey, out entityId))
            {
                return true;
            }

            lock (EntityCreateLock)
            {
                if (_entityIds.TryGetValue(entityKey, out entityId))
                {
                    return true;
                }

                GameServer.Database.ExecuteNonQuery(
                    "INSERT IGNORE INTO exploration_entity (entity_key) VALUES (@entityKey);",
                    new[] { new QueryParameter("@entityKey", entityKey) });

                uint resolvedEntityId = 0;
                GameServer.Database.ExecuteReader(
                    "SELECT entity_id FROM exploration_entity WHERE entity_key = @entityKey LIMIT 1;",
                    new[] { new QueryParameter("@entityKey", entityKey) },
                    reader =>
                    {
                        if (reader.Read())
                        {
                            resolvedEntityId = Convert.ToUInt32(reader.GetValue(0));
                        }
                    });

                if (resolvedEntityId == 0)
                {
                    Log.Error($"Failed to resolve normalized exploration entity '{entityKey}'.");
                    return false;
                }

                entityId = resolvedEntityId;
                _entityIds[entityKey] = entityId;
                return true;
            }
        }

        private static void EnsureEntityCacheLoaded()
        {
            if (Volatile.Read(ref _entityCacheLoaded) != 0)
            {
                return;
            }

            lock (EntityCacheLoadLock)
            {
                if (_entityCacheLoaded != 0)
                {
                    return;
                }

                var loaded = new ConcurrentDictionary<string, uint>(StringComparer.Ordinal);
                GameServer.Database.ExecuteReader(
                    "SELECT entity_id, entity_key FROM exploration_entity;",
                    null,
                    reader =>
                    {
                        while (reader.Read())
                        {
                            loaded[reader.GetString(1)] = Convert.ToUInt32(reader.GetValue(0));
                        }
                    });

                _entityIds = loaded;
                Volatile.Write(ref _entityCacheLoaded, 1);
                Log.Info($"Loaded {_entityIds.Count:N0} normalized exploration entities.");
            }
        }

        private static void TryWarmEntityCache()
        {
            try
            {
                EnsureEntityCacheLoaded();
            }
            catch (Exception exception)
            {
                Log.Error("Unable to warm the normalized exploration entity cache. Verify that migration preparation has run.", exception);
            }
        }

        private static byte SourceTypeToId(string sourceType)
        {
            return sourceType switch
            {
                "area" => 1,
                "teleport" => 2,
                "zonetome" => 3,
                "mobexamine" => 4,
                "namedkill" => 5,
                "capital_visit" => 6,
                "first_free_teleport" => 7,
                "dungeonzone" => 8,
                "npcnear" => 9,
                "namedzonetome" => 10,
                _ => byte.MaxValue
            };
        }
    }
}
