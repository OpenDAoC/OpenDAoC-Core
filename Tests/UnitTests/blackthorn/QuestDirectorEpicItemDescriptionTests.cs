using Blackthorn.GS.QuestDirector;

namespace Blackthorn.UnitTests;

public sealed class QuestDirectorEpicItemDescriptionTests
{
    [Fact]
    public void ParsesItemDescription()
    {
        QuestDirectorDefinition quest = QuestDirectorXmlLoader.Parse("""
            <quest id="epic-trial" version="1" name="The Epic Trial" startNpcId="giver" minLevel="5" maxLevel="10">
              <items><item id="quest-item" name="Quest Item" model="1" description="THIS ITEM IS PART OF THE EPIC TRIAL EPIC QUEST - DO NOT DELETE IT - YOU WILL NOT BE ABLE TO COMPLETE THE QUEST IF YOU DO!" /></items>
              <steps><step id="step"><objectives><collect-item itemId="quest-item" /></objectives></step></steps>
            </quest>
            """, "quest-director/epic/test.quest.xml");

        Assert.Equal(
            "THIS ITEM IS PART OF THE EPIC TRIAL EPIC QUEST - DO NOT DELETE IT - YOU WILL NOT BE ABLE TO COMPLETE THE QUEST IF YOU DO!",
            Assert.Single(quest.Items).Description);
    }
}
