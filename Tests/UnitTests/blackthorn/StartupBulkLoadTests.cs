using System.Data;
using System.Reflection;
using DOL.Database;
using DOL.GS;
using DOL.GS.Housing;
using DOL.GS.GameEvents;

namespace Blackthorn.UnitTests;

public sealed class StartupBulkLoadTests
{
    [Fact]
    public void MerchantIndexReadsOnlyIdsAndPreservesOrdinalCaseInsensitiveMembership()
    {
        IObjectDatabase database = DispatchProxy.Create<IObjectDatabase, QueryDatabase>();
        var recording = (QueryDatabase)database;
        recording.ReaderRows = new DataTable();
        recording.ReaderRows.Columns.Add("ItemTemplateID", typeof(string));
        foreach (string? id in new string?[] { "Sword", "SWORD", "shield", "", null, "é", "e" })
            recording.ReaderRows.Rows.Add((object?)id ?? DBNull.Value);

        var ids = MerchantData.LoadMerchantItemIds(database);

        Assert.Equal(4, ids.Count);
        Assert.Contains("sword", ids);
        Assert.Contains("SHIELD", ids);
        Assert.Contains("é", ids);
        Assert.Contains("e", ids);
        Assert.Equal(1, recording.Calls);
        Assert.Equal("SELECT `ItemTemplateID` FROM `MerchantItem`", recording.LastSql);
        Assert.Empty(recording.LastParameters!);
    }

    [Fact]
    public void FailedMerchantReaderCannotPublishPartialIndex()
    {
        IObjectDatabase database = DispatchProxy.Create<IObjectDatabase, QueryDatabase>();
        var recording = (QueryDatabase)database;
        recording.ReaderRows = new DataTable();
        recording.ReaderRows.Columns.Add("ItemTemplateID", typeof(string));
        recording.CloseReader = true;
        recording.SuppressReaderExceptions = true;

        Assert.Throws<InvalidOperationException>(() => MerchantData.LoadMerchantItemIds(database));
    }

    [Fact]
    public void HundredsOfGuildRostersUseOneCharacterQueryAndPreserveCaseInsensitiveMembership()
    {
        IObjectDatabase database = DispatchProxy.Create<IObjectDatabase, QueryDatabase>();
        var recording = (QueryDatabase)database;
        var first = new DbCoreCharacter { ObjectId = "first", GuildID = "GUILD-1", Name = "First", Level = 50, Class = 2, GuildRank = 3, GuildNote = "note", RealmLevel = 42 };
        var second = new DbCoreCharacter { ObjectId = "second", GuildID = "guild-499", Name = "Second" };
        recording.Rows[typeof(DbCoreCharacter)] = new List<DbCoreCharacter> { first, second };
        var guilds = new List<DbGuild>();
        for (int i = 0; i < 500; i++) guilds.Add(new DbGuild { GuildID = "guild-" + i });

        var result = GuildMgr.LoadGuildMemberRows(database, guilds);

        Assert.Equal(1, recording.Calls);
        Assert.Equal(500, recording.LastParameters!.Length);
        var row = Assert.Single(result["guild-1"]);
        Assert.Equal(first.ObjectId, row.Id);
        Assert.Equal(first.Name, row.Name);
        Assert.Equal(first.Level, row.Level);
        Assert.Equal(first.Class, row.ClassId);
        Assert.Equal(first.GuildRank, row.Rank);
        Assert.Equal(first.GuildNote, row.Note);
        Assert.Equal(first.RealmLevel, row.RealmLevel);
        Assert.Equal(first.LastPlayed, row.LastPlayed);
        Assert.Equal(second.ObjectId, Assert.Single(result["GUILD-499"]).Id);
        Assert.False(result.ContainsKey("guild-250"));
    }

