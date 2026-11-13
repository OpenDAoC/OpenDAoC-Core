using System;
using System.Buffers;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using DOL.Database.Attributes;
using DOL.Database.Connection;
using DOL.Database.Diagnostics;
using DOL.Database.UniqueID;
using DOL.Timing;

namespace DOL.Database
{
    /// <summary>
    /// Abstract Base Class for SQL based Database Connector
    /// </summary>
    public abstract class SqlObjectDatabase : ObjectDatabase
    {
        private static readonly Lock _lock = new();
        private static ConcurrentDictionary<Type, Func<DataObject>> _dataObjectConstructorCache = new();
        private static readonly JsonSerializerOptions s_jsonOptions = CreateJsonSerializerOptions();

        /// <summary>
        /// Create a new instance of <see cref="SqlObjectDatabase"/>
        /// </summary>
        /// <param name="ConnectionString">Database Connection String</param>
        protected SqlObjectDatabase(string ConnectionString) : base(ConnectionString) { }

        #region ObjectDatabase Base Implementation for SQL
        /// <summary>
        /// Register Data Object Type if not already Registered
        /// </summary>
        /// <param name="dataObjectType">DataObject Type</param>
        public override void RegisterDataObject(Type dataObjectType)
        {
            var tableName = AttributeUtil.GetTableOrViewName(dataObjectType);
            var isView = AttributeUtil.GetViewName(dataObjectType) != null;
            var viewAs = AttributeUtil.GetViewAs(dataObjectType);

            DataTableHandler existingHandler;
            if (TableDatasets.TryGetValue(tableName, out existingHandler))
            {
                if (dataObjectType != existingHandler.ObjectType)
                    throw new DatabaseException(string.Format("Table Handler Duplicate for Type: {2}, Table Name '{0}' Already Registered with Type : {1}", tableName, existingHandler.ObjectType, dataObjectType));

                return;
            }

            var dataTableHandler = new DataTableHandler(dataObjectType);

            try
            {
                if (isView)
                {
                    if (!string.IsNullOrEmpty(viewAs))
                    {
                        ExecuteNonQueryImpl(string.Format("DROP VIEW IF EXISTS `{0}`", tableName));
                        ExecuteNonQueryImpl(string.Format("CREATE VIEW `{0}` AS {1}", tableName, string.Format(viewAs, string.Format("`{0}`", AttributeUtil.GetTableName(dataObjectType)))));
                    }
                }
                else
                {
                    CheckOrCreateTableImpl(dataTableHandler);
                }

                lock (_lock)
                {
                    TableDatasets.Add(tableName, dataTableHandler);
                }

                // Init PreCache
                if (dataTableHandler.UsesPreCaching)
                {
                    var primary = dataTableHandler.PrimaryKeys.Single();
                    var objects = MultipleSelectObjectsImpl(dataTableHandler, new [] { WhereClause.Empty }).First();

                    foreach (var obj in objects)
                        dataTableHandler.SetPreCachedObject(primary.GetValue(obj), obj);
                }
            }
            catch (Exception e)
            {
                if (log.IsErrorEnabled)
                    log.ErrorFormat("RegisterDataObject: Error While Registering Table \"{0}\"\n{1}", tableName, e);
            }
        }

        /// <summary>
        /// Escape wrong characters from string for Database Insertion
        /// </summary>
        /// <param name="rawInput">String to Escape</param>
        /// <returns>Escaped String</returns>
        public override string Escape(string rawInput)
        {
            rawInput = rawInput.Replace("\\", "\\\\");
            rawInput = rawInput.Replace("\"", "\\\"");
            rawInput = rawInput.Replace("'", "\\'");
            return rawInput.Replace("’", "\\’");
        }
        #endregion

        /// <summary>
        /// Inserts two new rows in one transaction and statement. Both must belong to the same
        /// registered, relation-free table with non-generated primary keys. Object state and
        /// pre-cache entries are published only after commit, so a rejected pair stays unpersisted.
        /// </summary>
        public bool AddObjectsAtomically(DataObject first, DataObject second)
            => WriteRowAndPair(null, first, second);

        /// <summary>
        /// Saves one existing row and inserts a new pair in a single transaction. Only the
        /// supplied row's mapped fields are saved; its related objects are not persisted.
        /// A missing row or failed insert rolls back all three row writes.
        /// </summary>
        public bool SaveRowAndAddObjectsAtomically(DataObject row, DataObject first, DataObject second)
            => row != null && WriteRowAndPair(row, first, second);

