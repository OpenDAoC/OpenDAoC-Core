using System;
using System.IO;
using DOL.GS;

namespace Blackthorn.UnitTests;

public sealed class InvalidNamesManagerTests
{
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