    [Fact]
    public void NullLastPlayedLoadsAsDefaultInsteadOfFailingGuildStartup()
    {
        IObjectDatabase database = DispatchProxy.Create<IObjectDatabase, QueryDatabase>();
        var recording = (QueryDatabase)database;
        recording.ReaderRows = new DataTable();
        foreach (string column in new[] { "GuildID", "Id", "Name" }) recording.ReaderRows.Columns.Add(column, typeof(string));
        foreach (string column in new[] { "Level", "Class", "Rank" }) recording.ReaderRows.Columns.Add(column, typeof(int));
        recording.ReaderRows.Columns.Add("LastPlayed", typeof(DateTime));
        recording.ReaderRows.Columns.Add("Note", typeof(string));
        recording.ReaderRows.Columns.Add("RealmLevel", typeof(int));
        recording.ReaderRows.Rows.Add("guild-1", "char-1", "Never", 1, 2, 9, DBNull.Value, DBNull.Value, 0);

        var result = GuildMgr.LoadGuildMemberRows(database, [new DbGuild { GuildID = "guild-1" }]);

        var row = Assert.Single(result["guild-1"]);
        Assert.Equal(default, row.LastPlayed);
        Assert.Null(row.Note);
    }

    [Fact]
    public void EmptyGuildCatalogDoesNotQueryCharacters()
    {
        IObjectDatabase database = DispatchProxy.Create<IObjectDatabase, QueryDatabase>();
        Assert.Empty(GuildMgr.LoadGuildMemberRows(database, []));
        Assert.Equal(0, ((QueryDatabase)database).Calls);
    }