        private bool WriteRowAndPair(DataObject row, DataObject first, DataObject second)
        {
            if (first == null || second == null || ReferenceEquals(first, second) || first.GetType() != second.GetType()
                || !first.AllowAdd || !second.AllowAdd || first.IsDatabaseWriteProtected || second.IsDatabaseWriteProtected
                || first.IsPersisted || second.IsPersisted)
                return false;

            DataTableHandler table = GetTableHandler(first.GetType());
            if (table == null || table.HasRelations)
                return false;

            foreach (ElementBinding binding in table.FieldElementBindings)
                if (binding.PrimaryKey?.AutoIncrement == true)
                    return false;

            DataTableHandler rowTable = null;
            if (row != null)
            {
                if (!row.IsPersisted || row.IsDeleted || row.IsDatabaseWriteProtected)
                    return false;
                rowTable = GetTableHandler(row.GetType());
                if (rowTable == null)
                    return false;
            }

            bool diagnostics = DatabaseDiagnostics.IsRecordingEnabled;
            long start = diagnostics ? MonotonicTime.NowMs : 0;
            DbConnection connection = null;
            DbTransaction transaction = null;
            bool committed = false;
            try
            {
                first.ObjectId ??= IdGenerator.GenerateID();
                second.ObjectId ??= IdGenerator.GenerateID();
                StringBuilder sql = new();
                sql.Append("INSERT INTO `").Append(table.TableName).Append("` (");
                int column = 0;
                foreach (ElementBinding binding in table.FieldElementBindings)
                {
                    if (column++ > 0) sql.Append(',');
                    sql.Append('`').Append(binding.ColumnName).Append('`');
                }
                sql.Append(") VALUES (");
                List<QueryParameter> parameters = new(column * 2);
                for (int rowIndex = 0; rowIndex < 2; rowIndex++)
                {
                    if (rowIndex > 0) sql.Append(",(");
                    column = 0;
                    foreach (ElementBinding binding in table.FieldElementBindings)
                    {
                        if (column > 0) sql.Append(',');
                        string parameter = $"@p{rowIndex}_{column++}";
                        sql.Append(parameter);
                        parameters.Add(CreateQueryParameter(parameter, binding, rowIndex == 0 ? first : second));
                    }
                    sql.Append(')');
                }

                connection = CreateConnection(ConnectionString);
                OpenConnection(connection);
                transaction = connection.BeginTransaction();
                if (row != null)
                {
                    List<ElementBinding> dirty = row.GetDirtyBindings(rowTable);
                    if (dirty.Count == 0)
                        return false;
                    StringBuilder update = new();
                    update.Append("UPDATE `").Append(rowTable.TableName).Append("` SET ");
                    List<QueryParameter> updateParameters = new(dirty.Count + 1);
                    for (int i = 0; i < dirty.Count; i++)
                    {
                        if (i > 0) update.Append(',');
                        string parameter = $"@u{i}";
                        update.Append('`').Append(dirty[i].ColumnName).Append("`=").Append(parameter);
                        updateParameters.Add(CreateQueryParameter(parameter, dirty[i], row));
                    }
                    update.Append(" WHERE ");
                    int keys = 0;
                    foreach (ElementBinding binding in rowTable.FieldElementBindings)
                    {
                        if (binding.PrimaryKey == null) continue;
                        if (keys > 0) update.Append(" AND ");
                        string parameter = $"@k{keys++}";
                        update.Append('`').Append(binding.ColumnName).Append("`=").Append(parameter);
                        updateParameters.Add(CreateQueryParameter(parameter, binding, row));
                    }
                    if (keys == 0)
                        return false;
                    using DbCommand updateCommand = connection.CreateCommand();
                    updateCommand.Transaction = transaction;
                    updateCommand.CommandText = update.ToString();
                    FillSQLParameter(updateParameters, updateCommand.Parameters);
                    if (updateCommand.ExecuteNonQuery() != 1)
                        return false;
                }
                using DbCommand command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = sql.ToString();
                FillSQLParameter(parameters, command.Parameters);
                if (command.ExecuteNonQuery() != 2)
                    return false;
                transaction.Commit();
                committed = true;

                first.Dirty = second.Dirty = false;
                first.IsPersisted = second.IsPersisted = true;
                first.IsDeleted = second.IsDeleted = false;
                if (row != null)
                {
                    row.Dirty = false;
                    row.TakeSnapshot();
                    if (rowTable.UsesPreCaching && rowTable.PrimaryKey != null)
                        rowTable.SetPreCachedObject(rowTable.PrimaryKey.GetValue(row), row);
                }
                if (table.UsesPreCaching && table.PrimaryKey != null)
                {
                    table.SetPreCachedObject(table.PrimaryKey.GetValue(first), first);
                    table.SetPreCachedObject(table.PrimaryKey.GetValue(second), second);
                }
                return true;
            }
            catch (Exception ex)
            {
                if (log.IsErrorEnabled)
                    log.Error($"Could not insert row pair into {table.TableName}", ex);
                // A post-commit cache failure must not tell the caller to refund a saved purchase.
                return committed;
            }
            finally
            {
                if (transaction != null)
                {
                    if (!committed)
                    {
                        try { transaction.Rollback(); }
                        catch (Exception ex) { if (log.IsErrorEnabled) log.Error("Could not roll back row pair", ex); }
                    }
                    try { transaction.Dispose(); }
                    catch (Exception ex) { if (log.IsErrorEnabled) log.Error("Could not dispose row-pair transaction", ex); }
                }
                if (connection != null)
                {
                    try { CloseConnection(connection); }
                    catch (Exception ex) { if (log.IsErrorEnabled) log.Error("Could not close row-pair connection", ex); }
                }
                if (diagnostics)
                    DatabaseDiagnostics.Record(row == null ? table.TableName : rowTable.TableName + "+" + table.TableName,
                        row == null ? "insert" : "transaction", MonotonicTime.NowMs - start, committed ? row == null ? 2 : 3 : 0);
            }
        }

        #region ObjectDatabase Objects Implementations
        /// <summary>
        /// Adds new DataObjects to the database.
        /// </summary>
        /// <param name="dataObjects">DataObjects to add to the database</param>
        /// <param name="tableHandler">Table Handler for the DataObjects Collection</param>
        /// <returns>True if objects were added successfully; false otherwise</returns>
        protected override IEnumerable<bool> AddObjectImpl(DataTableHandler tableHandler, IEnumerable<DataObject> dataObjects)
        {
            bool collectDiagnostics = DatabaseDiagnostics.IsRecordingEnabled;
            long diagnosticsStart = collectDiagnostics ? MonotonicTime.NowMs : 0;
            var success = new List<bool>();
            if (!dataObjects.Any())
                return success;

            try
            {
                // Check Primary Keys
                var usePrimaryAutoInc = tableHandler.FieldElementBindings.Any(bind => bind.PrimaryKey != null && bind.PrimaryKey.AutoIncrement);

                // Columns
                var columns = tableHandler.FieldElementBindings.Where(bind => bind.PrimaryKey == null || !bind.PrimaryKey.AutoIncrement)
                    .Select(bind => new { Binding = bind, ColumnName = string.Format("`{0}`", bind.ColumnName), ParamName = string.Format("@{0}", bind.ColumnName) }).ToArray();

                // Prepare SQL Query
                var command = string.Format("INSERT INTO `{0}` ({1}) VALUES({2})", tableHandler.TableName,
                                            string.Join(", ", columns.Select(col => col.ColumnName)),
                                            string.Join(", ", columns.Select(col => col.ParamName)));

                var objs = dataObjects.ToArray();

                // Init Object Id GUID
                foreach (var obj in objs.Where(obj => obj.ObjectId == null))
                    obj.ObjectId = IdGenerator.GenerateID();

                // Build Parameters
                var parameters = objs.Select(obj => columns.Select(col => CreateQueryParameter(col.ParamName, col.Binding, obj)));

                // Primary Key Auto Inc Handler
                if (usePrimaryAutoInc)
                {
                    var lastId = ExecuteScalarImpl(command, parameters, true);

                    var binding = tableHandler.FieldElementBindings.First(bind => bind.PrimaryKey != null && bind.PrimaryKey.AutoIncrement);
                    var resultByObjects = lastId.Select((result, index) => new { Result = Convert.ToInt64(result), DataObject = objs[index] });

                    foreach (var result in resultByObjects)
                    {
                        if (result.Result > 0)
                        {
                            DatabaseSetValue(result.DataObject, binding, result.Result);
                            result.DataObject.ObjectId = result.Result.ToString();
                            result.DataObject.Dirty = false;
                            result.DataObject.IsPersisted = true;
                            result.DataObject.IsDeleted = false;
                            success.Add(true);
                        }
                        else
                        {
                            if (log.IsErrorEnabled)
                                log.ErrorFormat("Error adding data object into {0} Object = {1}, UsePrimaryAutoInc, Query = {2}", tableHandler.TableName, result.DataObject, command);

                            success.Add(false);
                        }
                    }

                }
                else
                {
                    var affected = ExecuteNonQueryImpl(command, parameters);
                    var resultByObjects = affected.Select((result, index) => new { Result = result, DataObject = objs[index] });

                    foreach (var result in resultByObjects)
                    {
                        if (result.Result > 0)
                        {
                            result.DataObject.Dirty = false;
                            result.DataObject.IsPersisted = true;
                            result.DataObject.IsDeleted = false;
                            success.Add(true);
                        }
                        else
                        {
                            if (log.IsErrorEnabled)
                                log.ErrorFormat("Error adding data object into {0} Object = {1} Query = {2}", tableHandler.TableName, result.DataObject, command);

                            success.Add(false);
                        }
                    }
                }
            }
            catch (Exception e)
            {
                if (log.IsErrorEnabled)
                    log.ErrorFormat("Error while adding data objects in table: {0}\n{1}", tableHandler.TableName, e);
            }

            if (collectDiagnostics)
                DatabaseDiagnostics.Record(tableHandler.TableName, "insert", MonotonicTime.NowMs - diagnosticsStart, success.Count);
            return success;
        }

