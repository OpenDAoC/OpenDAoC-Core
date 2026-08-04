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
    /// </summary>
    public static class ExplorationStorageService
    {
        private static readonly Logging.Logger Log = Logging.LoggerManager.Create(typeof(ExplorationStorageService));
        private static readonly object EntityCacheLoadLock = new();
        private static readonly object EntityCreateLock = new();
        private static ConcurrentDictionary<string, uint> _entityIds = new(StringComparer.Ordinal);
        private static int _entityCacheLoaded;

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

            player.ExploreList ??= new HashSet<string>(StringComparer.Ordinal);
            lock (player.ExploreList)
            {
                if (player.ExploreList.Contains(entityKey))
                {
                    return false;
                }

                if (!PersistDiscovery(player, entityKey, sourceType, accountWide, DateTime.UtcNow))
                {
                    return false;
                }

                player.ExploreList.Add(entityKey);
            }

            player.OnExplorationChanged();
            return true;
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
                var legacy = new DBPlayerExplored
                {
                    PlayerID = player.DBCharacter.ObjectId,
                    EntityID = entityKey,
                    Type = sourceType ?? string.Empty,
                    Date = discoveredAtUtc,
                    AccountName = accountWide ? player.DBCharacter.AccountName : null,
                    Dirty = true
                };
                success &= GameServer.Database.AddObject(legacy);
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
