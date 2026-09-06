using System.Collections.Concurrent;
using System.Data;
using System.Globalization;
using System.Reflection;
using DOL.Database;
using DOL.Database.Attributes;

namespace DOL.GS.Blackthorn.API
{
    public sealed class InMemoryObjectDatabase : IObjectDatabase
    {
        private readonly ConcurrentDictionary<Type, ConcurrentDictionary<object, DataObject>> _objects = new();

        public bool AddObject(DataObject dataObject)
        {
            if (dataObject == null)
                return false;

            ValidateBeforeInsert(dataObject);
            Store(dataObject);
            return true;
        }

        public bool AddObject(IEnumerable<DataObject> dataObjects)
        {
            bool success = true;
            foreach (DataObject dataObject in dataObjects ?? Enumerable.Empty<DataObject>())
                success &= AddObject(dataObject);
            return success;
        }

        public bool SaveObject(DataObject dataObject)
        {
            if (dataObject == null)
                return false;

            Store(dataObject);
            dataObject.Dirty = false;
            dataObject.IsPersisted = true;
            return true;
        }

        public bool SaveObject(IEnumerable<DataObject> dataObjects)
        {
            bool success = true;
            foreach (DataObject dataObject in dataObjects ?? Enumerable.Empty<DataObject>())
                success &= SaveObject(dataObject);
            return success;
        }

        public bool DeleteObject(DataObject dataObject)
        {
            if (dataObject == null)
                return false;

            bool removed = false;
            object primaryKey = GetPrimaryKey(dataObject);
            foreach (ConcurrentDictionary<object, DataObject> table in _objects.Values)
                removed |= table.TryRemove(primaryKey, out _);

            dataObject.IsDeleted = removed;
            return removed;
        }

        public bool DeleteObject(IEnumerable<DataObject> dataObjects)
        {
            bool success = true;
            foreach (DataObject dataObject in dataObjects ?? Enumerable.Empty<DataObject>())
                success &= DeleteObject(dataObject);
            return success;
        }

        public TObject FindObjectByKey<TObject>(object key) where TObject : DataObject
        {
            return _objects.TryGetValue(typeof(TObject), out ConcurrentDictionary<object, DataObject> table)
                && table.TryGetValue(key, out DataObject dataObject)
                ? (TObject)dataObject
                : null;
        }

        public TObject FindObjectByKey<TObject>(object key, bool loadRelations = true) where TObject : DataObject
        {
            return FindObjectByKey<TObject>(key);
        }

        public List<TObject> FindObjectsByKey<TObject>(IEnumerable<object> keys) where TObject : DataObject
        {
            return (keys ?? Enumerable.Empty<object>())
                .Select(FindObjectByKey<TObject>)
                .Where(dataObject => dataObject != null)
                .ToList();
        }

        public TObject SelectObject<TObject>(WhereClause whereClause) where TObject : DataObject
        {
            return SelectObjects<TObject>(whereClause).FirstOrDefault();
        }

        public List<TObject> SelectObjects<TObject>(WhereClause whereClause) where TObject : DataObject
        {
            List<TObject> objects = SelectAllObjects<TObject>();
            if (whereClause == null || string.IsNullOrWhiteSpace(whereClause.ParameterizedText))
                return objects;

            return objects.Where(dataObject => MatchesWhereClause(dataObject, whereClause)).ToList();
        }

        public List<TObject> SelectObjectsRaw<TObject>(string rawWhere) where TObject : DataObject
        {
            throw new NotSupportedException("Raw SQL is not available in fast API endpoint tests.");
        }

        public List<List<TObject>> MultipleSelectObjects<TObject>(IEnumerable<WhereClause> whereClauseBatch) where TObject : DataObject
        {
            throw new NotSupportedException("Use explicit seeded objects in fast API endpoint tests.");
        }

        public List<TObject> SelectAllObjects<TObject>() where TObject : DataObject
        {
            return _objects.TryGetValue(typeof(TObject), out ConcurrentDictionary<object, DataObject> table)
                ? table.Values.Cast<TObject>().ToList()
                : new List<TObject>();
        }

        public int GetObjectCount<TObject>() where TObject : DataObject
        {
            return SelectAllObjects<TObject>().Count;
        }

        public int GetObjectCount<TObject>(string whereExpression) where TObject : DataObject
        {
            throw new NotSupportedException("Filtered counts are not available in fast API endpoint tests.");
        }

        public void RegisterDataObject(Type dataObjectType)
        {
            _objects.GetOrAdd(dataObjectType, _ => new ConcurrentDictionary<object, DataObject>());
        }

        public bool UpdateInCache<TObject>(object key) where TObject : DataObject => FindObjectByKey<TObject>(key) != null;

        public bool UpdateObjsInCache<TObject>(IEnumerable<object> keys) where TObject : DataObject
        {
            return (keys ?? Enumerable.Empty<object>()).All(key => FindObjectByKey<TObject>(key) != null);
        }