        /// <summary>
        /// Saves Persisted DataObjects into Database
        /// </summary>
        /// <param name="dataObjects">DataObjects to Save</param>
        /// <param name="tableHandler">Table Handler for the DataObjects Collection</param>
        /// <returns>True if objects were saved successfully; false otherwise</returns>
        protected override IEnumerable<bool> SaveObjectImpl(DataTableHandler tableHandler, IEnumerable<DataObject> dataObjects)
        {
            bool collectDiagnostics = DatabaseDiagnostics.IsRecordingEnabled;
            long diagnosticsStart = collectDiagnostics ? MonotonicTime.NowMs : 0;
            List<bool> success = new();

            // Pre-filter to only process objects that have been marked as Dirty.
            List<DataObject> dataObjectList = dataObjects.Where(obj => obj.Dirty).ToList();

            // Nothing dirty: no SQL is sent, so it is not recorded as an update. Saving clean rows (every
            // quest row on every player save) made the diagnostics report tens of thousands of updates.
            if (dataObjectList.Count == 0)
                return success;

            // Get Primary Key info once. This is used for the WHERE clause on every UPDATE.
            List<ElementBinding> primaryKeyBindings = tableHandler.FieldElementBindings.Where(bind => bind.PrimaryKey != null).ToList();

            if (primaryKeyBindings.Count == 0)
                throw new DatabaseException($"Table {tableHandler.TableName} has no primary key for saving...");

            bool useTransaction = dataObjectList.Count > 1;
            bool committed = false;

            DbConnection conn = null;
            DbTransaction transaction = null;

            try
            {
                conn = CreateConnection(ConnectionString);
                OpenConnection(conn);

                // BEGIN/COMMIT would only add two round trips to every single-row save, which is most of them.
                transaction = useTransaction ? conn.BeginTransaction() : null;

                foreach (DataObject dataObject in dataObjectList)
                {
                    bool wasSuccessful = false;

                    try
                    {
                        // Get the list of bindings for properties that have actually changed.
                        List<ElementBinding> dirtyBindings = dataObject.GetDirtyBindings(tableHandler);

                        // If nothing changed, just mark it clean and continue.
                        if (dirtyBindings.Count == 0)
                        {
                            dataObject.Dirty = false;
                            dataObject.IsPersisted = true;
                            success.Add(true);
                            continue;
                        }

                        // Build the dynamic update statement for this object.
                        string setClause = string.Join(", ", dirtyBindings.Select(b => $"`{b.ColumnName}` = @{b.ColumnName}"));
                        string whereClause = string.Join(" AND ", primaryKeyBindings.Select(b => $"`{b.ColumnName}` = @{b.ColumnName}"));
                        string commandText = $"UPDATE `{tableHandler.TableName}` SET {setClause} WHERE {whereClause}";

                        using DbCommand cmd = conn.CreateCommand();
                        cmd.Transaction = transaction;
                        cmd.CommandText = commandText;

                        // Add only the required parameters for this specific command.
                        var dirtyParameters = dirtyBindings.Select(b => CreateQueryParameter($"@{b.ColumnName}", b, dataObject));
                        var primaryParameters = primaryKeyBindings.Select(b => CreateQueryParameter($"@{b.ColumnName}", b, dataObject));

                        FillSQLParameter(dirtyParameters.Concat(primaryParameters), cmd.Parameters);

                        if (cmd.ExecuteNonQuery() > 0)
                            wasSuccessful = true;
                        else
                        {
                            if (log.IsErrorEnabled)
                                log.Error($"Error saving data object (0 rows affected) in table {tableHandler.TableName} Object = {dataObject}");
                        }
                    }
                    catch (Exception ex)
                    {
                        if (log.IsErrorEnabled)
                            log.Error($"Exception while saving data object in table: {tableHandler.TableName}, Object = {dataObject}", ex);
                    }

                    success.Add(wasSuccessful);
                }

                transaction?.Commit();
                committed = true;
            }
            catch (Exception ex)
            {
                if (useTransaction && !committed)
                {
                    try
                    {
                        transaction?.Rollback();
                    }
                    catch (Exception rollbackEx)
                    {
                        if (log.IsErrorEnabled)
                            log.Error($"Rollback failed for table: {tableHandler.TableName}", rollbackEx);
                    }

                    // Rolled-back writes are the ones still marked Dirty with success == true.
                    for (int i = 0; i < success.Count; i++)
                    {
                        if (success[i] && dataObjectList[i].Dirty)
                            success[i] = false;
                    }
                }

                if (log.IsErrorEnabled)
                    log.Error($"Catastrophic error during batch save for table: {tableHandler.TableName}.", ex);

                // Ensure the success list matches the input list count, marking unprocessed as failed.
                while (success.Count < dataObjectList.Count)
                    success.Add(false);
            }
            finally
            {
                if (conn != null)
                    CloseConnection(conn);
            }

            // Finalize only what is durably written.
            if (committed || !useTransaction)
            {
                for (int i = 0; i < success.Count; i++)
                {
                    DataObject dataObject = dataObjectList[i];

                    if (!success[i] || !dataObject.Dirty)
                        continue;

                    dataObject.Dirty = false;

                    try
                    {
                        dataObject.TakeSnapshot();
                    }
                    catch (Exception ex)
                    {
                        if (log.IsErrorEnabled)
                            log.Error($"Failed to take snapshot for data object in table: {tableHandler.TableName}, Object = {dataObject}", ex);
                    }
                }
            }

            if (collectDiagnostics)
                DatabaseDiagnostics.Record(tableHandler.TableName, "update", MonotonicTime.NowMs - diagnosticsStart, dataObjectList.Count);
            return success;
        }

        /// <summary>
        /// Deletes DataObjects from the database.
        /// </summary>
        /// <param name="dataObjects">DataObjects to delete from the database</param>
        /// <param name="tableHandler">Table Handler for the DataObjects Collection</param>
        /// <returns>True if objects were deleted successfully; false otherwise</returns>
        protected override IEnumerable<bool> DeleteObjectImpl(DataTableHandler tableHandler, IEnumerable<DataObject> dataObjects)
        {
            bool collectDiagnostics = DatabaseDiagnostics.IsRecordingEnabled;
            long diagnosticsStart = collectDiagnostics ? MonotonicTime.NowMs : 0;
            var success = new List<bool>();
            if (!dataObjects.Any())
                return success;

            try
            {
                // Get Primary Keys
                var primary = tableHandler.FieldElementBindings.Where(bind => bind.PrimaryKey != null).ToArray();

                if (!primary.Any())
                    throw new DatabaseException(string.Format("Table {0} has no primary key for deletion...", tableHandler.TableName));

                var command = string.Format("DELETE FROM `{0}` WHERE {1}", tableHandler.TableName,
                            string.Join(" AND ", primary.Select(col => string.Format("`{0}` = @{0}", col.ColumnName))));

                var objs = dataObjects.ToArray();
                var parameters = objs.Select(obj => primary.Select(pk => CreateQueryParameter(string.Format("@{0}", pk.ColumnName), pk, obj)));

                var affected = ExecuteNonQueryImpl(command, parameters);
                var resultByObjects = affected.Select((result, index) => new { Result = result, DataObject = objs[index] });

                foreach (var result in resultByObjects)
                {
                    if (result.Result > 0)
                    {
                        result.DataObject.IsPersisted = false;
                        result.DataObject.IsDeleted = true;
                        success.Add(true);
                    }
                    else
                    {
                        if (log.IsErrorEnabled)
                        {
                            log.ErrorFormat("Error deleting data object from table {0} Object = {1} --- keyvalue changed? {2}\n{3}", tableHandler.TableName, result.DataObject, command, Environment.StackTrace);
                            //[BT extra logging]
                            if (result.DataObject is DbInventoryItem im)
                            {
                                log.ErrorFormat("DbInventoryItem Id_nb: {0}, OwnerID: {1}, IsPersisted: {2}, IsDeleted: {3}", im.Id_nb, im.OwnerID, im.IsPersisted, im.IsDeleted);
                            }
                        }
                        success.Add(false);
                    }
                }
            }
            catch (Exception e)
            {
                if (log.IsErrorEnabled)
                    log.ErrorFormat("Error while deleting data object in table: {0}\n{1}", tableHandler.TableName, e);
            }

            if (collectDiagnostics)
                DatabaseDiagnostics.Record(tableHandler.TableName, "delete", MonotonicTime.NowMs - diagnosticsStart, success.Count);
            return success;
        }
        #endregion

