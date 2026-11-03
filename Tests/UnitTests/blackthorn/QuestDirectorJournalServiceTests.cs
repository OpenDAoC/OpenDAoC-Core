using Blackthorn.GS.QuestDirector;

namespace Blackthorn.UnitTests;

public sealed class QuestDirectorJournalServiceTests
{
    [Fact]
    public void JournalUsesAuthoredGoalWithAggregateProgress()
    {
        const string xml = """
            <quest id="sun-debt" name="Sunlight Owed to the Dead" startNpcId="cassian">
              <steps><step id="court"><title>Three Offices of Guilt</title><description>The three officers await judgment.</description><goal>Defeat Acolyte Nascita, Virilis, and Favonius Facilis.</goal><objectives><kill mobId="internal-nascita-id" /><kill mobId="internal-virilis-id" /><kill mobId="internal-favonius-id" /></objectives></step></steps>
            </quest>
            """;
        QuestDirectorRuntimeState runtime = new(QuestDirectorXmlLoader.Parse(xml));
        runtime.ApplyObjectiveSignal(new("kill", "internal-nascita-id"));

        string journal = QuestDirectorJournalService.BuildDescription(runtime);

        Assert.Equal("Defeat Acolyte Nascita, Virilis, and Favonius Facilis. (1/3)", journal);
        Assert.DoesNotContain("internal-", journal);
    }

    [Fact]
    public void JournalAppendsProgressForOneCountedObjective()
    {
        const string xml = """
            <quest id="wolves" name="Wolves" startNpcId="giver">
              <steps><step id="hunt"><title>Hunt</title><description>Thin the pack.</description><goal>Defeat five wolf nippers.</goal><objectives><kill mobId="wolf-nipper" count="5" /></objectives></step></steps>
            </quest>
            """;
        QuestDirectorRuntimeState runtime = new(QuestDirectorXmlLoader.Parse(xml));
        runtime.ApplyObjectiveSignal(new("kill", "wolf-nipper", Amount: 2));

        Assert.Equal("Defeat five wolf nippers. (2/5)", QuestDirectorJournalService.BuildDescription(runtime));
    }
}
