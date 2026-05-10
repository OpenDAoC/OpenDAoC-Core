using Blackthorn.GS;

namespace Blackthorn.UnitTests;

public sealed class ZoneTaskGenNameCleanupTests
{
    [Theory]
    [Trait("Category", "Unit")]
    [InlineData("Echoes of The Barfog Hills", "The Barfog Hills")]
    [InlineData("of The Barfog Hills", "The Barfog Hills")]
    [InlineData("of the Fallen", "Fallen")]
    [InlineData("Of The Lost Camp", "The Lost Camp")]
    [InlineData("Echo of a Fallen Watch", "Fallen Watch")]
    [InlineData("Shadows Of The Marsh", "Shadows of the Marsh")]
    public void CleanupGeneratedQuestName_RemovesDanglingLeadingPreposition(string generatedName, string expected)
    {
        string cleaned = ZoneTaskGen.CleanupGeneratedQuestName(generatedName);

        Assert.Equal(expected, cleaned);
        Assert.DoesNotMatch("^(?i:of|for|from|against|with|to|in|at|by)\\s+", cleaned);
    }
}
