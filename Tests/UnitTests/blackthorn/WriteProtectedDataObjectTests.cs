using DOL.Database;
using DOL.Database.Attributes;
using DOL.Database.Connection;
using DOL.Database.Transaction;

namespace DOL.GS.Tests;

public sealed class WriteProtectedDataObjectTests
{
    [Fact]
    public void FindObjectByKey_without_relations_returns_object_that_cannot_be_written()
    {
        var stored = new TestDataObject
        {
            Id = "account-key",
            Value = 1,
            IsPersisted = true,
            Dirty = false
        };
        var database = new RecordingObjectDatabase(stored);

        TestDataObject loaded = database.FindObjectByKey<TestDataObject>(stored.Id, loadRelations: false);

        Assert.True(loaded.IsDatabaseWriteProtected);
        Assert.Equal(stored.ObjectId, loaded.ObjectId);

        loaded.Value = 2;

        Assert.False(database.SaveObject(loaded));
        Assert.False(database.AddObject(loaded));
        Assert.False(database.DeleteObject(loaded));
        Assert.Equal(0, database.SaveCalls);
        Assert.Equal(0, database.AddCalls);
        Assert.Equal(0, database.DeleteCalls);
    }

    [DataTable(TableName = "WriteProtectedDataObjectTest")]
    private sealed class TestDataObject : DataObject
    {
        private string _id = string.Empty;
        private int _value;

        [PrimaryKey]
        public string Id
        {
            get => _id;
            set
            {
                _id = value;
                Dirty = true;
            }
        }

        [DataElement]
        public int Value
        {
            get => _value;
            set
            {
                _value = value;
                Dirty = true;
            }
        }
    }

    private sealed class RecordingObjectDatabase : ObjectDatabase
    {
        private readonly DataObject _stored;

        public RecordingObjectDatabase(DataObject stored)
            : base(string.Empty)
        {
            _stored = stored;
            var handler = new DataTableHandler(stored.GetType());
            TableDatasets.Add(handler.TableName, handler);
        }

        public int AddCalls { get; private set; }
        public int SaveCalls { get; private set; }
        public int DeleteCalls { get; private set; }

        public override string Escape(string rawInput) => rawInput;

        protected override IEnumerable<DataObject> FindObjectByKeyImpl(DataTableHandler tableHandler, IEnumerable<object> keys)
        {
            return keys.Select(_ => _stored);
        }

        protected override IEnumerable<bool> AddObjectImpl(DataTableHandler tableHandler, IEnumerable<DataObject> dataObjects)
        {
            DataObject[] objects = dataObjects.ToArray();
            AddCalls += objects.Length;
            return objects.Select(_ => true);
        }

        protected override IEnumerable<bool> SaveObjectImpl(DataTableHandler tableHandler, IEnumerable<DataObject> dataObjects)
        {
            DataObject[] objects = dataObjects.ToArray();
            SaveCalls += objects.Length;
            return objects.Select(_ => true);
        }

        protected override IEnumerable<bool> DeleteObjectImpl(DataTableHandler tableHandler, IEnumerable<DataObject> dataObjects)
        {
            DataObject[] objects = dataObjects.ToArray();
            DeleteCalls += objects.Length;
            return objects.Select(_ => true);
        }

        protected override List<List<DataObject>> SelectObjectsImpl(
            DataTableHandler tableHandler,
            string whereExpression,
            IEnumerable<IEnumerable<QueryParameter>> parameters,
            EIsolationLevel isolation)
        {
            return [];
        }

        protected override List<DataObject> SelectObjectsRawImpl(DataTableHandler tableHandler, string whereExpression)
        {
            return [];
        }

        protected override List<List<DataObject>> MultipleSelectObjectsImpl(
            DataTableHandler tableHandler,
            IEnumerable<WhereClause> whereClauseBatch)
        {
            return [];
        }

        protected override int GetObjectCountImpl<TObject>(string whereExpression)
        {
            return 0;
        }
    }
}