        public void FillObjectRelations(DataObject dataObject) { }

        public void FillObjectRelations(IEnumerable<DataObject> dataObjects) { }

        public string Escape(string rawInput) => rawInput?.Replace("'", "''") ?? string.Empty;

        public bool ExecuteNonQuery(string rawQuery) => throw new NotSupportedException("Raw SQL is not available in fast API endpoint tests.");

        public bool ExecuteNonQuery(string rawQuery, IEnumerable<QueryParameter> parameters) =>
            throw new NotSupportedException("Raw SQL is not available in fast API endpoint tests.");

        public void ExecuteReader(string rawQuery, IEnumerable<QueryParameter> parameters, Action<IDataReader> read)
        {
            throw new NotSupportedException("Raw SQL is not available in fast API endpoint tests.");
        }

        private void Store(DataObject dataObject)
        {
            ConcurrentDictionary<object, DataObject> table = _objects.GetOrAdd(dataObject.GetType(), _ => new ConcurrentDictionary<object, DataObject>());
            table[GetPrimaryKey(dataObject)] = dataObject;
            dataObject.IsPersisted = true;
        }

        private static bool MatchesWhereClause(DataObject dataObject, WhereClause whereClause)
        {
            string text = whereClause.ParameterizedText.Trim();
            if (!text.StartsWith("WHERE ", StringComparison.OrdinalIgnoreCase))
                throw new NotSupportedException($"Unsupported in-memory where clause: {whereClause.ParameterizedText}");

            string expression = text[6..].Trim();
            if (expression.Equals("1=0", StringComparison.OrdinalIgnoreCase))
                return false;

            string[] parts = expression.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 3)
                throw new NotSupportedException($"Unsupported in-memory where clause: {whereClause.ParameterizedText}");

            QueryParameter parameter = whereClause.Parameters.FirstOrDefault(p => p.Name == parts[2]);
            if (parameter == null)
                throw new NotSupportedException($"Unsupported in-memory where clause parameter: {whereClause.ParameterizedText}");

            object actual = GetColumnValue(dataObject, parts[0]);
            return Compare(actual, parts[1], parameter.Value);
        }

        private static object GetColumnValue(DataObject dataObject, string columnName)
        {
            if (columnName.EndsWith("_ID", StringComparison.OrdinalIgnoreCase))
                return dataObject.ObjectId;

            PropertyInfo property = dataObject.GetType().GetProperty(
                columnName,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.IgnoreCase);
            if (property == null)
                throw new NotSupportedException($"Column '{columnName}' is not supported by the in-memory test database.");

            return property.GetValue(dataObject);
        }

        private static bool Compare(object actual, string op, object expected)
        {
            return op switch
            {
                "=" => ValuesEqual(actual, expected),
                "!=" => !ValuesEqual(actual, expected),
                ">" => CompareValues(actual, expected) > 0,
                ">=" => CompareValues(actual, expected) >= 0,
                "<" => CompareValues(actual, expected) < 0,
                "<=" => CompareValues(actual, expected) <= 0,
                _ => throw new NotSupportedException($"Operator '{op}' is not supported by the in-memory test database.")
            };
        }

        private static bool ValuesEqual(object actual, object expected)
        {
            if (actual is string actualString && expected is string expectedString)
                return string.Equals(actualString, expectedString, StringComparison.OrdinalIgnoreCase);

            return Equals(actual, expected);
        }

        private static int CompareValues(object actual, object expected)
        {
            if (actual == null || expected == null)
                return Comparer<object>.Default.Compare(actual, expected);

            if (actual is IComparable comparable)
            {
                object convertedExpected = expected;
                if (expected.GetType() != actual.GetType())
                    convertedExpected = Convert.ChangeType(expected, actual.GetType(), CultureInfo.InvariantCulture);

                return comparable.CompareTo(convertedExpected);
            }

            throw new NotSupportedException($"Values of type '{actual.GetType().Name}' cannot be compared by the in-memory test database.");
        }

        private static void ValidateBeforeInsert(DataObject dataObject)
        {
            if (dataObject is not DbLfgFlag flag)
                return;

            if (string.IsNullOrEmpty(flag.CharacterName))
                throw new InvalidOperationException("DbLfgFlag.CharacterName must be populated before AddObject.");
        }

        private static object GetPrimaryKey(DataObject dataObject)
        {
            PropertyInfo primaryKey = dataObject.GetType()
                .GetProperties(BindingFlags.Instance | BindingFlags.Public)
                .FirstOrDefault(property => property.GetCustomAttribute<PrimaryKey>() is not null);

            return primaryKey?.GetValue(dataObject)
                ?? dataObject.ObjectId
                ?? throw new InvalidOperationException($"{dataObject.GetType().Name} has no primary key value.");
        }
    }
}
