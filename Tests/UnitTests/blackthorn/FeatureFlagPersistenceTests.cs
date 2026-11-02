using System.Data.SQLite;
using DOL.Database;
using DOL.Database.Connection;
using DOL.Database.Handlers;
using DOL.GS.Services;

namespace Blackthorn.UnitTests;

public sealed class FeatureFlagPersistenceTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"feature-flags-{Guid.NewGuid():N}.sqlite");
    private readonly SqliteObjectDatabase _database;
    private readonly FeatureFlagPersistence _persistence;
    private const string Key = "new-crafting-ui";

    public FeatureFlagPersistenceTests()
    {
        _database = new SqliteObjectDatabase($"Data Source={_path};Pooling=False");
        _persistence = new FeatureFlagPersistence(EConnectionType.DATABASE_SQLITE, $"Data Source={_path};Pooling=False");
        _database.RegisterDataObject(typeof(DbFeatureFlag));
        _database.RegisterDataObject(typeof(DbFeatureFlagCharacter));
        _database.RegisterDataObject(typeof(DbFeatureFlagAccount));
        Assert.True(_database.AddObject(new DbFeatureFlag { Key = Key, Revision = 1 }));
    }

    [Fact]
    public void FeatureFlagSavePersistsConfigurationAndRevision()
    {
        DbFeatureFlag row = Load();
        Assert.False(row.Dirty);
        row.IsActive = true;
        row.Description = "updated";
        row.MinPrivLevel = 3;
        row.Revision = 2;
        Assert.True(row.Dirty);
        Assert.True(Save(row, 1));
        DbFeatureFlag saved = Load();
        Assert.True(saved.IsActive);
        Assert.Equal("updated", saved.Description);
        Assert.Equal(3, saved.MinPrivLevel);
        Assert.Equal(2, saved.Revision);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GrantAndRevisionCommitTogetherAndRejectStaleWriter(bool account)
    {
        DbFeatureFlag row = Load();
        row.IsActive = true;
        row.Revision = 2;
        DataObject grant = account
            ? new DbFeatureFlagAccount { FlagKey = Key, AccountName = "owner" }
            : new DbFeatureFlagCharacter { FlagKey = Key, CharacterId = "character" };
        Assert.True(Save(row, 1, grant));
        Assert.True(Load().IsActive);
        Assert.Equal(2, Load().Revision);
        Assert.Equal(1, GrantCount(account));
        Assert.False(Save(row, 1, grant, remove: true));
        Assert.Equal(1, GrantCount(account));
        row.Revision = 3;
        Assert.True(Save(row, 2, grant, remove: true));
        Assert.Equal(0, GrantCount(account));
        Assert.Equal(3, Load().Revision);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void GrantStatementFailureRollsBackConfigurationAndRevision(bool account, bool remove)
    {
        DataObject grant = account
            ? new DbFeatureFlagAccount { FlagKey = Key, AccountName = "owner" }
            : new DbFeatureFlagCharacter { FlagKey = Key, CharacterId = "character" };
        if (remove) Assert.True(_database.AddObject(grant));
        string table = account ? "FeatureFlagAccount" : "FeatureFlagCharacter";
        string operation = remove ? "DELETE" : "INSERT";
        using (var connection = new SQLiteConnection($"Data Source={_path};Pooling=False"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = $"CREATE TRIGGER fail_grant BEFORE {operation} ON `{table}` BEGIN SELECT RAISE(ABORT, 'injected failure'); END";
            command.ExecuteNonQuery();
        }
        DbFeatureFlag row = Load();
        row.IsActive = true;
        row.Revision = 2;
        Assert.ThrowsAny<Exception>(() => Save(row, 1, grant, remove));
        Assert.False(Load().IsActive);
        Assert.Equal(1, Load().Revision);
        Assert.Equal(remove ? 1 : 0, GrantCount(account));
    }

    [Fact]
    public void MatchingConditionCannotUpdateAnotherPrimaryKey()
    {
        Assert.True(_database.AddObject(new DbFeatureFlag { Key = "other", Revision = 1 }));
        DbFeatureFlag row = Load();
        row.Revision = 2;
        Assert.True(Save(row, 1));
        Assert.Equal(2, Load().Revision);
        Assert.Equal(1, _database.FindObjectByKey<DbFeatureFlag>("other").Revision);
    }

    [Fact]
    public void MissingRowDoesNotInsertRelatedObject()
    {
        var row = new DbFeatureFlag { Key = "missing", Revision = 2 };
        var grant = new DbFeatureFlagAccount { FlagKey = "missing", AccountName = "owner" };
        Assert.False(Save(row, 1, grant));
        Assert.False(row.IsPersisted);
        Assert.False(grant.IsPersisted);
        Assert.Equal(0, GrantCount(account: true));
        Assert.Equal(1, Load().Revision);
    }

    private bool Save(DbFeatureFlag row, int expectedRevision, DataObject? grant = null, bool remove = false) =>
        _persistence.TrySave(row, expectedRevision, grant, remove);

    private DbFeatureFlag Load() => _database.FindObjectByKey<DbFeatureFlag>(Key);
    private int GrantCount(bool account) => account
        ? _database.SelectAllObjects<DbFeatureFlagAccount>().Count
        : _database.SelectAllObjects<DbFeatureFlagCharacter>().Count;

    public void Dispose() => File.Delete(_path);
}
