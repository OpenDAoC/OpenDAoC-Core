using System.IO;
using System.Linq;
using Blackthorn.GS.QuestDirector;

namespace Blackthorn.UnitTests;

public sealed class HiberniaLoreFourTreasuresIiTests
{
    private static string QuestPath
    {
        get
        {
            DirectoryInfo? root = new(AppContext.BaseDirectory);
            while (root != null && !File.Exists(Path.Combine(root.FullName,
                       "GameServer", "blackthorn", "director", "quest", "lore-hib",
                       "lore-hib-02-stone-would-not-cry.quest.xml")))
                root = root.Parent;

            return Path.Combine(root?.FullName ?? throw new DirectoryNotFoundException("Repository root not found."),
                "GameServer", "blackthorn", "director", "quest", "lore-hib",
                "lore-hib-02-stone-would-not-cry.quest.xml");
        }
    }

    [Fact]
    public void FalseKingStepKeepsItsLiveIdAndMapsTheVerifiedGrove()
    {
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(QuestPath);
        QuestDirectorStep satireStep = definition.Steps.Single(candidate => candidate.Id == "speak-the-satire");
        QuestDirectorObjective satireObjective = satireStep.Objectives.Single();
        QuestDirectorStep step = definition.Steps.Single(candidate => candidate.Id == "unmask-the-king");
        QuestDirectorObjective objective = step.Objectives.Single();

        Assert.Equal(8, definition.Version);
        Assert.Equal("use-item", satireObjective.Type);
        Assert.Equal("lore_hib_satire_stave", satireObjective.ItemId);
        Assert.Equal("Sacred Druid Grove", satireObjective.MapTarget);
        Assert.Equal("name", satireObjective.MapMatch);
        Assert.Contains("Stay at the cluricaun camp", step.Description, StringComparison.Ordinal);
        Assert.Contains("Conaire Stone-Heard", step.Goal, StringComparison.Ordinal);
        Assert.Equal("lore-hib-false-king", objective.Target);
        Assert.Equal("Sacred Druid Grove", objective.MapTarget);
        Assert.Equal("name", objective.MapMatch);
    }
}
