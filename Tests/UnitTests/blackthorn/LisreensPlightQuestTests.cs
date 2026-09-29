using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Blackthorn.GS.QuestDirector;

namespace Blackthorn.UnitTests;

public sealed class LisreensPlightQuestTests
{
    private const string QuestId = "albion-defenders-epic-15-lisreens-plight";
    private const string Nimue = "99992215";
    private const string ContinuationNimue = "99dc6eb7-3b3d-4177-b518-aa156d93dc29";
    private const string Archibald = "90d43f9e-a9b0-43bb-92a4-bd0ec354f46a";
    private const string SlaverLands = "589cd8c1-7500-464f-acda-9ea8d4911c91";
    private const string Heart = "albion_defenders_epic_15_fellwood_heart";
    private const string Lisreen = "albion_defenders_epic_15_lisreen";
    private const string Circlet = "albion_defenders_epic_15_circlet_of_the_lake";

    private static string QuestPath
    {
        get
        {
            DirectoryInfo? directory = new(AppContext.BaseDirectory);
            while (directory != null)
            {
                string candidate = Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "subquests", "albion-defenders-epic-15-lisreens-plight.quest.xml");
                if (File.Exists(candidate)) return candidate;
                directory = directory.Parent;
            }

            throw new FileNotFoundException("Lisreen's Plight quest file was not found.");
        }
    }

    private static QuestDirectorDefinition Load() => QuestDirectorXmlLoader.LoadFile(QuestPath);

    [Fact]
    public void IdentityEligibilityOffersAndParentContinuationMatchTheAuditedRoute()
    {
        QuestDirectorDefinition definition = Load();
        Assert.Equal(QuestId, definition.Id);
        Assert.Equal("Epic - Lisreen's Plight", definition.Name);
        Assert.Equal(8, definition.Version);
        Assert.Equal(15, definition.MinLevel);
        Assert.Equal(50, definition.MaxLevel);
        Assert.Equal(1, definition.RepeatLimit);
        Assert.Equal(Nimue, definition.StartNpcId);
        Assert.Empty(definition.NextQuestId);
        Assert.Empty(definition.OfferNpcs);
        Assert.Contains(definition.Eligibility, condition => condition.Type == "realm" && condition.Value == "Albion");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "class-any" && condition.Value == "2, 10, 3, 5");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "quest-active" && condition.Value == "albion-defenders-epic-15-legend-of-the-lake-i");
        Assert.Contains("cquest=501", definition.Notes, StringComparison.Ordinal);

        string albionDirectory = Directory.GetParent(QuestPath)!.Parent!.FullName;
        QuestDirectorDefinition parent = QuestDirectorXmlLoader.LoadFile(Path.Combine(albionDirectory, "albion-defenders-epic-15-legend-of-the-lake-i.quest.xml"));
        QuestDirectorDefinition next = QuestDirectorXmlLoader.LoadFile(Path.Combine(albionDirectory, "albion-defenders-epic-20-legend-of-the-lake-ii.quest.xml"));
        Assert.Equal(next.Id, parent.NextQuestId);
        Assert.Equal(ContinuationNimue, next.StartNpcId);
        Assert.Equal(20, next.MinLevel);
    }

    [Fact]
    public void ChildStartsDirectlyWithArchibald()
    {
        QuestDirectorRuntimeState runtime = new(Load());

        Assert.Equal("ask-about-lisreen", runtime.CurrentStepId);
        Assert.False(runtime.ApplyObjectiveSignal(new("whisper-npc", "wrong-npc", Phrase: "Lisreen")).Matched);

        QuestDirectorProgressResult completed = runtime.ApplyObjectiveSignal(new("whisper-npc", Archibald, Phrase: "Lisreen"));
        Assert.True(completed.StepCompleted);
        Assert.Equal("take-fellwood-heart", runtime.CurrentStepId);
    }

    [Fact]
    public void ObjectiveRouteUsesVerifiedAreaEntryAndSingleNameMatchedMobObjective()
    {
        QuestDirectorDefinition definition = Load();
        Assert.Equal(
            new[]
            {
                "ask-about-lisreen", "take-fellwood-heart", "search-slaver-lands", "show-heart-to-archibald",
                "return-lisreen"
            },
            definition.Steps.Select(step => step.Id));

        QuestDirectorObjective kill = Assert.Single(definition.Steps.Single(step => step.Id == "take-fellwood-heart").Objectives);
        Assert.Equal("kill", kill.Type);
        Assert.Equal("druid seer", kill.Target);
        Assert.Equal("name", kill.Match);
        Assert.Equal(1, kill.Count);

        QuestDirectorStep search = definition.Steps.Single(step => step.Id == "search-slaver-lands");
        Assert.Equal(2, search.RequiredObjectives);
        Assert.Contains(search.Objectives, objective => objective.Type == "enter-area" && objective.AreaId == SlaverLands);
        Assert.Contains(search.Objectives, objective => objective.Type == "use-command" && objective.Target == "search");
        Assert.Equal("Speak with Archibald Oakheart about Lisreen at Campacorentin Station.",
            definition.Steps.Single(step => step.Id == "ask-about-lisreen").Goal);

        Assert.Single(definition.Steps.Single(step => step.Id == "show-heart-to-archibald").Objectives,
            objective => objective.Type == "deliver-item" && objective.Target == Archibald && objective.ItemId == Heart);
        Assert.Single(definition.Steps.Single(step => step.Id == "return-lisreen").Objectives,
            objective => objective.Type == "deliver-item" && objective.Target == Nimue && objective.ItemId == Lisreen);
    }

    [Fact]
    public void QuestItemsHaveCompleteLifecycleAndRewardUsesPublishedCircletStats()
    {
        QuestDirectorDefinition definition = Load();
        QuestDirectorItemDefinition circlet = Assert.Single(definition.Items, item => item.Id == Circlet);
        QuestDirectorItemStats stats = Assert.IsType<QuestDirectorItemStats>(circlet.Stats);

        Assert.Equal("Ring_of_the_Maddened", circlet.TemplateId);
        Assert.Equal(103, circlet.Model);
        Assert.Equal(15, stats.Level);
        Assert.Equal(100, stats.Quality);
        Assert.Equal(41, stats.ObjectType);
        Assert.Equal(35, stats.ItemType);
        Assert.Equal(5, stats.Bonus);
        Assert.Equal(3, stats.Bonus1);
        Assert.Equal(2, stats.Bonus1Type);
        Assert.Equal(4, stats.Bonus2);
        Assert.Equal(13, stats.Bonus2Type);
        Assert.Equal(4, stats.Bonus3);
        Assert.Equal(17, stats.Bonus3Type);
        Assert.Equal(10, stats.BonusLevel);
        Assert.Equal(15, stats.LevelRequirement);
        Assert.Equal(1, stats.Realm);
        Assert.Equal("2,10,3,5", stats.AllowedClasses);
        Assert.Equal(18.00, stats.Utility);

        Assert.Contains(definition.Steps.Single(step => step.Id == "take-fellwood-heart").OnComplete,
            action => action.Type == "give-item" && action.Value == Heart && action.Amount == 1);
        Assert.Contains(definition.Steps.Single(step => step.Id == "search-slaver-lands").OnComplete,
            action => action.Type == "give-item" && action.Value == Lisreen && action.Amount == 1);
        Assert.Contains(definition.Steps.Single(step => step.Id == "show-heart-to-archibald").OnComplete,
            action => action.Type == "remove-item" && action.Value == Heart && action.Amount == 1);
        Assert.Contains(definition.Steps.Single(step => step.Id == "return-lisreen").OnComplete,
            action => action.Type == "remove-item" && action.Value == Lisreen && action.Amount == 1);
        Assert.Equal(new[] { Heart, Lisreen }, definition.OnAbandon.Where(action => action.Type == "remove-item").Select(action => action.Value));

        Assert.Equal(91920, definition.Rewards.Experience);
        Assert.Equal(300, definition.Rewards.Money);
        Assert.Single(definition.Rewards.Items, item => item.ItemId == Circlet && item.Count == 1 && !item.Choice);
    }

    [Fact]
    public void RuntimeCompletesTheAuditedSharedRouteAndRunsItemActions()
    {
        QuestDirectorDefinition definition = Load();
        QuestDirectorRuntimeState runtime = new(definition, currentStepId: "ask-about-lisreen");

        Assert.True(runtime.ApplyObjectiveSignal(new("whisper-npc", Archibald, Phrase: "Lisreen")).StepCompleted);
        Assert.Equal("take-fellwood-heart", runtime.CurrentStepId);

        QuestDirectorProgressResult killed = runtime.ApplyObjectiveSignal(new("kill", "live-druid-seer", TargetName: "druid seer"));
        Assert.True(killed.StepCompleted);
        Assert.Equal("search-slaver-lands", runtime.CurrentStepId);
        Assert.Contains(killed.Actions, action => action.Type == "give-item" && action.Value == Heart);

        QuestDirectorProgressResult entered = runtime.ApplyObjectiveSignal(new("enter-area", AreaId: SlaverLands));
        Assert.True(entered.Matched);
        Assert.False(entered.StepCompleted);
        QuestDirectorProgressResult searched = runtime.ApplyObjectiveSignal(new("use-command", "search"));
        Assert.True(searched.StepCompleted);
        Assert.Equal("show-heart-to-archibald", runtime.CurrentStepId);
        Assert.Contains(searched.Actions, action => action.Type == "give-item" && action.Value == Lisreen);

        QuestDirectorProgressResult heart = runtime.ApplyObjectiveSignal(new("deliver-item", Archibald, ItemId: Heart));
        Assert.True(heart.StepCompleted);
        Assert.Equal("return-lisreen", runtime.CurrentStepId);
        Assert.Contains(heart.Actions, action => action.Type == "remove-item" && action.Value == Heart);

        QuestDirectorProgressResult dagger = runtime.ApplyObjectiveSignal(new("deliver-item", Nimue, ItemId: Lisreen));
        Assert.True(dagger.StepCompleted);
        Assert.False(dagger.QuestCompleted);
        Assert.Equal(QuestDirectorRuntimeStatus.AwaitingRewardChoice, runtime.Status);
        Assert.Contains(dagger.Actions, action => action.Type == "remove-item" && action.Value == Lisreen);
    }

    [Fact]
    public void PlayerFacingTextAndDialogueMeetQuestDirectorContracts()
    {
        XElement root = XDocument.Load(QuestPath).Root!;
        XElement[] spoken = root.Descendants().Where(element => element.Name.LocalName is "say" or "say-to-player" or "dialogue" or "dialog_choice_to_npc").ToArray();

        Assert.NotEmpty(spoken);
        Assert.All(spoken, element => Assert.True(element.Value.Trim().Length >= 400, $"Dialogue was only {element.Value.Trim().Length} characters."));
        Assert.All(root.Descendants("whisper-npc"), element =>
            Assert.True((element.Attribute("prompt")?.Value.Trim().Length ?? 0) >= 400, "Whisper prompt was shorter than 400 characters."));
        Assert.DoesNotContain(QuestDirectorEpicStructureValidator.Validate(root), issue => issue.Severity == QuestDirectorStructureSeverity.Error);

        foreach (XElement text in root.DescendantsAndSelf().Where(element => element.Name.LocalName is "title" or "description" or "goal" or "summary" or "story" or "notes" or "message" or "complete-quest"))
        {
            Assert.DoesNotContain('[', text.Value);
            Assert.DoesNotContain(']', text.Value);
            Assert.DoesNotContain("npcId", text.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("mobId", text.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("QuestDirector", text.Value, StringComparison.OrdinalIgnoreCase);
        }

        Assert.Contains("[Lisreen]", root.Descendants("say-to-player").Single(element => element.Value.Contains("Ask him about [Lisreen]", StringComparison.Ordinal)).Value, StringComparison.Ordinal);
        Assert.Contains(root.Descendants("whisper-npc"), element =>
            element.Attribute("prompt")?.Value.Contains("[Lisreen]", StringComparison.Ordinal) == true);
    }
}
