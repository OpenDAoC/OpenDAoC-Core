using System;
using System.Data.Common;
using System.Data.SQLite;
using DOL.Database;
using DOL.Database.Connection;
using MySqlConnector;

namespace DOL.GS.Services
{
    internal interface IFeatureFlagPersistence
    {
        bool TrySave(DbFeatureFlag flag, int expectedRevision, DataObject grant = null, bool remove = false);
    }

    /// <summary>Owns the SQL transaction for feature-flag configuration and grant changes.</summary>
    internal sealed class FeatureFlagPersistence : IFeatureFlagPersistence
    {
        private readonly Func<DbConnection> _createConnection;

        internal FeatureFlagPersistence(EConnectionType connectionType, string connectionString)
        {
            _createConnection = connectionType switch
            {
                EConnectionType.DATABASE_MYSQL => () => new MySqlConnection(connectionString),
                EConnectionType.DATABASE_SQLITE => () => new SQLiteConnection(connectionString),
                _ => throw new NotSupportedException("Feature flags require MySQL or SQLite persistence.")
            };
        }

        public bool TrySave(DbFeatureFlag flag, int expectedRevision, DataObject grant = null, bool remove = false)
        {
            if (flag == null || flag.IsDatabaseWriteProtected || flag.Revision != checked(expectedRevision + 1))
                throw new ArgumentException("A writable flag with the next revision is required.", nameof(flag));
            if (grant != null && (grant.IsDatabaseWriteProtected ||
                !(grant is DbFeatureFlagAccount account && account.FlagKey == flag.Key ||
                  grant is DbFeatureFlagCharacter character && character.FlagKey == flag.Key)))
                throw new ArgumentException("The grant must belong to the flag.", nameof(grant));

            using DbConnection connection = _createConnection();
            connection.Open();
            using DbTransaction transaction = connection.BeginTransaction();
            DateTime updated = DateTime.UtcNow;
            using (DbCommand update = connection.CreateCommand())
            {
                update.Transaction = transaction;
                update.CommandText = "UPDATE `FeatureFlag` SET `IsActive` = @active, `Description` = @description, " +
                    "`MinPrivLevel` = @privilege, `Revision` = @next, `LastTimeRowUpdated` = @updated " +
                    "WHERE `Key` = @key AND `Revision` = @expected";
                AddParameter(update, "@active", flag.IsActive);
                AddParameter(update, "@description", flag.Description);
                AddParameter(update, "@privilege", flag.MinPrivLevel);
                AddParameter(update, "@next", flag.Revision);
                AddParameter(update, "@updated", updated);
                AddParameter(update, "@key", flag.Key);
                AddParameter(update, "@expected", expectedRevision);
                if (update.ExecuteNonQuery() != 1)
                {
                    transaction.Rollback();
                    return false;
                }
            }

            if (grant != null)
            {
                bool accountGrant = grant is DbFeatureFlagAccount;
                string table = accountGrant ? "FeatureFlagAccount" : "FeatureFlagCharacter";
                string targetColumn = accountGrant ? "AccountName" : "CharacterId";
                string target = accountGrant ? ((DbFeatureFlagAccount)grant).AccountName : ((DbFeatureFlagCharacter)grant).CharacterId;
                using DbCommand command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = remove
                    ? $"DELETE FROM `{table}` WHERE `FlagKey` = @key AND `{targetColumn}` = @target"
                    : $"INSERT INTO `{table}` (`{table}_ID`, `FlagKey`, `{targetColumn}`, `LastTimeRowUpdated`) " +
                        "VALUES (@id, @key, @target, @updated)";
                AddParameter(command, "@key", flag.Key);
                AddParameter(command, "@target", target);
                if (!remove)
                {
                    AddParameter(command, "@id", grant.ObjectId);
                    AddParameter(command, "@updated", updated);
                }
                if (command.ExecuteNonQuery() != 1)
                    throw new InvalidOperationException("Feature flag grant mutation did not affect exactly one row.");
            }

            // An uncommitted transaction rolls back both statements when disposed.
            transaction.Commit();
            flag.LastTimeRowUpdated = updated;
            flag.Dirty = false;
            flag.IsPersisted = true;
            flag.TakeSnapshot();
            if (grant != null)
            {
                grant.LastTimeRowUpdated = updated;
                grant.Dirty = false;
                grant.IsPersisted = !remove;
                grant.IsDeleted = remove;
                grant.TakeSnapshot();
            }
            return true;
        }

        private static void AddParameter(DbCommand command, string name, object value)
        {
            DbParameter parameter = command.CreateParameter();
            parameter.ParameterName = name;
            parameter.Value = value ?? DBNull.Value;
            command.Parameters.Add(parameter);
        }
    }
}
