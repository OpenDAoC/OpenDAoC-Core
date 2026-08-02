using System.Data;
using DOL.Database;

namespace Blackthorn.UnitTests;

public class DbTimeXLevelMetadataTests
{
    [Fact]
    public void CharacterLevel_HasCompositeCharacterLookupIndex()
    {
        var tableHandler = new DataTableHandler(typeof(DbTimeXLevel));
        var indexes = Assert.IsType<Dictionary<string, DataColumn[]>>(
            tableHandler.Table.ExtendedProperties["INDEXES"]);

        DataColumn[] index = Assert.Single(
            indexes,
            entry => entry.Key == "I_TimeXLevel_Character_Level").Value;

        Assert.Equal(
            new[] { nameof(DbTimeXLevel.Character_ID), nameof(DbTimeXLevel.Character_Level) },
            index.Select(column => column.ColumnName));
    }
}