        #region ObjectDatabase Select Implementation
        /// <summary>
        /// Retrieve a Collection of DataObjects from database based on their primary key values
        /// </summary>
        /// <param name="tableHandler">Table Handler for the DataObjects to Retrieve</param>
        /// <param name="keys">Collection of Primary Key Values</param>
        /// <returns>Collection of DataObject with primary key matching values</returns>
        protected override IEnumerable<DataObject> FindObjectByKeyImpl(DataTableHandler tableHandler, IEnumerable<object> keys)
        {
            // Primary Key
            var primary = tableHandler.FieldElementBindings.Where(bind => bind.PrimaryKey != null)
                .Select(bind => new { ColumnName = string.Format("`{0}`", bind.ColumnName), ParamName = string.Format("@{0}", bind.ColumnName), ParamType = bind.StorageType }).ToArray();

            if (!primary.Any())
                throw new DatabaseException(string.Format("Table {0} has no primary key for finding by key...", tableHandler.TableName));

            var whereClauses = new List<WhereClause>();
            foreach (var key in keys)
            {
                var whereClause = WhereClause.Empty;
                foreach (var column in primary)
                {
                    whereClause = whereClause.And(DB.Column(column.ColumnName).IsEqualTo(key));
                }
                whereClauses.Add(whereClause);
            }

            var resultByKeys = MultipleSelectObjectsImpl(tableHandler, whereClauses).Select(results => results.SingleOrDefault());

            return resultByKeys.ToArray();
        }

        /// <summary>
        /// Gets the number of objects in a given table in the database based on a given set of criteria. (where clause)
        /// </summary>
        /// <typeparam name="TObject">the type of objects to retrieve</typeparam>
        /// <param name="whereExpression">the where clause to filter object count on</param>
        /// <returns>a positive integer representing the number of objects that matched the given criteria; zero if no such objects existed</returns>
        protected override int GetObjectCountImpl<TObject>(string whereExpression)
        {
            bool collectDiagnostics = DatabaseDiagnostics.IsRecordingEnabled;
            long diagnosticsStart = collectDiagnostics ? MonotonicTime.NowMs : 0;
            string tableName = AttributeUtil.GetTableOrViewName(typeof(TObject));
            DataTableHandler tableHandler;
            if (!TableDatasets.TryGetValue(tableName, out tableHandler))
                throw new DatabaseException(string.Format("Table {0} is not registered for Database Connection...", tableName));

            string command = null;
            if (string.IsNullOrEmpty(whereExpression))
                command = string.Format("SELECT COUNT(*) FROM `{0}`", tableName);
            else
                command = string.Format("SELECT COUNT(*) FROM `{0}` WHERE {1}", tableName, whereExpression);

            var count = ExecuteScalarImpl(command);

            if (collectDiagnostics)
                DatabaseDiagnostics.Record(tableName, "count", MonotonicTime.NowMs - diagnosticsStart, 1);
            return count is long ? (int)((long)count) : (int)count;
        }

        /// <summary>
        /// Retrieve a Collection of DataObjects Sets from database filtered by Parametrized Where Expression
        /// </summary>
        /// <param name="tableHandler">Table Handler for these DataObjects</param>
        /// <param name="whereExpression">Parametrized Where Expression</param>
        /// <param name="parameters">Parameters for filtering</param>
        /// <param name="isolation">Isolation Level</param>
        /// <returns>Collection of DataObjects Sets matching Parametrized Where Expression</returns>
        protected override List<List<DataObject>> SelectObjectsImpl(DataTableHandler tableHandler, string whereExpression, IEnumerable<IEnumerable<QueryParameter>> parameters, Transaction.EIsolationLevel isolation)
        {
            var columns = tableHandler.FieldElementBindings.ToArray();

            string command = null;
            if (!string.IsNullOrEmpty(whereExpression))
                command = string.Format("SELECT {0} FROM `{1}` WHERE {2}",
                                        string.Join(", ", columns.Select(col => string.Format("`{0}`", col.ColumnName))),
                                        tableHandler.TableName,
                                        whereExpression);
            else
                command = string.Format("SELECT {0} FROM `{1}`",
                                        string.Join(", ", columns.Select(col => string.Format("`{0}`", col.ColumnName))),
                                        tableHandler.TableName);

            var primary = columns.FirstOrDefault(col => col.PrimaryKey != null);
            var dataObjects = new List<List<DataObject>>();
            ExecuteSelectImpl(command, parameters, reader => FillQueryResultList(reader, tableHandler, columns, primary, dataObjects));

            return dataObjects;
        }

        protected override List<DataObject> SelectObjectsRawImpl(DataTableHandler tableHandler, string whereExpression)
        {
            bool collectDiagnostics = DatabaseDiagnostics.IsRecordingEnabled;
            long diagnosticsStart = collectDiagnostics ? MonotonicTime.NowMs : 0;
            var columns = tableHandler.FieldElementBindings.ToArray();

            string command = null;
            command = $"SELECT {string.Join(", ", columns.Select(col => string.Format("`{0}`", col.ColumnName)))} FROM `{tableHandler.TableName}` WHERE {whereExpression}";
            /*
            if (!string.IsNullOrEmpty(whereExpression))
                command = string.Format("SELECT {0} FROM `{1}` WHERE {2}",
                                        string.Join(", ", columns.Select(col => string.Format("`{0}`", col.ColumnName))),
                                        tableHandler.TableName,
                                        whereExpression);
            else
                command = string.Format("SELECT {0} FROM `{1}`",
                                        string.Join(", ", columns.Select(col => string.Format("`{0}`", col.ColumnName))),
                                        tableHandler.TableName);*/

            var primary = columns.FirstOrDefault(col => col.PrimaryKey != null);
            var dataObjects = new List<List<DataObject>>();
            ExecuteSelectImpl(command, reader => FillQueryResultList(reader, tableHandler, columns, primary, dataObjects));

            List<DataObject> results = dataObjects.FirstOrDefault()?.ToList() ?? new List<DataObject>();
            if (collectDiagnostics)
                DatabaseDiagnostics.Record(tableHandler.TableName, "select_raw", MonotonicTime.NowMs - diagnosticsStart, results.Count);
            return results;
        }

