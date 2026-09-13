using System.Collections.Generic;
using System.IO;
using System.Linq;
using Blackthorn.GS;
using DOL.Database;
using DOL.Database.Attributes;

namespace Blackthorn.UnitTests;

public sealed class DirectorOverloadTests
{
    [Fact]
    public void ResolvesDirectorRelativeFileKey()
    {
        string directory = Path.Combine(Path.GetTempPath(), "director-overload-tests", "npc-director");
        string path = Path.Combine(directory, "towns", "guard.npc.xml");
        IReadOnlyDictionary<string, string> overrides = new Dictionary<string, string>
        {
            ["towns/guard.npc.xml"] = "<npc id=\"database-guard\" name=\"Database Guard\" model=\"1\" level=\"1\" />"
        };

        Assert.True(DirectorOverloadStore.TryGet(overrides, path, directory, out string contents));
        Assert.Contains("database-guard", contents);
    }

    [Fact]
    public void DirectorOverloadUsesKeyAsPrimaryKeyAndContentsAsText()
    {
        DataTableHandler table = new(typeof(DbDirectorOverload));

        Assert.Equal("directoroverload", table.TableName);
        Assert.Equal("Key", table.PrimaryKey.ColumnName);
        Assert.Equal(typeof(string), table.FieldElementBindings.Single(binding => binding.ColumnName == "Contents").ValueType);
        Assert.Equal(255, table.FieldElementBindings.Single(binding => binding.ColumnName == "Key").DataElement.Varchar);
    }
}
