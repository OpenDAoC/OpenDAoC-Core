using DOL.Database;
using DOL.GS.Services;

namespace Blackthorn.UnitTests;

public class BestiaryTests
{
    [Fact]
    public void ManualSeedPreservesIdsAndOnlyAddsMissingEligibleNames()
    {
        using var connection = new System.Data.SQLite.SQLiteConnection("Data Source=:memory:");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE BestiarySpecies (Id INTEGER PRIMARY KEY AUTOINCREMENT, Name TEXT UNIQUE, LastTimeRowUpdated TEXT);
            CREATE TABLE Mob (Name TEXT, Realm INTEGER, Level INTEGER, Flags INTEGER);
            INSERT INTO BestiarySpecies VALUES (42, 'Werewolf', 'old');
            INSERT INTO Mob VALUES (' werewolf ',0,1,0), ('Bear',0,2,0), ('bear',0,5,0),
                ('Guard',1,1,0), ('Marker',0,1,8), ('Peaceful',0,1,16), ('Zero',0,0,0), (' ',0,1,0);
            """;
        command.ExecuteNonQuery();

        using var stream = typeof(BestiaryTests).Assembly.GetManifestResourceStream("BestiarySpecies.Prefill.sql");
        using var reader = new StreamReader(stream!);
        command.CommandText = reader.ReadToEnd();
        Assert.Equal(1, command.ExecuteNonQuery());
        Assert.Equal(0, command.ExecuteNonQuery());

        command.CommandText = "SELECT Id, Name, LastTimeRowUpdated FROM BestiarySpecies ORDER BY Id";
        using var rows = command.ExecuteReader();
        Assert.True(rows.Read());
        Assert.Equal(42, rows.GetInt32(0));
        Assert.Equal("Werewolf", rows.GetString(1));
        Assert.Equal("old", rows.GetString(2));
        Assert.True(rows.Read());
        Assert.Equal(43, rows.GetInt32(0));
        Assert.Equal("bear", rows.GetString(1).ToLowerInvariant());
        Assert.False(rows.Read());
    }

    [Fact]
    public void DuplicateKillsPreserveSnapshotAndCrossByteDiscoveriesSurviveGrowth()
    {
        var book = new DbAccountBestiary();
        Assert.True(Bestiary.Discover(book, 8));
        var first = book.Bits;
        for (int i = 0; i < 4; i++)
            Assert.False(Bestiary.Discover(book, 8));
        Assert.Same(first, book.Bits);

        Assert.True(Bestiary.Discover(book, 9));
        Assert.True(Bestiary.Discover(book, 2952));
        Assert.Equal(369, book.Bits.Length);
        Assert.Equal(128, book.Bits[0]);
        Assert.Equal(1, book.Bits[1]);
        Assert.Equal(128, book.Bits[368]);
        Assert.Single(first);
    }

    [Fact]
    public void SimultaneousDiscoveriesKeepAllBits()
    {
        var book = new DbAccountBestiary();
        Parallel.For(1, 257, id => Bestiary.Discover(book, id));
        Assert.Equal(32, book.Bits.Length);
        Assert.All(book.Bits, value => Assert.Equal(byte.MaxValue, value));
    }

    [Fact]
    public void AccountBookMergesEveryCharactersOldDiscoveries()
    {
        Assert.Null(Bestiary.Merge(new byte[][] { null, System.Array.Empty<byte>() }));

        var merged = Bestiary.Merge(new[] { new byte[] { 0b0001 }, null, new byte[] { 0b0100, 0, 0b1000 }, new byte[] { 0b0010 } });
        Assert.Equal(new byte[] { 0b0111, 0, 0b1000 }, merged);

        var book = new DbAccountBestiary { Bits = merged };
        Assert.False(Bestiary.Discover(book, 2));
        Assert.True(Bestiary.Discover(book, 4));
        Assert.Equal(0b1111, book.Bits[0]);
    }
}
