using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Blackthorn.GS.QuestDirector;

namespace Blackthorn.UnitTests;

public sealed class LegionePersoQuestTests
{
    [Fact]
    public void DefinitionMatchesArchiveIdentityAndFixedGiverContract()
    {
        QuestDirectorDefinition definition = Load();

        Assert.Equal("albion-academy-epic-30-legione-perso", definition.Id);
        Assert.Equal("Epic - Legione Perso", definition.Name);
        Assert.Equal(30, definition.MinLevel);
        Assert.Equal(50, definition.MaxLevel);
        Assert.Equal(1, definition.RepeatLimit);
        Assert.Equal("4e4bf2e9-896a-49c8-a530-1f16e8604908", definition.StartNpcId);
        Assert.Equal("albion-academy-epic-40-arc-of-ages", definition.NextQuestId);
        Assert.Contains(definition.Eligibility, condition => condition.Type == "realm" && condition.Value == "Albion");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "class-any" && condition.Value == "4, 8, 7");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "quest-completed" && condition.Value == "albion-academy-epic-25-animare-il-morti");
        Assert.Empty(definition.OfferNpcs);
        Assert.Equal(
            new[] { "find-lunaris", "speak-the-spell", "return-to-master-vismer" },
            definition.Steps.Select(step => step.Id));

        QuestDirectorStep confrontation = definition.Steps.Single(step => step.Id == "find-lunaris");
        Assert.Contains(confrontation.Objectives, objective => objective.Type == "whisper-npc" && objective.Target == definition.StartNpcId && objective.Phrase == "final target");
        Assert.Contains(confrontation.Objectives, objective => objective.Type == "whisper-npc" && objective.Target == definition.StartNpcId && objective.Phrase == "put to rest");
        Assert.Contains(definition.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "encounter" && objective.Target == "epic-albion-lunaris-primus-pilus");
        QuestDirectorStep spell = definition.Steps.Single(step => step.Id == "speak-the-spell");
        Assert.Single(spell.NpcBehaviors, behavior => behavior.NpcId == "epic-albion-lunaris-primus-pilus");
    }

    [Fact]
    public void RuntimeUsesTheArchivedSpellHandoffAndConsumesComponentsOnce()
    {
        QuestDirectorDefinition definition = Load();
        QuestDirectorRuntimeState runtime = new(definition);
        string vismer = definition.StartNpcId;

        Assert.Equal("find-lunaris", runtime.CurrentStepId);
        Assert.False(runtime.ApplyObjectiveSignal(new("whisper-npc", vismer, Phrase: "final target")).StepCompleted);
        Assert.True(runtime.ApplyObjectiveSignal(new("whisper-npc", vismer, Phrase: "put to rest")).StepCompleted);
        Assert.Equal("speak-the-spell", runtime.CurrentStepId);
        Assert.True(runtime.ApplyObjectiveSignal(new("encounter", "epic-albion-lunaris-primus-pilus")).StepCompleted);
        Assert.Equal("return-to-master-vismer", runtime.CurrentStepId);
        Assert.True(runtime.ApplyObjectiveSignal(new("interact-npc", vismer)).StepCompleted);
        Assert.Equal(QuestDirectorRuntimeStatus.AwaitingRewardChoice, runtime.Status);

        Assert.Empty(definition.OnAccept);
        Assert.Single(definition.Steps.Single(step => step.Id == "find-lunaris").OnComplete, action => action.Type == "give-item" && action.Value == "quest_lunaris_spell_components");
        Assert.Single(definition.OnAbandon, action => action.Type == "remove-item" && action.Value == "quest_lunaris_spell_components");
        Assert.Single(definition.Steps.Single(step => step.Id == "speak-the-spell").OnComplete, action => action.Type == "remove-item" && action.Value == "quest_lunaris_spell_components");
    }

    [Fact]
    public void RewardDefinitionsPreserveArchiveValuesAndClassMapping()
    {
        QuestDirectorDefinition definition = Load();

        QuestDirectorItemDefinition fireStaff = Assert.Single(definition.Items, item => item.Id == "albion_academy_epic_30_glowing_adamantium_staff_fire_tempest");
        Assert.Equal("Tribunus_Staff_of_the_Damned", fireStaff.TemplateId);
        Assert.Equal("7", fireStaff.Stats!.AllowedClasses);
        Assert.Equal(108, fireStaff.Stats.DpsAf);
        Assert.Equal(40, fireStaff.Stats.SpeedAbs);
        Assert.Equal(15, fireStaff.Stats.Bonus);
        Assert.Equal(28, fireStaff.Stats.Bonus1);
        Assert.Equal(5, fireStaff.Stats.Bonus1Type);
        Assert.Equal(26, fireStaff.Stats.Bonus2);
        Assert.Equal(127, fireStaff.Stats.Bonus2Type);
        Assert.Equal(30, fireStaff.Stats.Bonus4);
        Assert.Equal(124, fireStaff.Stats.Bonus4Type);
        Assert.Equal(30, fireStaff.Stats.LevelRequirement);

        QuestDirectorItemDefinition compliance = Assert.Single(definition.Items, item => item.Id == "albion_academy_epic_30_staff_of_compliance");
        Assert.Equal("8", compliance.Stats!.AllowedClasses);
        Assert.Equal(20, compliance.Stats.Bonus);
        Assert.Equal(26, compliance.Stats.Bonus2);
        Assert.Equal(130, compliance.Stats.Bonus2Type);
        Assert.Equal(26, compliance.Stats.Bonus3);
        Assert.Equal(129, compliance.Stats.Bonus3Type);
        Assert.Equal(30, compliance.Stats.Bonus4);
        Assert.Equal(132, compliance.Stats.Bonus4Type);
        Assert.Equal(20, compliance.Stats.BonusLevel);

        QuestDirectorItemDefinition shield = Assert.Single(definition.Items, item => item.Id == "albion_academy_epic_30_shield_of_swirling_notes");
        Assert.Equal("4", shield.Stats!.AllowedClasses);
        Assert.Equal(6, shield.Stats.Bonus1);
        Assert.Equal(2, shield.Stats.Bonus1Type);
        Assert.Equal(6, shield.Stats.Bonus2);
        Assert.Equal(4, shield.Stats.Bonus2Type);
        Assert.Equal(6, shield.Stats.Bonus3);
        Assert.Equal(8, shield.Stats.Bonus3Type);
        Assert.Equal(8, shield.Stats.Bonus4);
        Assert.Equal(17, shield.Stats.Bonus4Type);
        Assert.Equal(28.00, shield.Stats.Utility);
    }

    [Fact]
    public void DialogueIsSubstantiveAndPlayerFacingTextContainsNoTechnicalMarkup()
    {
        string path = QuestPath();
        XElement xml = XDocument.Load(path).Root!;

        Assert.All(xml.Descendants().Where(element => element.Name.LocalName is "say" or "say-to-player"), element =>
            Assert.True(element.Value.Length >= 400, $"Dialogue was {element.Value.Length} characters."));
        Assert.All(xml.Descendants("whisper-npc").Attributes("prompt"), prompt =>
            Assert.True(prompt.Value.Length >= 400, $"Whisper prompt was {prompt.Value.Length} characters."));

        foreach (XElement text in xml.DescendantsAndSelf().Where(element => element.Name.LocalName is "title" or "description" or "goal" or "summary" or "story" or "notes" or "message" or "complete-quest"))
        {
            Assert.DoesNotContain('[', text.Value);
            Assert.DoesNotContain(']', text.Value);
            Assert.DoesNotContain("npcId", text.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("whisper", text.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("database", text.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("XML", text.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("loc ", text.Value, StringComparison.OrdinalIgnoreCase);
        }

        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(path);
        QuestDirectorStep spell = definition.Steps.Single(step => step.Id == "speak-the-spell");
        Assert.Equal("encounter", spell.Objectives.Single().Type);
        Assert.DoesNotContain(QuestDirectorEpicStructureValidator.Validate(xml), issue => issue.Severity == QuestDirectorStructureSeverity.Error);
    }

    [Fact]
    public void NextQuestKeepsTheVerifiedVismerHandoff()
    {
        QuestDirectorDefinition next = QuestDirectorXmlLoader.LoadFile(NextQuestPath());

        Assert.Equal("albion-academy-epic-40-arc-of-ages", next.Id);
        Assert.Equal(40, next.MinLevel);
        Assert.Equal("4e4bf2e9-896a-49c8-a530-1f16e8604908", next.StartNpcId);
        Assert.Contains(next.Eligibility, condition => condition.Type == "quest-completed" && condition.Value == "albion-academy-epic-30-legione-perso");
    }

    private static QuestDirectorDefinition Load() => QuestDirectorXmlLoader.LoadFile(QuestPath());

    private static string QuestPath() => FindRepositoryFile("albion-academy-epic-30-legione-perso.quest.xml");

    private static string NextQuestPath() => FindRepositoryFile("albion-academy-epic-40-arc-of-ages.quest.xml");

    private static string FindRepositoryFile(string fileName)
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", fileName)))
            directory = directory.Parent;

        return Path.Combine(directory?.FullName ?? throw new DirectoryNotFoundException("Could not find repository root."), "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", fileName);
    }
}
