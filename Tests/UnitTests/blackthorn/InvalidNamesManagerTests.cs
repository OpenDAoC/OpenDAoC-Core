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
    // Same non-vowel 4+ times in a row.
    [InlineData("Brrr", false)]
    [InlineData("Aaaaron", false)]
    [InlineData("Schwartz", false)]
    [InlineData("Gwyllt", false)]
    [InlineData("Brrrrt", true)]
    [InlineData("Zzzzz", true)]
    [InlineData("HMMMM", true)]
    [InlineData("Legolassss", true)]
    // Barcode names made of I/i/l.
    [InlineData("Ilsa", false)]
    [InlineData("Lilli", false)]
    [InlineData("Illyria", false)]
    [InlineData("Phillip", false)]
    [InlineData("William", false)]
    [InlineData("Illi", true)]
    [InlineData("Iiii", true)]
    [InlineData("IlIlIl", true)]
    [InlineData("lIlI", true)]
    [InlineData("IlIlbob", true)]
    [InlineData("Illliiillililillil", true)]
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

    [Theory]
    [InlineData("Domnall", "Ilchelgach", false)] // joined "DomnallIlchelgach" has llIl mid-word
    [InlineData("Bob", "Smith", false)]
    [InlineData("Bob", "Illll", true)]
    [InlineData("Kisss", "Ssss", true)]
    public void ShippedRulesCheckFirstAndLastNameTogether(string first, string last, bool invalid)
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
            Assert.Equal(invalid, manager[first, last]);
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