        protected override List<List<DataObject>> MultipleSelectObjectsImpl(DataTableHandler tableHandler, IEnumerable<WhereClause> whereClauseBatch)
        {
            bool collectDiagnostics = DatabaseDiagnostics.IsRecordingEnabled;
            long diagnosticsStart = collectDiagnostics ? MonotonicTime.NowMs : 0;
            var columns = tableHandler.FieldElementBindings.ToArray();

            string selectFromExpression = string.Format("SELECT {0} FROM `{1}` ",
                                        string.Join(", ", columns.Select(col => string.Format("`{0}`", col.ColumnName))),
                                        tableHandler.TableName);

            var primary = columns.FirstOrDefault(col => col.PrimaryKey != null);
            var dataObjects = new List<List<DataObject>>();

            ExecuteSelectImpl(selectFromExpression, whereClauseBatch, reader => FillQueryResultList(reader, tableHandler, columns, primary, dataObjects));

            if (collectDiagnostics)
                DatabaseDiagnostics.Record(tableHandler.TableName, "select", MonotonicTime.NowMs - diagnosticsStart, dataObjects.Sum(result => result.Count));
            return dataObjects;
        }

        private void FillQueryResultList(IDataReader reader, DataTableHandler tableHandler, ElementBinding[] columns, ElementBinding primary, List<List<DataObject>> resultList)
        {
            List<DataObject> list = new();
            object[] buffer = ArrayPool<object>.Shared.Rent(columns.Length);

            try
            {
                while (reader.Read())
                {
                    reader.GetValues(buffer);
                    DataObject obj = _dataObjectConstructorCache.GetOrAdd(tableHandler.ObjectType, (key) => CompiledConstructorFactory.CompileConstructor(key, []) as Func<DataObject>)();

                    // Fill Object
                    var current = 0;
                    foreach (var column in columns)
                    {
                        DatabaseSetValue(obj, column, buffer[current]);
                        current++;
                    }

                    // Set Primary Key
                    if (primary != null)
                        obj.ObjectId = primary.GetValue(obj).ToString();

                    list.Add(obj);
                    obj.Dirty = false;
                    obj.IsPersisted = true;
                    // Don't call `TakeSnapshot` here, `FillObjectRelations` must be called first.
                }

                resultList.Add(list);
            }
            finally
            {
                ArrayPool<object>.Shared.Return(buffer);
            }
        }

        /// <summary>
        /// Set Value to DataObject Field according to ElementBinding
        /// </summary>
        /// <param name="obj">DataObject to Fill</param>
        /// <param name="bind">ElementBinding for the targeted Member</param>
        /// <param name="value">Object Value to Fill</param>
        protected virtual void DatabaseSetValue(DataObject obj, ElementBinding bind, object value)
        {
            if (value == null || value == DBNull.Value)
            {
                // Preserve SQL NULL for nullable values, including constructor-initialized members.
                if (bind.ValueType != bind.StorageType)
                    bind.SetValue(obj, null);
                return;
            }

            try
            {
                if (bind.IsJson)
                    bind.SetValue(obj, DeserializeJsonValue(Convert.ToString(value), bind.ValueType));
                else if (bind.StorageType == typeof(bool))
                    bind.SetValue(obj, Convert.ToBoolean(value));
                else if (bind.StorageType == typeof(char))
                    bind.SetValue(obj, Convert.ToChar(value));
                else if (bind.StorageType == typeof(sbyte))
                    bind.SetValue(obj, Convert.ToSByte(value));
                else if (bind.StorageType == typeof(short))
                    bind.SetValue(obj, Convert.ToInt16(value));
                else if (bind.StorageType == typeof(int))
                    bind.SetValue(obj, Convert.ToInt32(value));
                else if (bind.StorageType == typeof(long))
                    bind.SetValue(obj, Convert.ToInt64(value));
                else if (bind.StorageType == typeof(byte))
                    bind.SetValue(obj, Convert.ToByte(value));
                else if (bind.StorageType == typeof(ushort))
                    bind.SetValue(obj, Convert.ToUInt16(value));
                else if (bind.StorageType == typeof(uint))
                    bind.SetValue(obj, Convert.ToUInt32(value));
                else if (bind.StorageType == typeof(ulong))
                    bind.SetValue(obj, Convert.ToUInt64(value));
                else if (bind.StorageType == typeof(DateTime))
                    bind.SetValue(obj, Convert.ToDateTime(value));
                else if (bind.StorageType == typeof(float))
                    bind.SetValue(obj, Convert.ToSingle(value));
                else if (bind.StorageType == typeof(double))
                    bind.SetValue(obj, Convert.ToDouble(value));
                else if (bind.StorageType == typeof(string))
                    bind.SetValue(obj, Convert.ToString(value));
                else
                    bind.SetValue(obj, value);
            }
            catch (Exception e)
            {
                if (log.IsErrorEnabled)
                    log.ErrorFormat("{0}: {1} = {2} doesnt fit to {3}\n{4}", obj.TableName, bind.ColumnName, value.GetType().FullName, bind.ValueType, e);
            }
        }

        /// <summary>
        /// Fill SQL Command Parameter with Converted Values.
        /// </summary>
        /// <param name="parameter">Parameter collection for this Command</param>
        /// <param name="dbParams">DbParameter Object to Fill</param>
        protected virtual void FillSQLParameter(IEnumerable<QueryParameter> parameter, DbParameterCollection dbParams)
        {
            dbParams.Clear();
            foreach(var param in parameter)
            {
                dbParams.Add(ConvertToDBParameter(param));
            }
        }

        private static QueryParameter CreateQueryParameter(string name, ElementBinding binding, DataObject obj)
        {
            object value = binding.GetValue(obj);
            if (binding.IsJson)
                return new QueryParameter(name, SerializeJsonValue(value), typeof(string));

            return new QueryParameter(name, value, binding.StorageType);
        }

        private static string SerializeJsonValue(object value)
        {
            if (value == null)
                return null;

            if (value is string stringValue)
                return NormalizeJsonStorageValue(stringValue);

            return JsonSerializer.Serialize(value, value.GetType(), s_jsonOptions);
        }

        private static object DeserializeJsonValue(string value, Type valueType)
        {
            if (string.IsNullOrWhiteSpace(value))
                return null;

            string json = NormalizeJsonStorageValue(value);
            if (valueType == typeof(string))
                return json;

            return JsonSerializer.Deserialize(json, valueType, s_jsonOptions);
        }

        private static string NormalizeJsonStorageValue(string value)
        {
            string json = value.Trim();

            for (int i = 0; i < 4; i++)
            {
                if (json.StartsWith("//"))
                {
                    json = json.Substring(2).TrimStart();
                    continue;
                }

                if (!json.StartsWith("\"") || !json.EndsWith("\""))
                    break;

                try
                {
                    string decodedJson = JsonSerializer.Deserialize<string>(json, s_jsonOptions);
                    if (string.IsNullOrWhiteSpace(decodedJson) || decodedJson == json)
                        break;

                    json = decodedJson.Trim();
                    continue;
                }
                catch
                {
                    json = json.Substring(1, json.Length - 2).Trim();
                    if (json.Contains("\\\""))
                        json = json.Replace("\\\"", "\"");
                }
            }

            return json;
        }

