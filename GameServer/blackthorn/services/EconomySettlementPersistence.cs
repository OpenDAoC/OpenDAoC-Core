using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Data.SQLite;
using System.Linq;
using System.Text;
using DOL.Database;
using DOL.Database.Connection;
using MySqlConnector;

namespace DOL.GS.Services;

/// <summary>Persists economy settlements on one connection, using the server's database configuration.</summary>
internal sealed class EconomySettlementPersistence
{
    private static readonly DOL.Logging.Logger Log = DOL.Logging.LoggerManager.Create(typeof(EconomySettlementPersistence));
    private static readonly Lazy<EconomySettlementPersistence> Live = new(() =>
    {
        var configuration = GameServer.Instance.Configuration;
        return new EconomySettlementPersistence(configuration.DBType, configuration.DBConnectionString);
    });

    private static readonly DataTableHandler SharedWallet = new(typeof(DbAccountXMoney));
    private static readonly DataTableHandler CharacterWallet = new(typeof(DbCoreCharacter));
    private static readonly DataTableHandler Inventory = new(typeof(DbInventoryItem));
    private static readonly DataTableHandler Mail = new(typeof(DBMail));
    private static readonly DataTableHandler CraftOrder = new(typeof(DbCraftOrder));
    private static readonly DataTableHandler Guild = new(typeof(DbGuild));
    private static readonly DataTableHandler ConsignmentMerchant = new(typeof(DbHouseConsignmentMerchant));

    private readonly Func<DbConnection> _createConnection;

    internal EconomySettlementPersistence(EConnectionType connectionType, string connectionString)
    {
        _createConnection = connectionType switch
        {
            EConnectionType.DATABASE_MYSQL => () => new MySqlConnection(connectionString),
            EConnectionType.DATABASE_SQLITE => () => new SQLiteConnection(connectionString),
            _ => throw new NotSupportedException("Economy settlement requires MySQL or SQLite persistence.")
        };
    }

    internal static bool TryWrite(IReadOnlyList<DataObject> updates, IReadOnlyList<DataObject> inserts)
        => GameServer.Database is SqlObjectDatabase && Live.Value.Write(updates, inserts);

    internal bool Write(IReadOnlyList<DataObject> updates, IReadOnlyList<DataObject> inserts)
    {
        try
        {
            using DbConnection connection = _createConnection();
            connection.Open();
            using DbTransaction transaction = connection.BeginTransaction();
            foreach (DataObject row in updates)
            {
                if (!WriteRow(connection, transaction, row, insert: false))
                    return false;
            }
            foreach (DataObject row in inserts)
            {
                if (!WriteRow(connection, transaction, row, insert: true))
                    return false;
            }
            transaction.Commit();
        }
        catch (Exception ex)
        {
            Log.Error("Economy settlement failed.", ex);
            return false;
        }

        foreach (DataObject row in updates)
            MarkPersisted(row);
        foreach (DataObject row in inserts)
            MarkPersisted(row);
        return true;
    }

    private static bool WriteRow(DbConnection connection, DbTransaction transaction, DataObject row, bool insert)
    {
        if (row == null || row.IsDeleted || row.IsDatabaseWriteProtected || row.IsPersisted == insert
            || (insert && !row.AllowAdd))
            return false;

        DataTableHandler table = row switch
        {
            DbAccountXMoney => SharedWallet,
            DbCoreCharacter => CharacterWallet,
            DbInventoryItem => Inventory,
            DBMail => Mail,
            DbCraftOrder => CraftOrder,
            DbGuild => Guild,
            DbHouseConsignmentMerchant => ConsignmentMerchant,
            _ => null
        };
        if (table?.PrimaryKey == null || table.UsesPreCaching || (insert && table.PrimaryKey.PrimaryKey.AutoIncrement))
            return false;

        using DbCommand command = connection.CreateCommand();
        command.Transaction = transaction;
        string Bind(object value)
        {
            DbParameter parameter = command.CreateParameter();
            parameter.ParameterName = $"@p{command.Parameters.Count}";
            parameter.Value = value ?? DBNull.Value;
            command.Parameters.Add(parameter);
            return parameter.ParameterName;
        }

        if (insert)
        {
            string columns = string.Join(",", table.FieldElementBindings.Select(binding => $"`{binding.ColumnName}`"));
            string values = string.Join(",", table.FieldElementBindings.Select(binding => Bind(binding.GetValue(row))));
            command.CommandText = $"INSERT INTO `{table.TableName}` ({columns}) VALUES ({values})";
        }
        else
        {
            List<ElementBinding> changes = row.GetDirtyBindings(table);
            if (changes.Count == 0)
                return true;

            string values = string.Join(",", changes.Select(binding => $"`{binding.ColumnName}`={Bind(binding.GetValue(row))}"));
            StringBuilder conditions = new($"`{table.PrimaryKey.ColumnName}`={Bind(table.PrimaryKey.GetValue(row))}");
            foreach (ElementBinding binding in changes)
            {
                if (binding == table.LastUpdatedBinding)
                    continue;
                if (!row.TryGetOriginalValue(binding, out object original))
                    return false;

                conditions.Append(" AND `").Append(binding.ColumnName).Append('`');
                if (original == null)
                    conditions.Append(" IS NULL");
                else
                    conditions.Append('=').Append(Bind(original));
            }
            command.CommandText = $"UPDATE `{table.TableName}` SET {values} WHERE {conditions}";
        }
        return command.ExecuteNonQuery() == 1;
    }

    private static void MarkPersisted(DataObject row)
    {
        row.IsPersisted = true;
        row.Dirty = false;
        row.TakeSnapshot();
    }
}