    [Fact]
    public void FailedRosterReaderCannotReturnPartialGuildData()
    {
        IObjectDatabase database = DispatchProxy.Create<IObjectDatabase, QueryDatabase>();
        var recording = (QueryDatabase)database;
        recording.Rows[typeof(DbCoreCharacter)] = new List<DbCoreCharacter>();
        recording.CloseReader = true;
        recording.SuppressReaderExceptions = true;
        var error = Assert.Throws<InvalidOperationException>(() => GuildMgr.LoadGuildMemberRows(database,
            [new DbGuild { GuildID = "guild-1" }]));
        Assert.Contains("closed", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void HundredsOfHouseholdsUseFiveQueriesAndRowsRemainPartitionedByHouse()
    {
        IObjectDatabase database = DispatchProxy.Create<IObjectDatabase, QueryDatabase>();
        var recording = (QueryDatabase)database;
        var indoor = new DbHouseIndoorItem { HouseNumber = 1, Model = 500 };
        var outdoor = new DbHouseOutdoorItem { HouseNumber = 499 };
        var character = new DbHouseCharsXPerms { HouseNumber = 1 };
        var permission = new DbHousePermissions { HouseNumber = 1, PermissionLevel = 1 };
        var otherPermission = new DbHousePermissions { HouseNumber = 499, PermissionLevel = 2 };
        var hook = new DbHouseHookPointItem { HouseNumber = 499 };
        recording.Rows[typeof(DbHouseIndoorItem)] = new List<DbHouseIndoorItem> { indoor };
        recording.Rows[typeof(DbHouseOutdoorItem)] = new List<DbHouseOutdoorItem> { outdoor };
        recording.Rows[typeof(DbHouseCharsXPerms)] = new List<DbHouseCharsXPerms> { character };
        recording.Rows[typeof(DbHousePermissions)] = new List<DbHousePermissions> { permission, otherPermission };
        recording.Rows[typeof(DbHouseHookPointItem)] = new List<DbHouseHookPointItem> { hook };
        var houses = new List<int>();
        for (int i = 0; i < 500; i++) houses.Add(i);

        var snapshot = new HouseStartupData(database, houses);

        Assert.Equal(5, recording.Calls);
        Assert.Equal(500, recording.LastWhere!.Parameters.Length);
        Assert.Same(indoor, Assert.Single(snapshot.Indoor(1)));
        Assert.Empty(snapshot.Indoor(499));
        Assert.Same(outdoor, Assert.Single(snapshot.Outdoor(499)));
        Assert.Empty(snapshot.Outdoor(1));
        Assert.Same(character, Assert.Single(snapshot.Characters(1)));
        Assert.Same(permission, Assert.Single(snapshot.Permissions(1)));
        Assert.Same(otherPermission, Assert.Single(snapshot.Permissions(499)));
        Assert.Same(hook, Assert.Single(snapshot.Hooks(499)));
        Assert.Empty(snapshot.Hooks(1));
        Assert.Empty(snapshot.Indoor(250));
        Assert.Equal(5, recording.Calls);
    }

    [Fact]
    public void EmptyHouseRowsDoNotFallBackToPerHouseQueries()
    {
        IObjectDatabase database = DispatchProxy.Create<IObjectDatabase, QueryDatabase>();
        var snapshot = new HouseStartupData(database, [1, 2]);
        var first = new GameHouse(new DbHouse { HouseNumber = 1 });
        var second = new GameHouse(new DbHouse { HouseNumber = 2 });

        first.LoadFromDatabase(snapshot);
        second.LoadFromDatabase(snapshot);

        Assert.Empty(first.IndoorItems);
        Assert.Empty(second.PermissionLevels);
        Assert.Equal(5, ((QueryDatabase)database).Calls);
    }

    [Fact]
    public void NoOwnedHousesDoNotReadAnyFurnitureOrPermissions()
    {
        IObjectDatabase database = DispatchProxy.Create<IObjectDatabase, QueryDatabase>();
        var snapshot = new HouseStartupData(database, []);
        Assert.Empty(snapshot.Indoor(1));
        Assert.Empty(snapshot.Characters(1));
        Assert.Empty(snapshot.Permissions(1));
        Assert.Equal(0, ((QueryDatabase)database).Calls);
    }

    public class QueryDatabase : DispatchProxy
    {
        public readonly Dictionary<Type, object> Rows = new();
        public int Calls;
        public WhereClause? LastWhere;
        public QueryParameter[]? LastParameters;
        public bool CloseReader;
        public bool SuppressReaderExceptions;
        public DataTable? ReaderRows;
        public string? LastSql;

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            if (method!.Name == nameof(IObjectDatabase.ExecuteReader))
            {
                Calls++;
                LastSql = (string)args![0]!;
                LastParameters = ((IEnumerable<QueryParameter>)args![1]!).ToArray();
                var table = ReaderRows ?? new DataTable();
                if (ReaderRows == null)
                {
                    foreach (string column in new[] { "GuildID", "Id", "Name" }) table.Columns.Add(column, typeof(string));
                    foreach (string column in new[] { "Level", "Class", "Rank" }) table.Columns.Add(column, typeof(int));
                    table.Columns.Add("LastPlayed", typeof(DateTime));
                    table.Columns.Add("Note", typeof(string));
                    table.Columns.Add("RealmLevel", typeof(int));
                    foreach (var character in (List<DbCoreCharacter>)Rows[typeof(DbCoreCharacter)])
                        table.Rows.Add(character.GuildID, character.ObjectId, character.Name, character.Level,
                            character.Class, character.GuildRank, character.LastPlayed, character.GuildNote, character.RealmLevel);
                }
                using IDataReader reader = table.CreateDataReader();
                if (CloseReader) reader.Close();
                try { ((Action<IDataReader>)args[2]!)(reader); }
                catch when (SuppressReaderExceptions) { }
                return null;
            }
            if (method!.Name != nameof(IObjectDatabase.SelectObjects))
                throw new InvalidOperationException("Unexpected database call: " + method.Name);
            Calls++;
            LastWhere = (WhereClause)args![0]!;
            Type rowType = method.GetGenericArguments()[0];
            return Rows.TryGetValue(rowType, out object? rows) ? rows : Activator.CreateInstance(typeof(List<>).MakeGenericType(rowType));
        }
    }
}