        private static JsonSerializerOptions CreateJsonSerializerOptions()
        {
            var options = new JsonSerializerOptions();
            options.Converters.Add(new LenientBoolJsonConverter());
            options.Converters.Add(new LenientInt32JsonConverter());
            options.Converters.Add(new LenientNullableInt32JsonConverter());
            options.Converters.Add(new LenientInt32ListJsonConverter());
            return options;
        }

        private static bool TryReadInt32(ref Utf8JsonReader reader, out int value)
        {
            switch (reader.TokenType)
            {
                case JsonTokenType.Number:
                    return reader.TryGetInt32(out value);
                case JsonTokenType.String:
                    return int.TryParse(reader.GetString(), out value);
                default:
                    value = 0;
                    return false;
            }
        }

        private sealed class LenientBoolJsonConverter : JsonConverter<bool>
        {
            public override bool Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            {
                switch (reader.TokenType)
                {
                    case JsonTokenType.True:
                        return true;
                    case JsonTokenType.False:
                    case JsonTokenType.Null:
                        return false;
                    case JsonTokenType.Number when TryReadInt32(ref reader, out int intValue):
                        return intValue != 0;
                    case JsonTokenType.String:
                        string stringValue = reader.GetString();
                        if (bool.TryParse(stringValue, out bool parsedBool))
                            return parsedBool;
                        if (int.TryParse(stringValue, out int parsedInt))
                            return parsedInt != 0;
                        return false;
                    default:
                        reader.Skip();
                        return false;
                }
            }

            public override void Write(Utf8JsonWriter writer, bool value, JsonSerializerOptions options)
            {
                writer.WriteBooleanValue(value);
            }
        }

        private sealed class LenientInt32JsonConverter : JsonConverter<int>
        {
            public override int Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            {
                if (TryReadInt32(ref reader, out int value))
                    return value;

                if (reader.TokenType is not JsonTokenType.Null)
                    reader.Skip();

                return 0;
            }

            public override void Write(Utf8JsonWriter writer, int value, JsonSerializerOptions options)
            {
                writer.WriteNumberValue(value);
            }
        }

        private sealed class LenientNullableInt32JsonConverter : JsonConverter<int?>
        {
            public override int? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            {
                if (reader.TokenType == JsonTokenType.Null)
                    return null;

                if (TryReadInt32(ref reader, out int value))
                    return value;

                reader.Skip();
                return null;
            }

            public override void Write(Utf8JsonWriter writer, int? value, JsonSerializerOptions options)
            {
                if (value.HasValue)
                    writer.WriteNumberValue(value.Value);
                else
                    writer.WriteNullValue();
            }
        }

        private sealed class LenientInt32ListJsonConverter : JsonConverter<List<int>>
        {
            public override List<int> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            {
                if (reader.TokenType == JsonTokenType.Null)
                    return null;

                List<int> values = new();
                if (reader.TokenType != JsonTokenType.StartArray)
                {
                    reader.Skip();
                    return values;
                }

                while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                {
                    if (TryReadInt32(ref reader, out int value))
                    {
                        values.Add(value);
                        continue;
                    }

                    if (reader.TokenType is not JsonTokenType.Null)
                        reader.Skip();
                }

                return values;
            }

            public override void Write(Utf8JsonWriter writer, List<int> value, JsonSerializerOptions options)
            {
                if (value == null)
                {
                    writer.WriteNullValue();
                    return;
                }

                writer.WriteStartArray();
                foreach (int item in value)
                    writer.WriteNumberValue(item);
                writer.WriteEndArray();
            }
        }

        protected abstract DbParameter ConvertToDBParameter(QueryParameter queryParameter);
        #endregion

        #region Abstract Properties
        /// <summary>
        /// The connection type to DB (xml, mysql,...)
        /// </summary>
        public abstract EConnectionType ConnectionType {	get; }
        #endregion


        public static bool DISABLE_PREPARED_STATEMENTS = true;
        #region Table Implementation
        /// <summary>
        /// Check for Table Existence, Create or Alter accordingly
        /// </summary>
        /// <param name="table">Table Handler</param>
        public abstract void CheckOrCreateTableImpl(DataTableHandler table);
        #endregion

        #region Select Implementation
        protected virtual void ExecuteSelectImpl(string query, Action<IDataReader> Reader)
        {
            if (log.IsDebugEnabled)
                log.DebugFormat("ExecuteSelectImpl: {0}", query);

            DbConnection conn = null;

            try
            {
                conn = CreateConnection(ConnectionString);

                using (var cmd = conn.CreateCommand())
                {
                    try
                    {
                        OpenConnection(conn);
                        long start = (DateTime.UtcNow.Ticks / 10000);

                        cmd.CommandText = query;
                        if (!DISABLE_PREPARED_STATEMENTS)
                        {
                            cmd.Prepare();
                        }

                        using (var reader = cmd.ExecuteReader())
                        {
                            try
                            {
                                Reader(reader);
                            }
                            catch (Exception es)
                            {
                                if (log.IsWarnEnabled)
                                    log.WarnFormat("ExecuteSelectImpl: Exception in Select Callback : {2}{0}{2}{1}", es, Environment.StackTrace, Environment.NewLine);
                            }
                            finally
                            {
                                reader.Close();
                            }
                        }
                        if (log.IsDebugEnabled)
                            log.DebugFormat("ExecuteSelectImpl: SQL Select exec time {0}ms", ((DateTime.UtcNow.Ticks / 10000) - start));
                        else if (log.IsWarnEnabled && (DateTime.UtcNow.Ticks / 10000) - start > 500)
                            log.WarnFormat("ExecuteSelectImpl: SQL Select took {0}ms!\n{1}", ((DateTime.UtcNow.Ticks / 10000) - start), query);

                    }
                    catch (Exception e)
                    {
                        if (!HandleException(e))
                        {
                            if (log.IsErrorEnabled)
                                log.ErrorFormat("ExecuteSelectImpl: UnHandled Exception in Select Query \"{0}\"\n{1}", query, e);

                            throw;
                        }
                    }
                }
            }
            finally
            {
                if (conn != null)
                    CloseConnection(conn);
            }
        }
        
