using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Linq;
using Blackthorn.GS.QuestDirector;

namespace Blackthorn.UnitTests;

public sealed class FeastOfTheDecadent50QuestTests
{
    private const string QuestFile = "albion-defenders-epic-50-feast-of-the-decadent-iv.quest.xml";
    private const string QuestId = "albion-defenders-epic-50-feast-of-the-decadent-iv";
    private const string PreviousQuestId = "albion-defenders-epic-48-feast-of-the-decadent-iii";
    private const string Armsman = "72e7471e-7230-4822-a39d-b03310062461";
    private const string Friar = "1b1b6822-448f-4ee2-ba48-af83b46ba5fd";
    private const string Scout = "accb6cb9-44a2-480d-a01a-fdcbda3a2706";
    private const string Theurgist = "8ab29ec3-03a4-4618-ae33-d2ad0b20ba5f";
    private const string Lidmann = "38f2eb44-bd21-4760-ab03-cfb084423172";
    private const string Elvinia = "b489f1cd-ee47-4409-84ad-edf70e0c1cd0";
    private const string Uragaig = "d932c2c9-c12d-4bfa-a355-e66f06b31ed6";
    private const string Kalea = "11e67934-933a-41e1-a496-375cdb7c3c54";

    [Fact]
    public void PreservesIdentityEligibilityAndClassTrainerOffers()
    {
        QuestDirectorDefinition definition = LoadDefinition();

        Assert.Equal(QuestId, definition.Id);
        Assert.Equal(5, definition.Version);
        Assert.Equal("Epic - Feast of the Decadent (Level 50)", definition.Name);
        Assert.Equal(50, definition.MinLevel);
        Assert.Equal(50, definition.MaxLevel);
        Assert.Equal(1, definition.RepeatLimit);
        Assert.Equal(Armsman, definition.StartNpcId);
        Assert.Equal(string.Empty, definition.NextQuestId);
        Assert.Contains(definition.Eligibility, condition => condition.Type == "realm" && condition.Value == "Albion");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "class-any" && condition.Value == "2, 10, 3, 5");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "quest-completed" && condition.Value == PreviousQuestId);
        Assert.Equal(
            new[] { (NpcId: Armsman, ClassName: "2"), (NpcId: Friar, ClassName: "10"), (NpcId: Scout, ClassName: "3"), (NpcId: Theurgist, ClassName: "5") },
            definition.OfferNpcs.Select(offer => (offer.NpcId, offer.ClassName)));
    }

    [Theory]
    [InlineData("2", "00-armsman-trainer", Armsman, "04a", "05-kalea")]
    [InlineData("10", "00-friar-trainer", Friar, "04f", "05-kalea")]
    [InlineData("3", "00-scout-trainer", Scout, "04s", "05-kalea")]
    [InlineData("5", "00-theurgist-trainer", Theurgist, "04t", "05-kalea")]
    public void RoutesEveryClassThroughVerifiedTrainersAndTrainerExperience(
        string classId, string openingStepId, string trainerId, string returnStepId, string rewardStepId)
    {
        QuestDirectorDefinition definition = LoadDefinition();
        QuestDirectorRuntimeState runtime = NewRuntime(definition, classId);

        Assert.Equal(openingStepId, runtime.CurrentStepId);
        Assert.True(runtime.ApplyObjectiveSignal(new("interact-npc", trainerId)).StepCompleted);
        Assert.Equal("01-lidmann", runtime.CurrentStepId);
        Assert.True(runtime.ApplyObjectiveSignal(new("interact-npc", Lidmann)).StepCompleted);
        Assert.True(runtime.ApplyObjectiveSignal(new("interact-npc", Elvinia)).StepCompleted);
        Assert.True(runtime.ApplyObjectiveSignal(new("kill", Uragaig)).StepCompleted);
        Assert.Equal(returnStepId, runtime.CurrentStepId);

        QuestDirectorProgressResult trainer = runtime.ApplyObjectiveSignal(new("interact-npc", trainerId));
        Assert.True(trainer.StepCompleted);
        Assert.Contains(trainer.Actions, action => action.Type == "grant-experience" && action.Amount == 1937768448);
        Assert.Equal(rewardStepId, runtime.CurrentStepId);
        QuestDirectorProgressResult reward = runtime.ApplyObjectiveSignal(new("interact-npc", Kalea));
        Assert.True(reward.StepCompleted);
        Assert.Equal(QuestDirectorRuntimeStatus.AwaitingRewardChoice, runtime.Status);
    }

    [Fact]
    public void UsesTheUniqueNamedBossAndArchiveAlignedArmorStats()
    {
        QuestDirectorDefinition definition = LoadDefinition();
        QuestDirectorObjective boss = definition.Steps.Single(step => step.Id == "03-uragaig").Objectives.Single();

        Assert.Equal("kill", boss.Type);
        Assert.Equal(Uragaig, boss.Target);
        Assert.Equal("id", boss.Match);
        Assert.Equal(24, definition.Items.Count);
        Assert.Equal(new[] { 6, 6, 6, 6 }, definition.Items.GroupBy(item => item.Stats!.AllowedClasses).Select(group => group.Count()).OrderBy(count => count));

        QuestDirectorItemDefinition helm = definition.Items.Single(item => item.Id == "d50ah");
        Assert.Equal("ArmsmanEpicHelm", helm.TemplateId);
        Assert.Equal(64, helm.Model);
        Assert.Equal(100, helm.Stats!.DpsAf);
        Assert.Equal(34, helm.Stats.SpeedAbs);
        Assert.Equal(40, helm.Stats.Weight);
        Assert.Equal(48.70, helm.Stats.Utility);
        Assert.Equal(0, helm.Stats.ProcSpellId);

        QuestDirectorItemDefinition theurgistBoots = definition.Items.Single(item => item.Id == "d50tb");
        Assert.Equal(143, theurgistBoots.Model);
        Assert.Equal(50, theurgistBoots.Stats!.DpsAf);
        Assert.Equal(6, theurgistBoots.Stats.Bonus1);
        Assert.Equal(126, theurgistBoots.Stats.Bonus1Type);
        Assert.Equal(72.70, theurgistBoots.Stats.Utility);

        Assert.Equal(0, definition.Rewards.Experience);
        Assert.Equal(4, definition.Steps.SelectMany(step => step.OnComplete).Count(action => action.Type == "grant-experience" && action.Amount == 1937768448));
        Assert.DoesNotContain(definition.Steps.SelectMany(step => step.OnComplete), action => action.Type == "give-item" && action.Value.StartsWith("d50", StringComparison.Ordinal));
    }

    [Fact]
    public void KeepsPlayerTextAndDialogueWithinTheEpicContract()
    {
        XDocument xml = XDocument.Load(FindQuestPath(), LoadOptions.SetLineInfo);
        XElement root = xml.Root!;
        string[] playerFacingNames = { "summary", "story", "title", "description", "goal", "message", "complete-quest" };

        Assert.DoesNotContain(QuestDirectorEpicStructureValidator.Validate(root), issue => issue.Severity == QuestDirectorStructureSeverity.Error);

        foreach (XElement text in root.DescendantsAndSelf().Where(element => playerFacingNames.Contains(element.Name.LocalName)))
        {
            Assert.DoesNotContain('[', text.Value);
            Assert.DoesNotContain(']', text.Value);
        }

        XElement[] dialogue = root.Descendants("say-to-player").ToArray();
        Assert.Equal(11, dialogue.Length);
        Assert.All(dialogue, line => Assert.True(line.Value.Length >= 400, $"Short dialogue at line {((IXmlLineInfo)line).LineNumber}: {line.Value.Length} characters."));
    }

    private static QuestDirectorRuntimeState NewRuntime(QuestDirectorDefinition definition, string classId) =>
        new(definition, conditionEvaluator: condition =>
            condition.Type.Equals("class", StringComparison.OrdinalIgnoreCase) && condition.Value == classId ||
            condition.Type.Equals("level", StringComparison.OrdinalIgnoreCase) && condition.Value == "50");

    private static QuestDirectorDefinition LoadDefinition() => QuestDirectorXmlLoader.LoadFile(FindQuestPath());

    private static string FindQuestPath()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null)
        {
            string candidate = Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", QuestFile);
            if (File.Exists(candidate)) return candidate;
            directory = directory.Parent;
        }

        throw new FileNotFoundException($"Could not find {QuestFile}.");
    }
}
