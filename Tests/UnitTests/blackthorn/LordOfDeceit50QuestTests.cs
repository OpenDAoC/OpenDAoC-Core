using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Blackthorn.GS.QuestDirector;

namespace Blackthorn.UnitTests;

public sealed class LordOfDeceit50QuestTests
{
    private const string MagusAgyfen = "15d9eccd-1c32-44a6-9c2e-40ced10783da";
    private const string MasterEadig = "3da67908-4a4c-47d9-90b7-d9cd9c76d5ed";
    private const string MasterAlmund = "99992240";
    private const string Tatia = "28981c35-381d-4600-a37f-d3ec378b7855";
    private const string Charone = "8a5ed225-fcfb-4c5b-94d9-29cf46e8a186";
    private const string VahreenHumberton = "fcd77d06-acf8-4b23-8183-9dca12b9abd9";
    private const string VahreenCotswold = "3b653576-45d1-412a-b9de-436492740fa6";
    private const string Rhodri = "45d3ac8c-b693-4acf-af70-e0f36585e1d4";
    private const string Elidyn = "1f005bc1-27ae-40b0-bc42-1ec407a4aa34";

    private static string QuestPath
    {
        get
        {
            DirectoryInfo? directory = new(AppContext.BaseDirectory);
            while (directory != null && !File.Exists(Path.Combine(directory.FullName,
                       "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion",
                       "albion-shadows-epic-50-lord-of-deceit-iv.quest.xml")))
                directory = directory.Parent;
            return directory == null
                ? throw new DirectoryNotFoundException("Lord of Deceit level-50 quest file was not found.")
                : Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion",
                    "albion-shadows-epic-50-lord-of-deceit-iv.quest.xml");
        }
    }

    private static QuestDirectorDefinition Load() => QuestDirectorXmlLoader.LoadFile(QuestPath);

    private static QuestDirectorRuntimeState NewRuntime(QuestDirectorDefinition definition, string classId) =>
        new(definition, conditionEvaluator: condition => condition.Type == "class" && condition.Value == classId);

    [Fact]
    public void IdentityEligibilityOffersAndRewardsMatchTheLevel50Archive()
    {
        QuestDirectorDefinition definition = Load();

        Assert.Equal("albion-shadows-epic-50-lord-of-deceit-iv", definition.Id);
        Assert.Equal("Epic - Lord of Deceit (Level 50)", definition.Name);
        Assert.Equal(3, definition.Version);
        Assert.Equal(50, definition.MinLevel);
        Assert.Equal(50, definition.MaxLevel);
        Assert.Equal(1, definition.RepeatLimit);
        Assert.Equal(MagusAgyfen, definition.StartNpcId);
        Assert.Equal(string.Empty, definition.NextQuestId);
        Assert.Contains(definition.Eligibility, condition => condition.Type == "realm" && condition.Value == "Albion");
        Assert.Equal("13, 9, 11, 12, 19, 33", definition.Eligibility.Single(condition => condition.Type == "class-any").Value);
        Assert.Contains(definition.Eligibility, condition => condition.Type == "quest-completed" &&
            condition.Value == "albion-shadows-epic-48-lord-of-deceit-iii");

        Assert.Equal(7, definition.OfferNpcs.Count);
        Assert.Contains(definition.OfferNpcs, offer => offer.NpcId == MagusAgyfen && offer.ClassName == "13");
        Assert.Contains(definition.OfferNpcs, offer => offer.NpcId == MasterEadig && offer.ClassName == "9");
        Assert.Contains(definition.OfferNpcs, offer => offer.NpcId == MasterAlmund && offer.ClassName == "11");
        Assert.Contains(definition.OfferNpcs, offer => offer.NpcId == Tatia && offer.ClassName == "12");
        Assert.Contains(definition.OfferNpcs, offer => offer.NpcId == Charone && offer.ClassName == "19");
        Assert.Contains(definition.OfferNpcs, offer => offer.NpcId == VahreenHumberton && offer.ClassName == "33");
        Assert.Contains(definition.OfferNpcs, offer => offer.NpcId == VahreenCotswold && offer.ClassName == "33");

        Assert.Equal(36, definition.Rewards.Items.Count);
        Assert.Equal(6, definition.Rewards.Items.Count(item => item.ClassName == "9"));
        Assert.Equal(6, definition.Rewards.Items.Count(item => item.ClassName == "11"));
        Assert.Equal(6, definition.Rewards.Items.Count(item => item.ClassName == "12"));
        Assert.Equal(6, definition.Rewards.Items.Count(item => item.ClassName == "13"));
        Assert.Equal(6, definition.Rewards.Items.Count(item => item.ClassName == "19"));
        Assert.Equal(6, definition.Rewards.Items.Count(item => item.ClassName == "33"));
        Assert.Equal(1937768448, definition.Rewards.Experience);
        Assert.Equal(1000000, definition.Rewards.Money);
        Assert.Equal(0, definition.Rewards.RealmPoints);
        Assert.Equal(0, definition.Rewards.BountyPoints);
    }

    [Theory]
    [InlineData("13", "00-cabalist-trainer", MagusAgyfen, "04c")]
    [InlineData("9", "00-infiltrator-trainer", MasterEadig, "04i")]
    [InlineData("11", "00-mercenary-trainer", MasterAlmund, "04m")]
    [InlineData("12", "00-necromancer-trainer", Tatia, "04n")]
    [InlineData("19", "00-reaver-trainer", Charone, "04r")]
    public void EachClassStartsAtItsOwnVerifiedTrainerAndReturnsToIt(string classId, string openingStepId, string trainerId, string finalStepId)
    {
        QuestDirectorDefinition definition = Load();
        QuestDirectorRuntimeState runtime = NewRuntime(definition, classId);

        Assert.Equal(openingStepId, runtime.CurrentStepId);
        Assert.Equal(trainerId, Assert.Single(runtime.CurrentStep.Objectives).Target);
        Assert.False(runtime.ApplyObjectiveSignal(new("interact-npc", "wrong-trainer")).Matched);
        Assert.True(runtime.ApplyObjectiveSignal(new("interact-npc", trainerId)).StepCompleted);
        Assert.Equal("01-rhodri", runtime.CurrentStepId);

        Assert.True(runtime.ApplyObjectiveSignal(new("interact-npc", Rhodri)).StepCompleted);
        Assert.True(runtime.ApplyObjectiveSignal(new("kill", Elidyn)).StepCompleted);
        Assert.True(runtime.ApplyObjectiveSignal(new("interact-npc", Rhodri)).StepCompleted);
        Assert.Equal(finalStepId, runtime.CurrentStepId);
    }

    [Theory]
    [InlineData(VahreenHumberton)]
    [InlineData(VahreenCotswold)]
    public void HereticUsesEitherVerifiedVahreenAndReturnsToTheSharedRoute(string trainerId)
    {
        QuestDirectorDefinition definition = Load();
        QuestDirectorRuntimeState runtime = NewRuntime(definition, "33");

        Assert.Equal("00-heretic-trainer", runtime.CurrentStepId);
        QuestDirectorStep opening = runtime.CurrentStep;
        Assert.Equal(1, opening.RequiredObjectives);
        Assert.Equal(2, opening.Objectives.Count);
        Assert.Contains("Disciple Vahreen", opening.Goal, StringComparison.Ordinal);
        Assert.True(runtime.ApplyObjectiveSignal(new("interact-npc", trainerId)).StepCompleted);
        Assert.Equal("01-rhodri", runtime.CurrentStepId);
    }

    [Fact]
    public void CombatRouteUsesOneExactUniqueNamedLordObjectiveAndNoUnverifiedAlternativeKills()
    {
        QuestDirectorDefinition definition = Load();
        QuestDirectorStep combat = definition.Steps.Single(step => step.Id == "02-elidyn");
        QuestDirectorObjective objective = Assert.Single(combat.Objectives);

        Assert.Equal("kill", objective.Type);
        Assert.Equal(Elidyn, objective.Target);
        Assert.Equal("id", objective.Match);
        Assert.Contains("Defeat", combat.Goal, StringComparison.Ordinal);
        Assert.DoesNotContain(definition.Steps.SelectMany(step => step.Objectives), item =>
            item.Type == "kill" && item.Target != Elidyn);
    }

    [Fact]
    public void HereticFinalBranchAndRewardMappingAreExplicit()
    {
        QuestDirectorDefinition definition = Load();
        QuestDirectorStep final = definition.Steps.Single(step => step.Id == "04h");

        Assert.Equal(1, final.RequiredObjectives);
        Assert.Contains(final.Objectives, objective => objective.Target == VahreenHumberton);
        Assert.Contains(final.Objectives, objective => objective.Target == VahreenCotswold);
        Assert.All(definition.Rewards.Items.Where(item => item.ClassName == "33"), item =>
            Assert.StartsWith("HereticEpic", item.ItemId, StringComparison.Ordinal));
    }

    [Fact]
    public void PlayerFacingTextHasNoTechnicalMarkupAndEveryAuthoredSpeechIsSubstantial()
    {
        XElement quest = XDocument.Load(QuestPath).Root!;
        string[] ordinaryText = ["title", "description", "goal", "summary", "story", "notes", "message"];
        foreach (XElement text in quest.DescendantsAndSelf().Where(element => ordinaryText.Contains(element.Name.LocalName, StringComparer.Ordinal)))
        {
            Assert.DoesNotContain("[", text.Value, StringComparison.Ordinal);
            Assert.DoesNotContain("]", text.Value, StringComparison.Ordinal);
        }

        foreach (XElement speech in quest.Descendants("say").Concat(quest.Descendants("say-to-player")))
            Assert.True(speech.Value.Trim().Length >= 400, $"Speech is too short: {speech.Value.Trim().Length} characters.");

        foreach (XAttribute attribute in quest.DescendantsAndSelf().Attributes())
        {
            if (attribute.Parent?.Name.LocalName == "whisper-npc" && attribute.Name.LocalName == "prompt") continue;
            Assert.DoesNotContain("[", attribute.Value, StringComparison.Ordinal);
            Assert.DoesNotContain("]", attribute.Value, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void QuestHasNoInertItemLifecycleRequirementsOrUnreachableSteps()
    {
        QuestDirectorDefinition definition = Load();
        Assert.Empty(definition.Items);
        Assert.DoesNotContain(definition.Steps.SelectMany(step => step.Objectives), objective =>
            objective.Type is "collect-item" or "deliver-item" or "use-item" or "equip-item");
        Assert.DoesNotContain(definition.OnAbandon, action => action.Type == "remove-item");
        Assert.Equal(
            new[] { "00-cabalist-trainer", "00-infiltrator-trainer", "00-mercenary-trainer", "00-necromancer-trainer", "00-reaver-trainer", "00-heretic-trainer", "01-rhodri", "02-elidyn", "03-rhodri", "04i", "04m", "04c", "04n", "04r", "04h" },
            definition.Steps.Select(step => step.Id));
        Assert.All(definition.Steps, step => Assert.NotEmpty(step.Objectives));
    }
}
