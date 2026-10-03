using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Blackthorn.GS.QuestDirector;

namespace Blackthorn.UnitTests;

public sealed class LordOfDeceitIiQuestTests
{
    private const string QuestFile = "albion-shadows-epic-45-lord-of-deceit-ii.quest.xml";
    private const string QuestId = "albion-shadows-epic-45-lord-of-deceit-ii";
    private const string Agyfen = "15d9eccd-1c32-44a6-9c2e-40ced10783da";
    private const string Eadig = "3da67908-4a4c-47d9-90b7-d9cd9c76d5ed";
    private const string Almund = "99992240";
    private const string Tatia = "28981c35-381d-4600-a37f-d3ec378b7855";
    private const string Charone = "8a5ed225-fcfb-4c5b-94d9-29cf46e8a186";
    private const string Rhodri = "45d3ac8c-b693-4acf-af70-e0f36585e1d4";
    private const string Kuebler = "6fe0cc46-82e9-45f8-9182-359730296e97";
    private const string Belgrik = "3664e958-17b8-4cb1-bc45-8f4ab9192166";
    private const string Documents = "s45docs";
    private const string Book = "s45book";

    [Fact]
    public void PreservesIdentityEligibilityOffersAndNextChapter()
    {
        QuestDirectorDefinition definition = Load();

        Assert.Equal(QuestId, definition.Id);
        Assert.Equal(3, definition.Version);
        Assert.Equal("Epic - Lord of Deceit (Level 45)", definition.Name);
        Assert.Equal(45, definition.MinLevel);
        Assert.Equal(50, definition.MaxLevel);
        Assert.Equal(1, definition.RepeatLimit);
        Assert.Equal(Agyfen, definition.StartNpcId);
        Assert.Equal("albion-shadows-epic-48-lord-of-deceit-iii", definition.NextQuestId);
        Assert.Contains(definition.Eligibility, condition => condition.Type == "realm" && condition.Value == "Albion");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "class-any" && condition.Value == "13, 9, 11, 12, 19");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "quest-completed" && condition.Value == "albion-shadows-epic-43-lord-of-deceit-i");

        Assert.Equal(5, definition.OfferNpcs.Count);
        Assert.Contains(definition.OfferNpcs, offer => offer.NpcId == Agyfen && offer.ClassName == "13");
        Assert.Contains(definition.OfferNpcs, offer => offer.NpcId == Eadig && offer.ClassName == "9");
        Assert.Contains(definition.OfferNpcs, offer => offer.NpcId == Almund && offer.ClassName == "11");
        Assert.Contains(definition.OfferNpcs, offer => offer.NpcId == Tatia && offer.ClassName == "12");
        Assert.Contains(definition.OfferNpcs, offer => offer.NpcId == Charone && offer.ClassName == "19");
    }

    [Theory]
    [InlineData("13", "00-cabalist-trainer", Agyfen, "07c", "Magus Agyfen")]
    [InlineData("9", "00-infiltrator-trainer", Eadig, "07i", "Master Eadig")]
    [InlineData("11", "00-mercenary-trainer", Almund, "07m", "Master Almund")]
    [InlineData("12", "00-necromancer-trainer", Tatia, "07n", "Tatia")]
    [InlineData("19", "00-reaver-trainer", Charone, "07r", "Charone")]
    public void RoutesEachCamelotClassThroughItsOwnTrainerAndFinalRewardStep(
        string classId, string firstStepId, string trainerId, string finalStepId, string trainerName)
    {
        QuestDirectorDefinition definition = Load();
        QuestDirectorRuntimeState runtime = NewRuntime(classId);

        Assert.Equal(firstStepId, runtime.CurrentStepId);
        Assert.Contains(trainerName, definition.Steps.Single(step => step.Id == firstStepId).Goal);
        Assert.False(runtime.ApplyObjectiveSignal(new("interact-npc", WrongTrainer(trainerId))).Matched);
        Assert.Equal("01-rhodri", runtime.ApplyObjectiveSignal(new("interact-npc", trainerId)).CurrentStepId);

        CompleteSharedInvestigation(runtime);

        Assert.Equal(finalStepId, runtime.CurrentStepId);
        Assert.False(runtime.ApplyObjectiveSignal(new("interact-npc", WrongTrainer(trainerId))).Matched);
        QuestDirectorProgressResult completion = runtime.ApplyObjectiveSignal(new("interact-npc", trainerId));
        Assert.False(completion.QuestCompleted);
        Assert.Equal(QuestDirectorRuntimeStatus.AwaitingRewardChoice, runtime.Status);
        Assert.Contains(completion.Actions, action => action.Type == "complete-quest");
    }

    [Fact]
    public void UsesOneNameMatchedCourierAndUniqueBelgrikObjectiveInOrder()
    {
        QuestDirectorDefinition definition = Load();
        IReadOnlyList<QuestDirectorObjective> objectives = definition.Steps.SelectMany(step => step.Objectives).ToArray();
        QuestDirectorObjective courier = Assert.Single(objectives, objective => objective.Type == "kill" && objective.Target == "isolationist courier");

        Assert.Equal("name", courier.Match);
        Assert.Equal(1, courier.Count);
        Assert.DoesNotContain(objectives, objective => objective.Type == "kill" && objective.Target == "epic-albion-isolationist-courier");

        QuestDirectorObjective belgrik = Assert.Single(objectives, objective => objective.Type == "kill" && objective.Target == Belgrik);
        Assert.Equal("id", belgrik.Match);
        Assert.Equal(new[] { "01-rhodri", "02-courier", "03-docs", "04-kuebler", "05-belgrik", "06-book" },
            definition.Steps.Where(step => step.Id is "01-rhodri" or "02-courier" or "03-docs" or "04-kuebler" or "05-belgrik" or "06-book").Select(step => step.Id));
    }

    [Fact]
    public void PreservesItemLifecycleAndClassRewardStats()
    {
        QuestDirectorDefinition definition = Load();

        Assert.Contains(definition.Items, item => item.Id == Documents && item.Name == "Isolationist Documents");
        Assert.Contains(definition.Items, item => item.Id == Book && item.Name == "Book of Lore");
        Assert.Single(definition.OnAbandon, action => action.Type == "remove-item" && action.Value == Documents && action.Amount == 1);
        Assert.Single(definition.OnAbandon, action => action.Type == "remove-item" && action.Value == Book && action.Amount == 1);
        Assert.Single(definition.Steps.Single(step => step.Id == "02-courier").OnComplete,
            action => action.Type == "give-item" && action.Value == Documents && action.Amount == 1);
        Assert.Single(definition.Steps.Single(step => step.Id == "03-docs").OnComplete,
            action => action.Type == "remove-item" && action.Value == Documents && action.Amount == 1);
        Assert.Single(definition.Steps.Single(step => step.Id == "05-belgrik").OnComplete,
            action => action.Type == "give-item" && action.Value == Book && action.Amount == 1);
        Assert.Single(definition.Steps.Single(step => step.Id == "06-book").OnComplete,
            action => action.Type == "remove-item" && action.Value == Book && action.Amount == 1);

        Assert.Equal(4706009088, definition.Rewards.Experience);
        Assert.Equal(0, definition.Rewards.Money);
        Assert.Equal(0, definition.Rewards.RealmPoints);
        Assert.Equal(0, definition.Rewards.BountyPoints);
        Assert.Equal(new[] { "9", "11", "13", "12", "19" }, definition.Rewards.Items.Select(item => item.ClassName));

        QuestDirectorItemDefinition[] rewardItems = definition.Rewards.Items
            .Select(reward => definition.Items.Single(item => item.Id == reward.ItemId))
            .ToArray();
        Assert.All(rewardItems, item =>
        {
            Assert.NotNull(item.Stats);
            Assert.Equal(47, item.Stats!.Level);
            Assert.Equal(100, item.Stats.Quality);
            Assert.Equal(45, item.Stats.LevelRequirement);
            Assert.Equal(1, item.Stats.Realm);
        });
        Assert.Equal(51d, definition.Items.Single(item => item.Id == "s45i").Stats!.Utility);
        Assert.Equal(45.3d, definition.Items.Single(item => item.Id == "s45m").Stats!.Utility);
        Assert.Equal(34d, definition.Items.Single(item => item.Id == "s45n").Stats!.Utility);
        Assert.Equal(48.33d, definition.Items.Single(item => item.Id == "s45r").Stats!.Utility);
        Assert.Equal(21.3d, definition.Items.Single(item => item.Id == "s45c").Stats!.Utility);

    }

    [Fact]
    public void SupportedFinalTrainerStepsSpeakBeforeAwardingTheirArchiveReward()
    {
        XDocument xml = XDocument.Load(PathForQuest());
        Dictionary<string, (string NpcId, string RewardName)> expected = new()
        {
            ["07i"] = (Eadig, "Ignuixs' Portable Shadow"),
            ["07m"] = (Almund, "Cloak of the Shadowy Embers"),
            ["07c"] = (Agyfen, "Warm Construct Cloak"),
            ["07n"] = (Tatia, "Cloak of Forgotten Curses"),
            ["07r"] = (Charone, "Cloak of Murky Secrets")
        };

        foreach (KeyValuePair<string, (string NpcId, string RewardName)> expectedBranch in expected)
        {
            XElement step = xml.Root!.Element("steps")!.Elements("step").Single(element => element.Attribute("id")!.Value == expectedBranch.Key);
            XElement trainer = Assert.Single(step.Descendants("npc"), element => element.Attribute("npcId")?.Value == expectedBranch.Value.NpcId);
            string dialogue = Assert.Single(trainer.Descendants("say-to-player")).Value.Trim();

            Assert.True(dialogue.Length >= 400, $"{expectedBranch.Key} dialogue was only {dialogue.Length} characters.");
            Assert.Contains(expectedBranch.Value.RewardName, dialogue, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void PlayerFacingTextUsesVerifiedLocationsAndSubstantialDialogue()
    {
        XDocument xml = XDocument.Load(PathForQuest());
        Assert.DoesNotContain(QuestDirectorEpicStructureValidator.Validate(xml.Root!), issue => issue.Severity == QuestDirectorStructureSeverity.Error);

        string[] spokenNames = { "say", "say-to-player", "prompt", "response" };
        XElement[] spoken = xml.Descendants().Where(element => spokenNames.Contains(element.Name.LocalName)).ToArray();
        Assert.Equal(12, spoken.Length);
        Assert.All(spoken, element => Assert.True(element.Value.Trim().Length >= 400,
            $"Dialogue at line {((System.Xml.IXmlLineInfo)element).LineNumber} was only {element.Value.Trim().Length} characters."));

        foreach (XElement text in xml.Root!.DescendantsAndSelf().Where(element => element.Name.LocalName is
                     "title" or "description" or "goal" or "summary" or "story" or "message" or "complete-quest"))
        {
            Assert.DoesNotContain('[', text.Value);
            Assert.DoesNotContain(']', text.Value);
            Assert.DoesNotMatch(new Regex(@"\b(uuid|database|xml|quest director|whisper|coordinate|region id|template id|mob id|npc id)\b", RegexOptions.IgnoreCase), text.Value);
        }

        Assert.Contains("Snowdonia Fortress", xml.Root!.Value, StringComparison.Ordinal);
        Assert.Contains("Castle Sauvage", xml.Root!.Value, StringComparison.Ordinal);
        Assert.Contains("Pennine Mountains", xml.Root!.Value, StringComparison.Ordinal);
        Assert.DoesNotContain("Formo Grove", xml.Root!.Value, StringComparison.Ordinal);
        Assert.DoesNotContain("Guardtower", xml.Root!.Value, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Lower Prolix River", xml.Root!.Value, StringComparison.Ordinal);
        Assert.Empty(xml.Descendants("whisper-npc"));
        Assert.Empty(xml.Descendants("dialog_choice_to_npc"));
    }

    private static void CompleteSharedInvestigation(QuestDirectorRuntimeState runtime)
    {
        Assert.Equal("02-courier", runtime.ApplyObjectiveSignal(new("interact-npc", Rhodri)).CurrentStepId);
        Assert.False(runtime.ApplyObjectiveSignal(new("kill", TargetName: "isolationist armsman")).Matched);
        QuestDirectorProgressResult courier = runtime.ApplyObjectiveSignal(new("kill", TargetName: "isolationist courier"));
        Assert.True(courier.StepCompleted);
        Assert.Contains(courier.Actions, action => action.Type == "give-item" && action.Value == Documents && action.Amount == 1);

        QuestDirectorProgressResult documents = runtime.ApplyObjectiveSignal(new("deliver-item", Rhodri, ItemId: Documents));
        Assert.Equal("04-kuebler", documents.CurrentStepId);
        Assert.Contains(documents.Actions, action => action.Type == "remove-item" && action.Value == Documents && action.Amount == 1);
        Assert.Equal("05-belgrik", runtime.ApplyObjectiveSignal(new("interact-npc", Kuebler)).CurrentStepId);

        QuestDirectorProgressResult belgrik = runtime.ApplyObjectiveSignal(new("kill", Belgrik));
        Assert.Equal("06-book", belgrik.CurrentStepId);
        Assert.Contains(belgrik.Actions, action => action.Type == "give-item" && action.Value == Book && action.Amount == 1);

        QuestDirectorProgressResult book = runtime.ApplyObjectiveSignal(new("deliver-item", Rhodri, ItemId: Book));
        Assert.Contains(book.Actions, action => action.Type == "remove-item" && action.Value == Book && action.Amount == 1);
    }

    private static QuestDirectorRuntimeState NewRuntime(string classId) => new(Load(), conditionEvaluator: condition =>
        condition.Type.Equals("class", StringComparison.OrdinalIgnoreCase) && condition.Value == classId);

    private static string WrongTrainer(string trainerId) => trainerId == Agyfen ? Eadig : Agyfen;

    private static QuestDirectorDefinition Load() => QuestDirectorXmlLoader.LoadFile(PathForQuest());

    private static string PathForQuest()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", QuestFile)))
            directory = directory.Parent;

        Assert.NotNull(directory);
        return Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", QuestFile);
    }
}
