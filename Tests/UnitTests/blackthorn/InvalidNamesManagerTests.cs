using System;
using System.IO;
using DOL.GS;

namespace Blackthorn.UnitTests;

public sealed class InvalidNamesManagerTests
{
    [Theory]
    [InlineData("Grape", false)]
    [InlineData("Draper", false)]
    [InlineData("Peacock", false)]
    [InlineData("Scunthorpe", false)]
    [InlineData("Essex", false)]
    [InlineData("Standard", false)]
    [InlineData("Marian", false)]
    [InlineData("Spoons", false)]
    [InlineData("Muslim", false)]
    [InlineData("Transport Guild", false)]
    [InlineData("Knights of Blackthorn", false)]
    [InlineData("GRAPE GUARDIANS", false)]
    [InlineData("rape", true)]
    [InlineData("The Rapist", true)]
    [InlineData("FUCK", true)]
    [InlineData("nigger", true)]
    [InlineData("KuKluxKlan", true)]
    [InlineData("Admin", true)]
    public void ShippedRulesBlockSevereNamesWithoutCommonFalsePositives(string name, bool invalid)
    {
        var assembly = typeof(InvalidNamesManager).Assembly;
        string resourceName = Assert.Single(assembly.GetManifestResourceNames(),
            candidate => candidate.EndsWith(".config.invalidnames.txt", StringComparison.Ordinal));
        using Stream resource = assembly.GetManifestResourceStream(resourceName)!;
        using StreamReader reader = new(resource);
        string filePath = Path.GetTempFileName();
        try
        {
            File.WriteAllText(filePath, reader.ReadToEnd());
            InvalidNamesManager manager = new(filePath);
            Assert.Equal(invalid, manager[name]);
        }
        finally
        {
            File.Delete(filePath);
        }
    }

    [Fact]
    public void MatchesContainsAndRegexRulesCaseInsensitively()
    {
        string filePath = Path.GetTempFileName();
        try
        {
            InvalidNamesManager manager = new(filePath);
            manager.LoadFromLines([
                "  bob  # inline comment",
                "/admin[0-9]+/",
                "# ignored comment",
                "   ",
            ]);

            Assert.True(manager["BigBobTheBrave"]);
            Assert.True(manager["ADMIN42"]);
            Assert.False(manager["Alice"]);
            Assert.True(manager["Alice", "Bob"]);
        }
        finally
        {
            File.Delete(filePath);
        }
    }

    [Fact]
    public void IgnoresMalformedRegexRules()
    {
        string filePath = Path.GetTempFileName();
        try
        {
            InvalidNamesManager manager = new(filePath);
            manager.LoadFromLines(["/[unterminated/"]);

            Assert.False(manager["SafeName"]);
        }
        finally
        {
            File.Delete(filePath);
        }
    }
}
