using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Blackthorn.GS.QuestDirector;

namespace Blackthorn.UnitTests;

public sealed class DwarfRaidQuestTests
{
    private const string QuestId = "albion-defenders-epic-07-dwarf-raid";
    private const string Armsman = "2";
    private const string Scout = "3";
    private const string Friar = "10";
    private const string Theurgist = "5";
    private const string CaptainAlphin = "72e7471e-7230-4822-a39d-b03310062461";
    private const string LieutenantKaherdin = "accb6cb9-44a2-480d-a01a-fdcbda3a2706";
    private const string BrotherEthelbald = "1b1b6822-448f-4ee2-ba48-af83b46ba5fd";
    private const string MasterCear = "8ab29ec3-03a4-4618-ae33-d2ad0b20ba5f";
    private const string Jursen = "d46fbeb5-b5cd-4289-b7b1-494f4401c924";
    private const string Ryder = "6698c218-a664-4151-8975-8c9537d344ed";
    private const string Recommendation = "albion_defenders_epic_07_recommendation";
    private const string Cap = "albion_defenders_epic_07_dwarf_raid_usable_5";
    private const string Ring = "albion_defenders_epic_07_dwarf_raid_usable_3";
    private static string QuestPath => FindRepositoryFile("albion-defenders-epic-07-dwarf-raid.quest.xml");
    private static QuestDirectorDefinition Load() => QuestDirectorXmlLoader.LoadFile(QuestPath);

    [Fact]
    public void IdentityOffersAndCanonicalFlowMatchTheArchiveAndLiveAnchors()
    {
        QuestDirectorDefinition definition = Load();

        Assert.Equal(QuestId, definition.Id);
        Assert.Equal("Epic - Dwarf Raid", definition.Name);
        Assert.Equal(8, definition.Version);
        Assert.Equal(7, definition.MinLevel);
        Assert.Equal(50, definition.MaxLevel);
        Assert.Equal(1, definition.RepeatLimit);
        Assert.Equal(CaptainAlphin, definition.StartNpcId);
        Assert.Equal("albion-defenders-epic-11-fortune-of-few", definition.NextQuestId);
        Assert.Contains(definition.Eligibility, condition => condition.Type == "realm" && condition.Value == "Albion");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "class-any" && condition.Value == "2, 3, 10, 5");

        Dictionary<string, string> offers = definition.OfferNpcs.ToDictionary(offer => offer.ClassName, offer => offer.NpcId);
        Assert.Equal(new[] { Friar, Armsman, Scout, Theurgist }, offers.Keys.OrderBy(value => value));
        Assert.Equal(CaptainAlphin, offers[Armsman]);
        Assert.Equal(LieutenantKaherdin, offers[Scout]);
        Assert.Equal(BrotherEthelbald, offers[Friar]);
        Assert.Equal(MasterCear, offers[Theurgist]);

        Assert.Equal(
            new[]
            {
                "00-armsman-trainer", "00-scout-trainer", "00-friar-trainer", "00-theurgist-trainer",
                "answer-lieutenant-jursen", "repel-the-dwarf-raiders", "report-to-lieutenant-jursen",
                "deliver-recommendation-to-captain-ryder"
            },
            definition.Steps.Select(step => step.Id));
        Assert.Equal(CaptainAlphin, definition.Steps[0].Objectives.Single().Target);
        Assert.Equal(LieutenantKaherdin, definition.Steps[1].Objectives.Single().Target);
        Assert.Equal(BrotherEthelbald, definition.Steps[2].Objectives.Single().Target);
        Assert.Equal(MasterCear, definition.Steps[3].Objectives.Single().Target);
        Assert.Equal(Jursen, definition.Steps[4].Objectives.Single().Target);
        Assert.Equal(Ryder, definition.Steps[7].Objectives.Single().Target);
        Assert.Equal(Recommendation, definition.Steps[7].Objectives.Single().ItemId);

