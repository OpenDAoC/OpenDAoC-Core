using System;
using System.IO;
using Blackthorn.GS.QuestDirector;

namespace Blackthorn.UnitTests;

public sealed class HiberniaEssenceMoonstonePromiseTests
{
    private const string MainQuestId = "hibernia-essence-epic-20-seek-the-moonstone-ii";
    private const string CrownItemId = "hibernia_essence_epic_20_silver_crown";

    [Fact]
    [Trait("Category", "Unit")]
    public void Promise_quests_are_offered_only_after_the_rylie_handoff()
    {
        QuestDirectorDefinition merlesInformant = Load("hibernia-essence-epic-15-merles-informant.quest.xml");
        QuestDirectorDefinition criostoinsPromise = Load("hibernia-essence-epic-20-criostoins-promise.quest.xml");

        foreach (QuestDirectorDefinition promise in new[] { merlesInformant, criostoinsPromise })
        {
            QuestDirectorCondition condition = Assert.Single(
                promise.Eligibility,
                candidate => candidate.Type == "quest-step" && candidate.Value == MainQuestId);

            Assert.Equal("return-to-maeve", condition.Name);
        }
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Main_quest_does_not_start_promises_early_or_delete_merles_crown()
    {
        QuestDirectorDefinition main = Load("hibernia-essence-epic-20-seek-the-moonstone-ii.quest.xml");

        Assert.DoesNotContain(main.OnAccept, action => action.Type == "start-quest");
        QuestDirectorStep rylieStep = Assert.Single(main.Steps, step => step.Id == "reach-watcher-rylie");
        Assert.DoesNotContain(rylieStep.OnComplete, action => action.Type == "start-quest");
        Assert.DoesNotContain(
            main.OnAbandon,
            action => action.Type == "remove-item" && action.Value == CrownItemId);
    }

    private static QuestDirectorDefinition Load(string fileName)
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(
                   directory.FullName,
                   "GameServer",
                   "blackthorn",
                   "director",
                   "quest",
                   "epic",
                   "prologue",
                   "hibernia",
                   fileName)))
            directory = directory.Parent;

        Assert.NotNull(directory);
        return QuestDirectorXmlLoader.LoadFile(Path.Combine(
            directory!.FullName,
            "GameServer",
            "blackthorn",
            "director",
            "quest",
            "epic",
            "prologue",
            "hibernia",
            fileName));
    }
}
