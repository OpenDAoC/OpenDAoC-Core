using Blackthorn.GS;

namespace Blackthorn.UnitTests;

public sealed class QuestStoryVoiceTests
{
    [Fact]
    [Trait("Category", "Unit")]
    public void RejectsStoryThatOpensByNarratingTheSpeaker()
    {
        // The observed regression: an accept window reading
        // "Sydney in Vendo Caverns needs your help. My sister is trapped inside..."
        Assert.True(ZoneTaskGen.IsThirdPersonNarration(
            "Sydney in Vendo Caverns needs your help. My sister is trapped inside.",
            "Sydney"));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void AcceptsFirstPersonDialogue()
    {
        Assert.False(ZoneTaskGen.IsThirdPersonNarration(
            "My sister is trapped in the caverns, hiding from the Vendo guards.",
            "Sydney"));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void AllowsSpeakerToNameThemselvesLaterInTheStory()
    {
        // Only the opening is a reliable tell; self-reference mid-sentence is normal speech.
        Assert.False(ZoneTaskGen.IsThirdPersonNarration(
            "They call me Sydney, and I have a sister still down in those caverns.",
            "Sydney"));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void AllowsCollectiveGiversToNameTheirTown()
    {
        // Area tasks are given by "the people of X"; that label is descriptive, not a proper
        // name, so opening with it must not be treated as narration.
        Assert.False(ZoneTaskGen.IsThirdPersonNarration(
            "the people of Braemar have suffered enough from these raids.",
            "the people of Braemar"));
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(null, "Sydney")]
    [InlineData("", "Sydney")]
    [InlineData("Some story.", null)]
    [InlineData("Some story.", "")]
    public void TreatsMissingInputAsAcceptable(string story, string speaker)
    {
        Assert.False(ZoneTaskGen.IsThirdPersonNarration(story, speaker));
    }
}
