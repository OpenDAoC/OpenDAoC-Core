using Blackthorn.GS.QuestDirector;
using DOL.GS;
using DOL.GS.Quests;

namespace Blackthorn.UnitTests;

public sealed class QuestOfferPerformanceTests
{
    [Fact]
    public void NativeOfferRetainsStoryGoalAndCurrencyRewards()
    {
        var definition = QuestDirectorXmlLoader.Parse("""
            <quest id="perf-offer" name="An Offer" startNpcId="giver">
              <story>A shared story.</story>
              <steps><step id="first"><goal>Speak with the giver.</goal><objectives><interact-npc npcId="giver" /></objectives></step></steps>
              <rewards experience="125" money="42" />
            </quest>
            """);
        RewardQuestTemplate offer = QuestDirectorOfferService.BuildNativeOffer(null, definition);
        Assert.Equal("A shared story.", offer.Story);
        Assert.Equal("Speak with the giver.", Assert.Single(offer.Goals).Description);
        Assert.Equal(125, offer.RewardXP);
        Assert.Equal(42, offer.RewardMoney);
    }

    [Fact]
    public void NpcExistenceMatchesWorldEnumeration()
    {
        Assert.Equal(WorldMgr.GetAllNPCs().Count > 0, WorldMgr.HasNPCs());
    }
}
