using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Blackthorn.GS.QuestDirector;

namespace Blackthorn.UnitTests;

public sealed class HiddenInsurrectionQuestTests
{
    private const string QuestId = "albion-shadows-epic-40-hidden-insurrection";
    private const string MasterEadig = "3da67908-4a4c-47d9-90b7-d9cd9c76d5ed";
    private const string MasterAlmund = "99992240";
    private const string MagusAgyfen = "15d9eccd-1c32-44a6-9c2e-40ced10783da";
    private const string Tatia = "28981c35-381d-4600-a37f-d3ec378b7855";
    private const string Charone = "8a5ed225-fcfb-4c5b-94d9-29cf46e8a186";
    private const string Rhodri = "45d3ac8c-b693-4acf-af70-e0f36585e1d4";
    private const string Twr = "0acf83c7-1577-419d-9b18-fc03bce1f8b3";
    private const string Savant = "Savant";
    private const string Note = "s40note";
    private const string Chest = "s40chest";
    private const string Dispatch = "s40dispatch";
    private const string Document = "s40document";

    private static string QuestPath
    {
        get
        {
            DirectoryInfo? directory = new(AppContext.BaseDirectory);
            while (directory != null && !File.Exists(Path.Combine(directory.FullName,
                       "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion",
                       "albion-shadows-epic-40-hidden-insurrection.quest.xml")))
                directory = directory.Parent;

            return directory == null
                ? throw new DirectoryNotFoundException("Hidden Insurrection quest file was not found.")
                : Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion",
                    "albion-shadows-epic-40-hidden-insurrection.quest.xml");
        }
    }

    private static XElement Quest => XDocument.Load(QuestPath).Root!;
    private static QuestDirectorDefinition Load() => QuestDirectorXmlLoader.LoadFile(QuestPath);

    [Fact]
    public void IdentityOffersEligibilityAndSharedRouteMatchTheVerifiedArchiveRoute()
    {
        QuestDirectorDefinition definition = Load();

        Assert.Equal(QuestId, definition.Id);
        Assert.Equal("Epic - Hidden Insurrection", definition.Name);
        Assert.Equal(2, definition.Version);
        Assert.Equal(40, definition.MinLevel);
        Assert.Equal(50, definition.MaxLevel);
        Assert.Equal(1, definition.RepeatLimit);
        Assert.Equal(MasterEadig, definition.StartNpcId);
        Assert.Equal("albion-shadows-epic-43-lord-of-deceit-i", definition.NextQuestId);
        Assert.Contains(definition.Eligibility, condition => condition.Type == "realm" && condition.Value == "Albion");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "class-any" && condition.Value == "13, 9, 11, 12, 19");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "quest-completed" &&
            condition.Value == "albion-shadows-epic-30-regal-nobility-ii");

        Assert.Equal(5, definition.OfferNpcs.Count);
        Assert.Contains(definition.OfferNpcs, offer => offer.NpcId == MagusAgyfen && offer.ClassName == "13");
        Assert.Contains(definition.OfferNpcs, offer => offer.NpcId == MasterEadig && offer.ClassName == "9");
        Assert.Contains(definition.OfferNpcs, offer => offer.NpcId == MasterAlmund && offer.ClassName == "11");
        Assert.Contains(definition.OfferNpcs, offer => offer.NpcId == Tatia && offer.ClassName == "12");
        Assert.Contains(definition.OfferNpcs, offer => offer.NpcId == Charone && offer.ClassName == "19");

        Assert.Equal(
            new[]
            {
                "speak-with-cabalist-trainer", "speak-with-infiltrator-trainer", "speak-with-mercenary-trainer",
                "speak-with-necromancer-trainer", "speak-with-reaver-trainer", "01-rhodri", "02-kuebler",
                "03-rhodri", "04-chest", "05-savant", "06-dispatch", "07-rhodri"
            },
            definition.Steps.Select(step => step.Id));

        QuestDirectorStep rhodriDefinition = definition.Steps.Single(step => step.Id == "01-rhodri");
        Assert.Equal(3, rhodriDefinition.Objectives.Count);
        Assert.All(rhodriDefinition.Objectives, objective =>
        {
            Assert.Equal("whisper-npc", objective.Type);
            Assert.Equal(Rhodri, objective.Target);
        });
        Assert.Contains(rhodriDefinition.Objectives, objective => objective.Phrase == "down to business");
        Assert.Contains(rhodriDefinition.Objectives, objective => objective.Phrase == "Arawnites");
        Assert.Contains(rhodriDefinition.Objectives, objective => objective.Phrase == "speak with Lieutenant Kuebler");
        XElement rhodriStep = Quest.Descendants("step").Single(step => (string?)step.Attribute("id") == "01-rhodri");
        Assert.Contains("[down to business]", rhodriStep.Descendants("say-to-player").First().Value, StringComparison.Ordinal);
        Assert.Contains("[Arawnites]", rhodriStep.Descendants("say-to-player").First().Value, StringComparison.Ordinal);
        Assert.Contains("[speak with Lieutenant Kuebler]", rhodriStep.Descendants("say-to-player").First().Value, StringComparison.Ordinal);
        Assert.All(rhodriStep.Descendants("whisper-npc"), whisper =>
            Assert.True(((string?)whisper.Attribute("prompt"))?.Length >= 400));

        QuestDirectorObjective kuebler = Assert.Single(definition.Steps.Single(step => step.Id == "02-kuebler").Objectives);
        Assert.Equal("deliver-item", kuebler.Type);
        Assert.Equal(Note, kuebler.ItemId);
        Assert.Equal("6fe0cc46-82e9-45f8-9182-359730296e97", kuebler.Target);

        QuestDirectorStep twrStep = definition.Steps.Single(step => step.Id == "04-chest");
        Assert.Contains(twrStep.Objectives, objective => objective.Type == "whisper-npc" && objective.Phrase == "goblin");
        Assert.Contains(twrStep.Objectives, objective => objective.Type == "deliver-item" && objective.ItemId == Chest && objective.Target == Twr);

        QuestDirectorObjective savant = Assert.Single(definition.Steps.Single(step => step.Id == "05-savant").Objectives);
        Assert.Equal("kill", savant.Type);
        Assert.Equal(Savant, savant.Target);
        Assert.Equal("name", savant.Match);
    }

    [Theory]
    [InlineData("13", "speak-with-cabalist-trainer", MagusAgyfen)]
    [InlineData("9", "speak-with-infiltrator-trainer", MasterEadig)]
    [InlineData("11", "speak-with-mercenary-trainer", MasterAlmund)]
    [InlineData("12", "speak-with-necromancer-trainer", Tatia)]
    [InlineData("19", "speak-with-reaver-trainer", Charone)]
    public void RuntimeSelectsOnlyTheMatchingClassTrainerBranch(string classId, string expectedStep, string trainerNpcId)
    {
        QuestDirectorRuntimeState runtime = NewRuntime(classId);

        Assert.Equal(expectedStep, runtime.CurrentStepId);
        Assert.False(runtime.ApplyObjectiveSignal(new("interact-npc", "wrong-trainer")).Matched);
        QuestDirectorProgressResult trainer = runtime.ApplyObjectiveSignal(new("interact-npc", trainerNpcId));

        Assert.True(trainer.StepCompleted);
        Assert.Equal("01-rhodri", runtime.CurrentStepId);
    }

    [Fact]
    public void FullRuntimeFlowAcquiresConsumesAndReturnsEveryQuestItem()
    {
        QuestDirectorRuntimeState runtime = NewRuntime("9");

        Assert.True(runtime.ApplyObjectiveSignal(new("interact-npc", MasterEadig)).StepCompleted);
        QuestDirectorProgressResult opening = runtime.ApplyObjectiveSignal(new("whisper-npc", Rhodri, Phrase: "down to business"));
        Assert.True(opening.Matched);
        Assert.False(opening.StepCompleted);
        QuestDirectorProgressResult arawnites = runtime.ApplyObjectiveSignal(new("whisper-npc", Rhodri, Phrase: "Arawnites"));
        Assert.True(arawnites.Matched);
        Assert.False(arawnites.StepCompleted);
        QuestDirectorProgressResult acceptance = runtime.ApplyObjectiveSignal(new("whisper-npc", Rhodri, Phrase: "speak with Lieutenant Kuebler"));
        Assert.True(acceptance.StepCompleted);
        Assert.Contains(acceptance.Actions, action => action.Type == "give-item" && action.Value == Note);
        Assert.Equal("02-kuebler", runtime.CurrentStepId);
        QuestDirectorProgressResult note = runtime.ApplyObjectiveSignal(new("deliver-item", "6fe0cc46-82e9-45f8-9182-359730296e97", ItemId: Note));
        Assert.True(note.StepCompleted);
        Assert.Contains(note.Actions, action => action.Type == "remove-item" && action.Value == Note);
        Assert.Equal("03-rhodri", runtime.CurrentStepId);

        QuestDirectorProgressResult rhodri = runtime.ApplyObjectiveSignal(new("interact-npc", Rhodri));
        Assert.True(rhodri.StepCompleted);
        Assert.Contains(rhodri.Actions, action => action.Type == "give-item" && action.Value == Chest);

        QuestDirectorProgressResult goblin = runtime.ApplyObjectiveSignal(new("whisper-npc", Twr, Phrase: "goblin"));
        Assert.True(goblin.Matched);
        Assert.False(goblin.StepCompleted);
        QuestDirectorProgressResult chest = runtime.ApplyObjectiveSignal(new("deliver-item", Twr, ItemId: Chest));
        Assert.True(chest.StepCompleted);
        Assert.Contains(chest.Actions, action => action.Type == "remove-item" && action.Value == Chest);

        QuestDirectorProgressResult savant = runtime.ApplyObjectiveSignal(new("kill", TargetName: Savant));
        Assert.True(savant.StepCompleted);
        Assert.Contains(savant.Actions, action => action.Type == "give-item" && action.Value == Dispatch);
        Assert.False(runtime.ApplyObjectiveSignal(new("kill", TargetName: "another Savant")).Matched);

        QuestDirectorProgressResult dispatch = runtime.ApplyObjectiveSignal(new("deliver-item", Twr, ItemId: Dispatch));
        Assert.Contains(dispatch.Actions, action => action.Type == "remove-item" && action.Value == Dispatch);
        Assert.Contains(dispatch.Actions, action => action.Type == "give-item" && action.Value == Document);

        QuestDirectorProgressResult completed = runtime.ApplyObjectiveSignal(new("deliver-item", Rhodri, ItemId: Document));
        Assert.Contains(completed.Actions, action => action.Type == "remove-item" && action.Value == Document);
        Assert.Equal(QuestDirectorRuntimeStatus.AwaitingRewardChoice, runtime.Status);
    }

    [Fact]
    public void RewardsAndAbandonmentCleanupPreserveClassMappingAndPublishedStats()
    {
        QuestDirectorDefinition definition = Load();

        Assert.Equal(210715200, definition.Rewards.Experience);
        Assert.Equal(0, definition.Rewards.Money);
        Assert.Equal(0, definition.Rewards.RealmPoints);
        Assert.Equal(0, definition.Rewards.BountyPoints);
        Assert.Equal(21, definition.Rewards.Items.Count);
        Assert.Equal(4, definition.Rewards.Items.Count(item => item.ClassName == "9"));
        Assert.Equal(5, definition.Rewards.Items.Count(item => item.ClassName == "11"));
        Assert.Equal(3, definition.Rewards.Items.Count(item => item.ClassName == "12"));
        Assert.Equal(4, definition.Rewards.Items.Count(item => item.ClassName == "13"));
        Assert.Equal(5, definition.Rewards.Items.Count(item => item.ClassName == "19"));
        Assert.All(definition.Rewards.Items, item => Assert.True(item.Choice));

        foreach (string itemId in new[] { Note, Chest, Dispatch, Document })
            Assert.Contains(definition.OnAbandon, action => action.Type == "remove-item" && action.Value == itemId && action.Amount == 1);

        XElement deathTouch = Quest.Descendants("item").Single(item => (string?)item.Attribute("id") == "s40dt").Element("stats")!;
        Assert.Equal("0", (string?)deathTouch.Attribute("weight"));
        Assert.Equal("45", (string?)deathTouch.Attribute("utility"));
        Assert.Null(deathTouch.Attribute("bonusLevel"));

        foreach (string itemId in new[] { "s40cb", "s40cv", "s40ca" })
        {
            XElement stats = Quest.Descendants("item").Single(item => (string?)item.Attribute("id") == itemId).Element("stats")!;
            Assert.Equal("30", (string?)stats.Attribute("bonus"));
            Assert.Equal("25", (string?)stats.Attribute("utility"));
        }
    }

    [Fact]
    public void PlayerFacingTextIsSubstantialAndFreeOfTechnicalOrInventedObjectLanguage()
    {
        XElement root = Quest;
        Assert.DoesNotContain(QuestDirectorEpicStructureValidator.Validate(root), issue => issue.Severity == QuestDirectorStructureSeverity.Error);

        Assert.All(root.Descendants().Where(element => element.Name.LocalName is "say" or "say-to-player"), element =>
            Assert.True(element.Value.Trim().Length >= 400, $"Dialogue was {element.Value.Trim().Length} characters."));
        Assert.All(root.Descendants("whisper-npc"), element =>
            Assert.True(((string?)element.Attribute("prompt"))?.Length >= 400, "Whisper prompt was too short."));

        foreach (XElement element in root.Descendants().Where(element =>
                     element.Name.LocalName is "summary" or "story" or "title" or "description" or "goal" or "message" or "complete-quest"))
        {
            Assert.DoesNotContain('[', element.Value);
            Assert.DoesNotContain(']', element.Value);
            Assert.DoesNotContain("UUID", element.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("template", element.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Quest Director", element.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("inspect", element.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("search", element.Value, StringComparison.OrdinalIgnoreCase);
        }
    }

    private static QuestDirectorRuntimeState NewRuntime(string classId) =>
        new(Load(), conditionEvaluator: condition =>
            condition.Type.Equals("class", StringComparison.OrdinalIgnoreCase) && condition.Value == classId);
}
