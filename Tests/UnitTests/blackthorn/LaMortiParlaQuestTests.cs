using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Blackthorn.GS.QuestDirector;

namespace Blackthorn.UnitTests;

public sealed class LaMortiParlaQuestTests
{
    [Fact]
    public void DefinitionMatchesArchiveIdentityAndProgressionContract()
    {
        QuestDirectorDefinition definition = Load();

        Assert.Equal("albion-academy-epic-20-la-morti-parla", definition.Id);
        Assert.Equal("Epic - La Morti Parla", definition.Name);
        Assert.Equal(20, definition.MinLevel);
        Assert.Equal(50, definition.MaxLevel);
        Assert.Equal(1, definition.RepeatLimit);
        Assert.Equal("4e4bf2e9-896a-49c8-a530-1f16e8604908", definition.StartNpcId);
        Assert.Equal("albion-academy-epic-25-animare-il-morti", definition.NextQuestId);
        Assert.Contains(definition.Eligibility, condition => condition.Type == "realm" && condition.Value == "Albion");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "class-any" && condition.Value == "4, 8, 7");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "quest-completed" && condition.Value == "albion-academy-epic-15-scura-tragedia");
        Assert.Equal(2583696, definition.Rewards.Experience);
        Assert.Equal(6000, definition.Rewards.Money);
        Assert.Equal(0, definition.Rewards.RealmPoints);
        Assert.Equal(0, definition.Rewards.BountyPoints);
    }

    [Fact]
    public void DefinitionKeepsTheArchiveOrderAndVerifiedNpcAnchors()
    {
        QuestDirectorDefinition definition = Load();

        Assert.Equal(
            new[] { "recover-roman-skeleton-dust", "give-dust-to-vismer", "recover-druids-eye", "give-eye-to-vismer", "consult-master-ferowl", "return-to-vismer" },
            definition.Steps.Select(step => step.Id));

        Assert.Equal(
            new[]
            {
                "4e4bf2e9-896a-49c8-a530-1f16e8604908",
                "4e4bf2e9-896a-49c8-a530-1f16e8604908",
                "epic-albion-master-ferowl",
                "4e4bf2e9-896a-49c8-a530-1f16e8604908"
            },
            definition.Steps.SelectMany(step => step.Objectives).Where(objective => objective.Type is "interact-npc" or "deliver-item").Select(objective => objective.Target));
    }

    [Fact]
    public void MobObjectivesUseNamesAndTheEyeRouteRequiresOnlyOneAlternative()
    {
        QuestDirectorDefinition definition = Load();
        QuestDirectorStep dust = definition.Steps.Single(step => step.Id == "recover-roman-skeleton-dust");
        QuestDirectorStep eye = definition.Steps.Single(step => step.Id == "recover-druids-eye");

        QuestDirectorObjective legionnaire = Assert.Single(dust.Objectives);
        Assert.Equal("kill", legionnaire.Type);
        Assert.Equal("skeletal legionnaire", legionnaire.Target);
        Assert.Equal("name", legionnaire.Match);
        Assert.Equal(1, dust.RequiredObjectives);

        Assert.Equal(2, eye.Objectives.Count);
        Assert.Equal(1, eye.RequiredObjectives);
        Assert.All(eye.Objectives, objective =>
        {
            Assert.Equal("kill", objective.Type);
            Assert.Equal("name", objective.Match);
        });
        Assert.Contains(eye.Objectives, objective => objective.Target == "filidh");
        Assert.Contains(eye.Objectives, objective => objective.Target == "devout filidh");
        Assert.Contains("Defeat", eye.Goal, StringComparison.Ordinal);
    }

    [Fact]
    public void RuntimeAcceptsTheDevoutFilidhAlternativeAndConsumesTheQuestItemsByDelivery()
    {
        QuestDirectorDefinition definition = Load();
        QuestDirectorRuntimeState runtime = new(definition);
        string vismer = definition.StartNpcId;

        Assert.Equal("recover-roman-skeleton-dust", runtime.CurrentStepId);
        Assert.True(runtime.ApplyObjectiveSignal(new("kill", "skeletal-1", TargetName: "skeletal legionnaire")).StepCompleted);
        Assert.Equal("give-dust-to-vismer", runtime.CurrentStepId);
        Assert.True(runtime.ApplyObjectiveSignal(new("deliver-item", vismer, ItemId: "quest_roman_skeleton_dust")).StepCompleted);
        Assert.Equal("recover-druids-eye", runtime.CurrentStepId);
        Assert.True(runtime.ApplyObjectiveSignal(new("kill", "filidh-1", TargetName: "devout filidh")).StepCompleted);
        Assert.Equal("give-eye-to-vismer", runtime.CurrentStepId);
        Assert.True(runtime.ApplyObjectiveSignal(new("deliver-item", vismer, ItemId: "quest_druids_eye")).StepCompleted);
        Assert.Equal("consult-master-ferowl", runtime.CurrentStepId);
        Assert.True(runtime.ApplyObjectiveSignal(new("interact-npc", "epic-albion-master-ferowl")).StepCompleted);
        Assert.Equal("return-to-vismer", runtime.CurrentStepId);
        QuestDirectorProgressResult finish = runtime.ApplyObjectiveSignal(new("interact-npc", vismer));
        Assert.True(finish.StepCompleted);
        Assert.Equal(QuestDirectorRuntimeStatus.AwaitingRewardChoice, runtime.Status);

        Assert.Equal(2, definition.OnAbandon.Count(action => action.Type == "remove-item"));
        Assert.DoesNotContain(definition.Steps.SelectMany(step => step.OnComplete), action => action.Type == "remove-item");
    }

    [Fact]
    public void RewardsAndPlayerFacingTextAreClassSafeAndNonTechnical()
    {
        string path = QuestPath();
        XElement xml = XDocument.Load(path).Root!;
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(path);

        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "albion_academy_epic_20_leggings_of_comfort" && reward.ClassName == "4");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "albion_academy_epic_20_invokers_robes" && reward.ClassName == "7");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "albion_academy_epic_20_robes_of_scintillation" && reward.ClassName == "8");

        Assert.All(xml.Descendants().Where(element => element.Name.LocalName is "say" or "say-to-player"), element =>
            Assert.True(element.Value.Length >= 400, $"Dialogue was {element.Value.Length} characters."));
        foreach (XElement text in xml.DescendantsAndSelf().Where(element => element.Name.LocalName is "title" or "description" or "goal" or "summary" or "story" or "message" or "complete-quest"))
        {
            Assert.DoesNotContain('[', text.Value);
            Assert.DoesNotContain(']', text.Value);
            Assert.DoesNotContain("npcId", text.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("whisper", text.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("database", text.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("XML", text.Value, StringComparison.OrdinalIgnoreCase);
        }

        Assert.DoesNotContain(
            QuestDirectorEpicStructureValidator.Validate(xml),
            issue => issue.Severity == QuestDirectorStructureSeverity.Error);
    }

    private static QuestDirectorDefinition Load() => QuestDirectorXmlLoader.LoadFile(QuestPath());

    private static string QuestPath()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-academy-epic-20-la-morti-parla.quest.xml")))
            directory = directory.Parent;
        return Path.Combine(directory?.FullName ?? throw new DirectoryNotFoundException("Could not find repository root."), "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-academy-epic-20-la-morti-parla.quest.xml");
    }
}
