using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Blackthorn.GS.QuestDirector;

namespace Blackthorn.UnitTests;

public sealed class EpicQuestStructureValidationTests
{
    [Fact]
    public void EveryEpicQuestHasValidInteractiveWhisperStructure()
    {
        DirectoryInfo root = FindRepositoryRoot();
        string epicDirectory = Path.Combine(root.FullName, "GameServer", "blackthorn", "director", "quest", "epic");
        List<string> errors = [];

        foreach (string path in Directory.GetFiles(epicDirectory, "*.quest.xml", SearchOption.AllDirectories))
        {
            XElement quest = XDocument.Load(path).Root!;
            foreach (QuestDirectorStructureIssue issue in QuestDirectorEpicStructureValidator.Validate(quest).Where(issue => issue.Severity == QuestDirectorStructureSeverity.Error))
                errors.Add($"{Path.GetFileName(path)}: {issue.Code}: {issue.Message}");
        }

        Assert.True(errors.Count == 0, string.Join(Environment.NewLine, errors));
    }

    [Fact]
    public void ClassRoutingAuditIsVisibleWhenAClassSpecificOfferListIsIncomplete()
    {
        DirectoryInfo root = FindRepositoryRoot();
        string epicDirectory = Path.Combine(root.FullName, "GameServer", "blackthorn", "director", "quest", "epic");
        List<string> warnings = [];

        foreach (string path in Directory.GetFiles(epicDirectory, "*.quest.xml", SearchOption.AllDirectories))
        {
            XElement quest = XDocument.Load(path).Root!;
            foreach (QuestDirectorStructureIssue issue in QuestDirectorEpicStructureValidator.Validate(quest).Where(issue => issue.Code == "class-offer-coverage"))
                warnings.Add($"{Path.GetFileName(path)}: {issue.Message}");
        }

        // This is intentionally an audit assertion, not a blanket failure: fixed-giver continuation
        // chapters and unresolved production trainer anchors must be reviewed against source/DB data.
        // Keep the count explicit so a new incomplete class list cannot disappear silently.
        Assert.True(warnings.Count == 3, string.Join(Environment.NewLine, warnings));
        Assert.Contains(warnings, warning => warning.Contains("hibernia-essence-epic-15-seek-the-moonstone-i", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(warnings, warning => warning.Contains("albion-shadows-epic-50-lord-of-deceit-iv", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void MoonstoneNestedQuestGraphKeepsChildJournalAndParentWaitContracts()
    {
        DirectoryInfo root = FindRepositoryRoot();
        string questDirectory = Path.Combine(root.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "hibernia");
        XElement moonstoneI = XDocument.Load(Path.Combine(questDirectory, "hibernia-essence-epic-15-seek-the-moonstone-i.quest.xml")).Root!;
        XElement merlesInformant = XDocument.Load(Path.Combine(questDirectory, "hibernia-essence-epic-15-merles-informant.quest.xml")).Root!;
        XElement moonstoneII = XDocument.Load(Path.Combine(questDirectory, "hibernia-essence-epic-20-seek-the-moonstone-ii.quest.xml")).Root!;
        XElement criostoinsPromise = XDocument.Load(Path.Combine(questDirectory, "hibernia-essence-epic-20-criostoins-promise.quest.xml")).Root!;

        Assert.Empty(moonstoneI.Descendants("start-quest"));
        Assert.Equal("391f642e-4790-47e6-91be-6b7f5a01fda4", (string?)moonstoneII.Attribute("startNpcId"));
        Assert.Equal("hibernia-essence-epic-15-seek-the-moonstone-i", (string?)moonstoneII.Element("eligibility")?.Elements("quest-completed").Single().Attribute("questId"));
        Assert.Equal(
            new[] { "hibernia-essence-epic-15-merles-informant" },
            moonstoneII.Element("on-accept")?.Elements("start-quest").Select(element => (string?)element.Attribute("questId")));
        Assert.Contains(
            moonstoneII.Descendants("start-quest"),
            element => (string?)element.Attribute("questId") == "hibernia-essence-epic-20-criostoins-promise");
        Assert.Contains(moonstoneII.Descendants("quest-completed"), element => (string?)element.Attribute("questId") == "hibernia-essence-epic-15-merles-informant");
        Assert.Contains(moonstoneII.Descendants("quest-completed"), element => (string?)element.Attribute("questId") == "hibernia-essence-epic-20-criostoins-promise");
        Assert.Empty(merlesInformant.Descendants("start-quest"));
        Assert.DoesNotContain(criostoinsPromise.Descendants("rewards").Elements("item"), item => (string?)item.Attribute("itemId") == "hibernia_essence_epic_20_collar");
    }

    [Fact]
    public void MacnolEncounterIsPassiveUntilTheQuestScopedBetrayal()
    {
        DirectoryInfo root = FindRepositoryRoot();
        string encounterPath = Path.Combine(root.FullName, "GameServer", "blackthorn", "director", "npc", "epic", "encounters", "epic-hibernia-essence-macnol-betrayer.npc.xml");
        string questPath = Path.Combine(root.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "hibernia", "hibernia-essence-epic-15-seek-the-moonstone-i.quest.xml");
        XElement encounter = XDocument.Load(encounterPath).Root!;
        XElement quest = XDocument.Load(questPath).Root!;

        Assert.NotNull(encounter.Element("behaviors")?.Element("passive"));
        Assert.Empty(encounter.Element("on-spawn")?.Descendants("start-attack") ?? Enumerable.Empty<XElement>());
        Assert.Contains(quest.Descendants("npc").Where(npc => (string?)npc.Attribute("npcId") == "18f4d5e4-e799-460d-99b4-a8219187177f"), npc =>
            npc.Descendants("on-receive-item").Descendants("start-attack").Any());
    }

    private static DirectoryInfo FindRepositoryRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !Directory.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic")))
            directory = directory.Parent;
        return directory ?? throw new DirectoryNotFoundException("Could not find the epic quest directory.");
    }
}
