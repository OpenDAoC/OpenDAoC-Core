using DOL.Database;
using DOL.Database.Attributes;

namespace Blackthorn.UnitTests;

public sealed class DataObjectIdentityTests
{
    [Fact]
    public void NewObjectsHaveStableDistinctIds()
    {
        var ids = new HashSet<string>();
        for (int i = 0; i < 100; i++)
        {
            var obj = new IdentityObject();
            string id = obj.ObjectId;
            Assert.True(Guid.TryParse(id, out _));
            Assert.Equal(id, obj.ObjectId);
            Assert.True(ids.Add(id));
        }
    }

    [Fact]
    public void StoredIdReplacesDefaultAndInvalidatesCachedHash()
    {
        var obj = new IdentityObject { ObjectId = "stored-id" };
        Assert.Equal("stored-id", obj.ObjectId);
        Assert.Equal("stored-id".GetHashCode(), obj.GetHashCode());
        obj.ObjectId = "replacement-id";
        Assert.Equal("replacement-id".GetHashCode(), obj.GetHashCode());
    }

    [Fact]
    public void ExplicitNullRemainsNull()
    {
        var obj = new IdentityObject { ObjectId = null! };
        Assert.Null(obj.ObjectId);
        obj.TakeSnapshot();
        Assert.Null(obj.ObjectId);
    }

    [Fact]
    public void SnapshotDoesNotChangeIdentityOrReportIdentityAsDirty()
    {
        var obj = new IdentityObject();
        obj.TakeSnapshot();

        Assert.Empty(obj.GetDirtyBindings(new DataTableHandler(typeof(IdentityObject))));
    }

    [Fact]
    public void CloneReceivesItsOwnIdAndIsNotPersisted()
    {
        var original = new IdentityObject { IsPersisted = true };
        var clone = (IdentityObject)original.Clone();

        Assert.NotEqual(original.ObjectId, clone.ObjectId);
        Assert.True(Guid.TryParse(clone.ObjectId, out _));
        Assert.False(clone.IsPersisted);
    }

    [Fact]
    public void ConcurrentFirstReadersObserveOneIdentity()
    {
        var obj = new IdentityObject();
        var ids = new string[1000];
        Parallel.For(0, ids.Length, i => ids[i] = obj.ObjectId);

        Assert.All(ids, id => Assert.Equal(obj.ObjectId, id));
    }

    [Fact]
    public void DetachedSiegeWriteCopiesRetainNewRowIdentity()
    {
        var award = new DbSiegeAward();
        var awardCopy = award.CopyForWrite();
        Assert.Equal(award.ObjectId, awardCopy.ObjectId);

        var record = new DbSiegeRecord();
        var recordCopy = record.CopyForWrite();
        Assert.Equal(record.ObjectId, recordCopy.ObjectId);
    }

    [DataTable(TableName = "StartupIdentityTest")]
    private sealed class IdentityObject : DataObject
    {
        [DataElement]
        public string Identity { get => ObjectId; set => ObjectId = value; }
    }
}