        QuestDirectorObjective raiders = Assert.Single(definition.Steps[5].Objectives);
        Assert.Equal("kill", raiders.Type);
        Assert.Equal("dwarf raider", raiders.Target);
        Assert.Equal("name", raiders.Match);
        Assert.Equal(2, raiders.Count);
        Assert.Equal(4600, definition.Rewards.Experience);
        Assert.Equal(0, definition.Rewards.Money);
        Assert.Equal(0, definition.Rewards.RealmPoints);
        Assert.Equal(0, definition.Rewards.BountyPoints);
    }

    [Theory]
    [InlineData(Armsman, "00-armsman-trainer", CaptainAlphin, "Captain Alphin", "Armsman")]
    [InlineData(Scout, "00-scout-trainer", LieutenantKaherdin, "Lieutenant Kaherdin", "Scout")]
    [InlineData(Friar, "00-friar-trainer", BrotherEthelbald, "Brother Ethelbald", "Friar")]
    [InlineData(Theurgist, "00-theurgist-trainer", MasterCear, "Master Cear", "Theurgist")]
    public void RuntimeSelectsOnlyTheMatchingTrainerAndContinuesToJursen(
        string classId, string trainerStepId, string trainerNpcId, string trainerName, string className)
    {
        QuestDirectorRuntimeState runtime = NewRuntime(classId);

        Assert.Equal(trainerStepId, runtime.CurrentStepId);
        Assert.Contains(trainerName, runtime.CurrentStep.Goal, StringComparison.Ordinal);
        Assert.Contains(className, runtime.CurrentStep.Goal, StringComparison.Ordinal);
        foreach (string otherTrainer in new[] { CaptainAlphin, LieutenantKaherdin, BrotherEthelbald, MasterCear })
            if (!string.Equals(otherTrainer, trainerNpcId, StringComparison.Ordinal))
                Assert.False(runtime.ApplyObjectiveSignal(new("interact-npc", otherTrainer)).Matched);

        QuestDirectorProgressResult trainer = runtime.ApplyObjectiveSignal(new("interact-npc", trainerNpcId));
        Assert.True(trainer.StepCompleted);
        Assert.Equal("answer-lieutenant-jursen", runtime.CurrentStepId);
        Assert.True(runtime.ApplyObjectiveSignal(new("interact-npc", Jursen)).StepCompleted);
        Assert.Equal("repel-the-dwarf-raiders", runtime.CurrentStepId);
    }

    [Fact]
    public void NameMatchedCombatAndRecommendationLifecycleAreOrderedAndCompleteOnce()
    {
        QuestDirectorRuntimeState runtime = NewRuntime(Armsman);
        runtime.ApplyObjectiveSignal(new("interact-npc", CaptainAlphin));
        QuestDirectorProgressResult answer = runtime.ApplyObjectiveSignal(new("interact-npc", Jursen));
        Assert.Contains(answer.Actions, action => action.Type == "grant-money" && action.Amount == 200);

        QuestDirectorProgressResult first = runtime.ApplyObjectiveSignal(new("kill", TargetName: "dwarf raider"));
        Assert.True(first.Matched);
        Assert.False(first.StepCompleted);

        QuestDirectorProgressResult second = runtime.ApplyObjectiveSignal(new("kill", TargetName: "dwarf raider"));
        Assert.True(second.StepCompleted);
        Assert.Contains(second.Actions, action => action.Type == "message");
        Assert.Equal("report-to-lieutenant-jursen", runtime.CurrentStepId);

        QuestDirectorProgressResult recommendation = runtime.ApplyObjectiveSignal(new("interact-npc", Jursen));
        Assert.True(recommendation.StepCompleted);
        Assert.Contains(recommendation.Actions, action => action.Type == "give-item" && action.Value == Recommendation && action.Amount == 1);
        Assert.Equal("deliver-recommendation-to-captain-ryder", runtime.CurrentStepId);

        QuestDirectorProgressResult completion = runtime.ApplyObjectiveSignal(new("deliver-item", Ryder, ItemId: Recommendation));
        Assert.False(completion.QuestCompleted);
        Assert.Contains(completion.Actions, action => action.Type == "remove-item" && action.Value == Recommendation && action.Amount == 1);
        Assert.Equal(QuestDirectorRuntimeStatus.AwaitingRewardChoice, runtime.Status);
    }

    [Fact]
    public void QuestOwnedRecommendationHasOneAcquisitionDeliveryAndAbandonmentCleanup()
    {
        QuestDirectorDefinition definition = Load();

        Assert.Single(definition.Steps[6].OnComplete, action => action.Type == "give-item" && action.Value == Recommendation && action.Amount == 1);
        Assert.Single(definition.Steps[7].OnComplete, action => action.Type == "remove-item" && action.Value == Recommendation && action.Amount == 1);
        Assert.Single(definition.OnAbandon, action => action.Type == "remove-item" && action.Value == Recommendation && action.Amount == 1);
        Assert.Equal(1, definition.Steps.SelectMany(step => step.OnComplete).Count(action => action.Type == "give-item" && action.Value == Recommendation));
        Assert.Equal(1, definition.Steps.SelectMany(step => step.OnComplete).Count(action => action.Type == "remove-item" && action.Value == Recommendation));
    }

    [Fact]
    public void RewardMappingUsesVerifiedClassesAndArchiveOverrides()
    {
        QuestDirectorDefinition definition = Load();

        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "dbe_163" && reward.ClassName == Armsman);
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == Ring && reward.ClassName == Scout);
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "dbe_730883" && reward.ClassName == Friar);
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == Cap && reward.ClassName == Theurgist);
        Assert.DoesNotContain(definition.Items, item => item.Id is "dbe_473449" or "dbe_529361");

        QuestDirectorItemStats cap = definition.Items.Single(item => item.Id == Cap).Stats!;
        Assert.Equal(51, cap.Bonus1Type);
        Assert.Equal(5, cap.Bonus2Type);
        Assert.Equal(17, cap.Bonus3Type);
        Assert.Equal(9, cap.Bonus4Type);
        Assert.Equal(15, cap.Utility);
        Assert.Equal(Theurgist, cap.AllowedClasses);

        QuestDirectorItemStats ring = definition.Items.Single(item => item.Id == Ring).Stats!;
        Assert.Equal(168, ring.Bonus4Type);
        Assert.Equal(5, ring.BonusLevel);
        Assert.Equal(3, ring.Weight);
        Assert.Equal(Scout, ring.AllowedClasses);

        QuestDirectorItemStats girdle = definition.Items.Single(item => item.Id == "dbe_730883").Stats!;
        Assert.Equal(48, girdle.Bonus1Type);
        Assert.Equal(10, girdle.Bonus4Type);
        Assert.Equal(1, girdle.Realm);
        Assert.Equal(Friar, girdle.AllowedClasses);

        QuestDirectorItemStats sleeves = definition.Items.Single(item => item.Id == "dbe_163").Stats!;
        Assert.Equal(43, sleeves.Bonus1Type);
        Assert.Equal(19, sleeves.Bonus3Type);
        Assert.Equal(4, sleeves.BonusLevel);
        Assert.Equal(Armsman, sleeves.AllowedClasses);
    }

    [Fact]
    public void PlayerFacingTextAndStructureHaveNoTechnicalMarkupAndDialogueIsSubstantial()
    {
        XDocument xml = XDocument.Load(QuestPath);
        XElement root = xml.Root!;
        Assert.DoesNotContain(QuestDirectorEpicStructureValidator.Validate(root), issue => issue.Severity == QuestDirectorStructureSeverity.Error);
        Assert.All(root.Descendants().Where(element => element.Name.LocalName is "say" or "say-to-player" or "dialogue"), element =>
            Assert.True(element.Value.Length >= 400, $"Dialogue was {element.Value.Length} characters."));

        foreach (XElement element in root.Descendants().Where(element =>
                     element.Name.LocalName is "summary" or "story" or "title" or "description" or "goal" or "complete-quest" or "message"))
        {
            Assert.DoesNotContain('[', element.Value);
            Assert.DoesNotContain(']', element.Value);
            Assert.DoesNotContain("npcId", element.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("whisper", element.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Quest Director", element.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("template", element.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("UUID", element.Value, StringComparison.OrdinalIgnoreCase);
        }

        Assert.All(root.Descendants("step"), step => Assert.NotEmpty(step.Element("objectives")!.Elements()));
        Assert.DoesNotContain(root.Descendants("kill"), kill => kill.Attribute("target") != null);
    }

    private static QuestDirectorRuntimeState NewRuntime(string classId) =>
        new(Load(), conditionEvaluator: condition =>
            condition.Type.Equals("class", StringComparison.OrdinalIgnoreCase) && condition.Value == classId);

    private static string FindRepositoryFile(string fileName)
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null)
        {
            string candidate = Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", fileName);
            if (File.Exists(candidate)) return candidate;
            directory = directory.Parent;
        }

        throw new FileNotFoundException(fileName);
    }
}