        protected virtual void ExecuteSelectImpl(string SQLCommand, IEnumerable<IEnumerable<QueryParameter>> parameters, Action<IDataReader> Reader)
        {
            if (log.IsDebugEnabled)
                log.DebugFormat("ExecuteSelectImpl: {0}", SQLCommand);

            bool repeat;
            var current = 0;
            do
            {
                repeat = false;

                if (!parameters.Any())
                    throw new ArgumentException("No parameter list was given.");

                DbConnection conn = null;

                try
                {
                    conn = CreateConnection(ConnectionString);

                    using (var cmd = conn.CreateCommand())
                    {
                        try
                        {
                            OpenConnection(conn);
                            long start = MonotonicTime.NowMs;

                            foreach (var parameter in parameters.Skip(current))
                            {
                                cmd.CommandText = SQLCommand;
                                FillSQLParameter(parameter, cmd.Parameters);

                                using (var reader = cmd.ExecuteReader())
                                {
                                    try
                                    {
                                        Reader(reader);
                                    }
                                    catch (Exception es)
                                    {
                                        if (log.IsWarnEnabled)
                                            log.WarnFormat("ExecuteSelectImpl: Exception in Select Callback : {2}{0}{2}{1}", es, Environment.StackTrace, Environment.NewLine);
                                    }
                                    finally
                                    {
                                        reader.Close();
                                    }
                                }
                                current++;
                            }

                            if (log.IsDebugEnabled)
                                log.DebugFormat("ExecuteSelectImpl: SQL Select exec time {0}ms", MonotonicTime.NowMs - start);
                            else if (log.IsWarnEnabled)
                            {
                                long diff = MonotonicTime.NowMs - start;

                                if (diff > LONG_EXEC_THRESHOLD)
                                    log.WarnFormat("ExecuteSelectImpl: SQL Select took {0}ms!\n{1}", diff, SQLCommand);
                            }
                        }
                        catch (Exception e)
                        {
                            if (!HandleException(e))
                            {
                                if (log.IsErrorEnabled)
                                    log.ErrorFormat("ExecuteSelectImpl: UnHandled Exception for Select Query \"{0}\"\n{1}", SQLCommand, e);

                                throw;
                            }
                            repeat = true;
                        }
                    }
                }
                finally
                {
                    if (conn != null)
                        CloseConnection(conn);
                }
            }
            while (repeat);
        }

        protected virtual void ExecuteSelectImpl(string selectFromExpression, IEnumerable<WhereClause> whereClauseBatch, Action<IDataReader> Reader)
        {
            if (!whereClauseBatch.Any()) throw new ArgumentException("No parameter list was given.");

            if (log.IsDebugEnabled)
                log.DebugFormat("ExecuteSelectImpl: {0}", selectFromExpression);

            bool repeat;
            var current = 0;
            do
            {
                repeat = false;
                var conn = CreateConnection(ConnectionString);

                using (var cmd = conn.CreateCommand())
                {
                    try
                    {
                        OpenConnection(conn);
                        long start = MonotonicTime.NowMs;

                        foreach (var whereClause in whereClauseBatch.Skip(current))
                        {
                            cmd.CommandText = selectFromExpression + whereClause.ParameterizedText;
                            FillSQLParameter(whereClause.Parameters, cmd.Parameters);

                            using ( var reader = cmd.ExecuteReader())
                            {
                                try
                                {
                                    Reader(reader);
                                }
                                catch (Exception es)
                                {
                                    if (log.IsWarnEnabled)
                                        log.WarnFormat("ExecuteSelectImpl: Exception in Select Callback : {2}{0}{2}{1}", es, Environment.StackTrace, Environment.NewLine);
                                }
                                finally
                                {
                                    reader.Close();
                                }
                            }
                            current++;
                        }

                        if (log.IsDebugEnabled)
                            log.DebugFormat("ExecuteSelectImpl: SQL Select exec time {0}ms", MonotonicTime.NowMs - start);
                        else if (log.IsWarnEnabled)
                        {
                            long diff = MonotonicTime.NowMs - start;

                            if (diff > LONG_EXEC_THRESHOLD)
                                log.WarnFormat("ExecuteSelectImpl: SQL Select took {0}ms!\n{1}", diff, selectFromExpression);
                        }
                    }
                    catch (Exception e)
                    {
                        if (!HandleException(e))
                        {
                            if (log.IsErrorEnabled)
                                log.ErrorFormat("ExecuteSelectImpl: UnHandled Exception in Select Query \"{0}\"\n{1}", selectFromExpression, e);

                            throw;
                        }
                        repeat = true;
                    }
                    finally
                    {
                        CloseConnection(conn);
                    }
                }
            }
            while (repeat);
        }

        protected abstract DbConnection CreateConnection(string connectionsString);

        protected abstract void OpenConnection(DbConnection connection);

        protected abstract void CloseConnection(DbConnection connection);
        #endregion

        #region Non Query Implementation
        /// <summary>
        /// Execute a Raw Non-Query on the Database
        /// </summary>
        /// <param name="rawQuery">Raw Command</param>
        /// <returns>True if the Command succeeded</returns>
        public override bool ExecuteNonQuery(string rawQuery)
        {
            bool collectDiagnostics = DatabaseDiagnostics.IsRecordingEnabled;
            long diagnosticsStart = collectDiagnostics ? MonotonicTime.NowMs : 0;
            try
            {
                bool result = ExecuteNonQueryImpl(rawQuery) > 0;
                if (collectDiagnostics)
                    DatabaseDiagnostics.Record("raw", "non_query", MonotonicTime.NowMs - diagnosticsStart, result ? 1 : 0, rawQuery);
                return result;
            }
            catch (Exception e)
            {
                if (log.IsErrorEnabled)
                    log.ErrorFormat("Error while executing raw query \"{0}\"\n{1}", rawQuery, e);
            }

            if (collectDiagnostics)
                DatabaseDiagnostics.Record("raw", "non_query", MonotonicTime.NowMs - diagnosticsStart, 0, rawQuery);
            return false;
        }

        public override bool ExecuteNonQuery(string rawQuery, IEnumerable<QueryParameter> parameters)
        {
            long diagnosticsStart = MonotonicTime.NowMs;
            try
            {
                int affected = ExecuteNonQueryImpl(rawQuery, parameters ?? Array.Empty<QueryParameter>());
                DatabaseDiagnostics.Record("raw", "non_query", MonotonicTime.NowMs - diagnosticsStart, affected);
                return affected > 0;
            }
            catch (Exception e)
            {
                if (log.IsErrorEnabled)
                    log.ErrorFormat("Error while executing parameterized raw query \"{0}\"\n{1}", rawQuery, e);
            }

            DatabaseDiagnostics.Record("raw", "non_query", MonotonicTime.NowMs - diagnosticsStart, 0);
            return false;
        }

        public override void ExecuteReader(string rawQuery, IEnumerable<QueryParameter> parameters, Action<IDataReader> read)
        {
            bool collectDiagnostics = DatabaseDiagnostics.IsRecordingEnabled;
            long diagnosticsStart = collectDiagnostics ? MonotonicTime.NowMs : 0;
            ExecuteSelectImpl(rawQuery, new[] { parameters ?? Array.Empty<QueryParameter>() }, read);
            if (collectDiagnostics)
                DatabaseDiagnostics.Record("raw", "select", MonotonicTime.NowMs - diagnosticsStart, 0, rawQuery);
        }

        /// <summary>
        /// Implementation of Raw Non-Query
        /// </summary>
        /// <param name="SQLCommand">Raw Command</param>
        protected int ExecuteNonQueryImpl(string SQLCommand)
        {
            return ExecuteNonQueryImpl(SQLCommand, new [] { Array.Empty<QueryParameter>() } ).First();
        }

        /// <summary>
        /// Raw Non-Query Implementation with Single Parameter for Prepared Query
        /// </summary>
        /// <param name="SQLCommand">Raw Command</param>
        /// <param name="param">Parameter for Single Command</param>
        protected int ExecuteNonQueryImpl(string SQLCommand, QueryParameter param)
        {
            return ExecuteNonQueryImpl(SQLCommand, new [] { new [] { param }}).First();
        }

