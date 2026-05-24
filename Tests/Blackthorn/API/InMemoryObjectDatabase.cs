using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using DOL.Database;

namespace DOL.GS.Blackthorn.API
{
    internal sealed class InMemoryObjectDatabase : IObjectDatabase
    {
        private readonly ConcurrentDictionary<Type, ConcurrentDictionary<object, DataObject>> _objects = new();

        public bool AddObject(DataObject dataObject)
        {
            if (dataObject == null)
                return false;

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

        public IList<TObject> FindObjectsByKey<TObject>(IEnumerable<object> keys) where TObject : DataObject
        {
            return (keys ?? Enumerable.Empty<object>())
                .Select(FindObjectByKey<TObject>)
                .Where(dataObject => dataObject != null)
                .ToList();
        }

        public TObject SelectObject<TObject>(WhereClause whereClause) where TObject : DataObject
        {
            throw new NotSupportedException("Use explicit seeded objects or FindObjectByKey in fast API endpoint tests.");
        }

        public IList<TObject> SelectObjects<TObject>(WhereClause whereClause) where TObject : DataObject
        {
            throw new NotSupportedException("Use explicit seeded objects or FindObjectByKey in fast API endpoint tests.");
        }

        public List<TObject> SelectObjectsRaw<TObject>(string rawWhere) where TObject : DataObject
        {
            throw new NotSupportedException("Raw SQL is not available in fast API endpoint tests.");
        }

        public IList<IList<TObject>> MultipleSelectObjects<TObject>(IEnumerable<WhereClause> whereClauseBatch) where TObject : DataObject
        {
            throw new NotSupportedException("Use explicit seeded objects in fast API endpoint tests.");
        }

        public IList<TObject> SelectAllObjects<TObject>() where TObject : DataObject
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

        private static object GetPrimaryKey(DataObject dataObject)
        {
            return dataObject switch
            {
                DbAccount account => account.Name,
                _ => dataObject.ObjectId
            };
        }
    }
}
