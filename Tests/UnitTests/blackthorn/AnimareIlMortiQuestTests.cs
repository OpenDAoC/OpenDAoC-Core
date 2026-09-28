using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Blackthorn.GS.QuestDirector;

namespace Blackthorn.UnitTests;

public sealed class AnimareIlMortiQuestTests
{
    [Fact]
    public void DefinitionMatchesArchiveIdentityAndProgressionContract()
    {
        QuestDirectorDefinition definition = Load();

        Assert.Equal("albion-academy-epic-25-animare-il-morti", definition.Id);
        Assert.Equal("Epic - Animare Il Morti", definition.Name);
        Assert.Equal(25, definition.MinLevel);
        Assert.Equal(50, definition.MaxLevel);
        Assert.Equal(1, definition.RepeatLimit);
        Assert.Equal("4e4bf2e9-896a-49c8-a530-1f16e8604908", definition.StartNpcId);
        Assert.Equal("albion-academy-epic-30-legione-perso", definition.NextQuestId);
        Assert.Contains(definition.Eligibility, condition => condition.Type == "realm" && condition.Value == "Albion");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "class-any" && condition.Value == "4, 8, 7");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "quest-completed" && condition.Value == "albion-academy-epic-20-la-morti-parla");
        Assert.Equal(10597216, definition.Rewards.Experience);
        Assert.Equal(10000, definition.Rewards.Money);
        Assert.Equal(0, definition.Rewards.RealmPoints);
        Assert.Equal(0, definition.Rewards.BountyPoints);
    }

    [Fact]
    public void DefinitionStartsWithVismerBriefingAndKeepsVerifiedNpcAnchors()
    {
        QuestDirectorDefinition definition = Load();

        Assert.Equal(
            new[] { "consult-master-vismer", "slay-centurion-favius", "speak-the-five-words", "return-to-master-vismer" },
            definition.Steps.Select(step => step.Id));

        Assert.Equal(
            new[] { "4e4bf2e9-896a-49c8-a530-1f16e8604908", "4e4bf2e9-896a-49c8-a530-1f16e8604908" },
            definition.Steps.SelectMany(step => step.Objectives).Where(objective => objective.Type == "interact-npc").Select(objective => objective.Target));

        QuestDirectorStep briefing = definition.Steps[0];
        Assert.Equal("interact-npc", Assert.Single(briefing.Objectives).Type);
        Assert.Equal("4e4bf2e9-896a-49c8-a530-1f16e8604908", Assert.Single(briefing.NpcBehaviors).NpcId);
    }

    [Fact]
    public void FaviusIsTheRestoredCornwallNpcDirectorEncounterNotTheModernSalisburyPlainsMob()
    {
        QuestDirectorDefinition definition = Load();
        QuestDirectorStep favius = definition.Steps.Single(step => step.Id == "slay-centurion-favius");

        QuestDirectorObjective objective = Assert.Single(favius.Objectives);
        Assert.Equal("kill", objective.Type);
        Assert.Equal("epic-albion-centurion-favius", objective.Target);
        Assert.Equal("id", objective.Match);
        Assert.Contains("Defeat", favius.Goal, StringComparison.Ordinal);
        Assert.Contains("Cornwall", favius.Goal, StringComparison.Ordinal);
    }

    [Fact]
    public void WhisperContractUsesTheArchivedFiveWordsAndMatchesItsBracketedPrompt()
    {
        QuestDirectorDefinition definition = Load();
        QuestDirectorStep step = definition.Steps.Single(step => step.Id == "speak-the-five-words");

        QuestDirectorObjective whisper = Assert.Single(step.Objectives);
        Assert.Equal("whisper-npc", whisper.Type);
        Assert.Equal("epic-albion-spirit-unspoken", whisper.Target);
        Assert.Equal("abeo decido animus exspecto terra", whisper.Phrase);
        Assert.Contains("[abeo decido animus exspecto terra]", whisper.Prompt, StringComparison.Ordinal);

        QuestDirectorNpcBehavior behavior = Assert.Single(step.NpcBehaviors);
        Assert.Equal("epic-albion-spirit-unspoken", behavior.NpcId);
    }

    [Fact]
    public void RuntimeProgressesFromFaviusThroughTheFiveWordsToCompletionAndConsumesComponentsOnlyOnWhisper()
    {
        QuestDirectorDefinition definition = Load();
        QuestDirectorRuntimeState runtime = new(definition);
        string vismer = definition.StartNpcId;

        Assert.Equal("consult-master-vismer", runtime.CurrentStepId);
        Assert.True(runtime.ApplyObjectiveSignal(new("interact-npc", vismer)).StepCompleted);
        Assert.Equal("slay-centurion-favius", runtime.CurrentStepId);
        Assert.True(runtime.ApplyObjectiveSignal(new("kill", "epic-albion-centurion-favius")).StepCompleted);
        Assert.Equal("speak-the-five-words", runtime.CurrentStepId);
        Assert.True(runtime.ApplyObjectiveSignal(new("whisper-npc", "epic-albion-spirit-unspoken", Phrase: "abeo decido animus exspecto terra")).StepCompleted);
        Assert.Equal("return-to-master-vismer", runtime.CurrentStepId);
        QuestDirectorProgressResult finish = runtime.ApplyObjectiveSignal(new("interact-npc", vismer));
        Assert.True(finish.StepCompleted);
        Assert.Equal(QuestDirectorRuntimeStatus.AwaitingRewardChoice, runtime.Status);

        Assert.Single(definition.OnAbandon, action => action.Type == "remove-item" && action.Value == "quest_summoning_spell_components");
        Assert.Single(definition.Steps.SelectMany(step => step.OnComplete), action => action.Type == "remove-item" && action.Value == "quest_summoning_spell_components");
    }

    [Fact]
    public void RewardsAreClassMappedAndPlayerFacingTextIsNonTechnicalWithSubstantiveDialogue()
    {
        string path = QuestPath();
        XElement xml = XDocument.Load(path).Root!;
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(path);

        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "albion_academy_epic_25_thought_threaded_cloak" && reward.ClassName == "8");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "albion_academy_epic_25_fire_threaded_cloak" && reward.ClassName == "7");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "albion_academy_epic_25_chain_shirt_of_comfort" && reward.ClassName == "4");

        Assert.All(xml.Descendants().Where(element => element.Name.LocalName is "say" or "say-to-player"), element =>
            Assert.True(element.Value.Length >= 400, $"Dialogue was {element.Value.Length} characters."));
        Assert.All(xml.Descendants("whisper-npc").Attributes("prompt"), prompt =>
            Assert.True(prompt.Value.Length >= 400, $"Whisper prompt was {prompt.Value.Length} characters."));

        foreach (XElement text in xml.DescendantsAndSelf().Where(element => element.Name.LocalName is "title" or "description" or "goal" or "summary" or "story" or "message" or "complete-quest"))
        {
            Assert.DoesNotContain('[', text.Value);
            Assert.DoesNotContain(']', text.Value);
            Assert.DoesNotContain("npcId", text.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("whisper", text.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("database", text.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("XML", text.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("loc ", text.Value, StringComparison.OrdinalIgnoreCase);
        }

        Assert.DoesNotContain(
            QuestDirectorEpicStructureValidator.Validate(xml),
            issue => issue.Severity == QuestDirectorStructureSeverity.Error);
    }

    private static QuestDirectorDefinition Load() => QuestDirectorXmlLoader.LoadFile(QuestPath());

    private static string QuestPath()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-academy-epic-25-animare-il-morti.quest.xml")))
            directory = directory.Parent;
        return Path.Combine(directory?.FullName ?? throw new DirectoryNotFoundException("Could not find repository root."), "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-academy-epic-25-animare-il-morti.quest.xml");
    }
}