        /// <summary>
        /// Raw Non-Query Implementation with Parameters for Single Prepared Query
        /// </summary>
        /// <param name="SQLCommand">Raw Command</param>
        /// <param name="parameter">Collection of Parameters for Single Command</param>
        protected int ExecuteNonQueryImpl(string SQLCommand, IEnumerable<QueryParameter> parameter)
        {
            return ExecuteNonQueryImpl(SQLCommand, new [] { parameter }).First();
        }

        /// <summary>
        /// Implementation of Raw Non-Query with Parameters for Prepared Query
        /// </summary>
        /// <param name="SQLCommand">Raw Command</param>
        /// <param name="parameters">Collection of Parameters for Single/Multiple Command</param>
        /// <returns>True foreach Command that succeeded</returns>
        protected virtual IEnumerable<int> ExecuteNonQueryImpl(string SQLCommand, IEnumerable<IEnumerable<QueryParameter>> parameters)
        {
            if (log.IsDebugEnabled)
                log.DebugFormat("ExecuteNonQueryImpl: {0}", SQLCommand);

            var affected = new List<int>();
            bool repeat;
            var current = 0;

            do
            {
                repeat = false;

                if (!parameters.Any())
                    throw new ArgumentException("No parameter list was given.");

                DbConnection conn = null;

                try
                {
                    conn = CreateConnection(ConnectionString);

                    using (var cmd = conn.CreateCommand())
                    {
                        try
                        {
                            cmd.CommandText = SQLCommand;
                            OpenConnection(conn);
                            long start = MonotonicTime.NowMs;

                            foreach (var parameter in parameters.Skip(current))
                            {
                                FillSQLParameter(parameter, cmd.Parameters);

                                var result = -1;
                                try
                                {
                                    result = cmd.ExecuteNonQuery();
                                    affected.Add(result);
                                }
                                catch (Exception ex)
                                {
                                    if (HandleSQLException(ex))
                                    {
                                        affected.Add(result);
                                        if (log.IsErrorEnabled)
                                            log.ErrorFormat("ExecuteNonQueryImpl: Constraint Violation for raw query \"{0}\"\n{1}\n{2}", SQLCommand, ex, Environment.StackTrace);
                                    }
                                    else
                                    {
                                        throw;
                                    }
                                }
                                current++;

                                if (log.IsDebugEnabled && result < 1)
                                    log.DebugFormat("ExecuteNonQueryImpl: No Change for raw query \"{0}\"", SQLCommand);
                            }

                            if (log.IsDebugEnabled)
                                log.DebugFormat("ExecuteNonQueryImpl: SQL NonQuery exec time {0}ms", MonotonicTime.NowMs - start);
                            else if (log.IsWarnEnabled)
                            {
                                long diff = MonotonicTime.NowMs - start;

                                if (diff > LONG_EXEC_THRESHOLD)
                                    log.WarnFormat("ExecuteNonQueryImpl: SQL NonQuery took {0}ms!\n{1}", diff, SQLCommand);
                            }
                        }
                        catch (Exception e)
                        {
                            if (!HandleException(e))
                            {
                                if (log.IsErrorEnabled)
                                    log.ErrorFormat("ExecuteNonQueryImpl: UnHandled Exception for raw query \"{0}\"\n{1}", SQLCommand, e);

                                throw;
                            }
                            repeat = true;
                        }
                    }
                }
                finally
                {
                    if (conn != null)
                        CloseConnection(conn);
                }
            }
            while (repeat);

            return affected;
        }
        #endregion

        #region Scalar Implementation
        /// <summary>
        /// Implementation of Scalar Query
        /// </summary>
        /// <param name="SQLCommand">Scalar Command</param>
        /// <param name="retrieveLastInsertID">Return Last Insert ID of each Command instead of Scalar</param>
        /// <returns>Object Returned by Scalar</returns>
        protected object ExecuteScalarImpl(string SQLCommand, bool retrieveLastInsertID = false)
        {
            return ExecuteScalarImpl(SQLCommand, new [] { Array.Empty<QueryParameter>() }, retrieveLastInsertID).First();
        }

        /// <summary>
        /// Implementation of Scalar Query with Single Parameter for Prepared Query
        /// </summary>
        /// <param name="SQLCommand">Scalar Command</param>
        /// <param name="param">Parameter for Single Command</param>
        /// <param name="retrieveLastInsertID">Return Last Insert ID of each Command instead of Scalar</param>
        /// <returns>Object Returned by Scalar</returns>
        protected object ExecuteScalarImpl(string SQLCommand, QueryParameter param, bool retrieveLastInsertID = false)
        {
            return ExecuteScalarImpl(SQLCommand, new [] { new [] { param }}, retrieveLastInsertID).First();
        }

        /// <summary>
        /// Implementation of Scalar Query with Parameters for Single Prepared Query
        /// </summary>
        /// <param name="SQLCommand">Scalar Command</param>
        /// <param name="parameter">Collection of Parameters for Single Command</param>
        /// <param name="retrieveLastInsertID">Return Last Insert ID of each Command instead of Scalar</param>
        /// <returns>Object Returned by Scalar</returns>
        protected object ExecuteScalarImpl(string SQLCommand, IEnumerable<QueryParameter> parameter, bool retrieveLastInsertID = false)
        {
            return ExecuteScalarImpl(SQLCommand, new [] { parameter }, retrieveLastInsertID).First();
        }

        /// <summary>
        /// Implementation of Scalar Query with Parameters for Prepared Query
        /// </summary>
        /// <param name="SQLCommand">Scalar Command</param>
        /// <param name="parameters">Collection of Parameters for Single/Multiple Read</param>
        /// <param name="retrieveLastInsertID">Return Last Insert ID of each Command instead of Scalar</param>
        /// <returns>Objects Returned by Scalar</returns>
        protected abstract object[] ExecuteScalarImpl(string SQLCommand, IEnumerable<IEnumerable<QueryParameter>> parameters, bool retrieveLastInsertID);
        #endregion

        protected virtual bool HandleException(Exception e)
        {
            bool ret = false;
            var socketException = e.InnerException == null
                ? null
                : e.InnerException.InnerException as System.Net.Sockets.SocketException;

            if (socketException == null)
                socketException = e.InnerException as System.Net.Sockets.SocketException;

            if (socketException != null)
            {
                // Handle socket exception. Error codes:
                // http://msdn2.microsoft.com/en-us/library/ms740668.aspx
                // 10052 = Network dropped connection on reset.
                // 10053 = Software caused connection abort.
                // 10054 = Connection reset by peer.
                // 10057 = Socket is not connected.
                // 10058 = Cannot send after socket shutdown.
                switch (socketException.ErrorCode)
                {
                    case 10052:
                    case 10053:
                    case 10054:
                    case 10057:
                    case 10058:
                        ret = true;
                        break;
                }

                if (log.IsWarnEnabled)
                    log.WarnFormat("Socket exception: ({0}) {1}; repeat: {2}", socketException.ErrorCode, socketException.Message, ret);
            }

            return ret;
        }

        protected abstract bool HandleSQLException(Exception e);
    }
}
