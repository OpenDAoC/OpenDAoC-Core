using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Blackthorn.GS.QuestDirector;

namespace Blackthorn.UnitTests;

public sealed class CraftOfRetributionQuestTests
{
    private const string QuestId = "albion-defenders-epic-40-the-craft-of-retribution";
    private const string Armsman = "2";
    private const string Scout = "3";
    private const string Friar = "10";
    private const string Theurgist = "5";
    private const string CaptainAlphin = "72e7471e-7230-4822-a39d-b03310062461";
    private const string LieutenantKaherdin = "accb6cb9-44a2-480d-a01a-fdcbda3a2706";
    private const string BrotherEthelbald = "1b1b6822-448f-4ee2-ba48-af83b46ba5fd";
    private const string MasterCear = "8ab29ec3-03a4-4618-ae33-d2ad0b20ba5f";
    private const string Kuebler = "6fe0cc46-82e9-45f8-9182-359730296e97";
    private const string Leri = "a69cefd1-b9d1-4644-a992-a17baaf7ab2d";
    private const string Cynwik = "829c7123-4cbf-4656-b4d0-b317d8c6aa16";
    private const string Fasius = "fcdc05be-5d77-4273-8945-1802be1a19b5";
    private const string Journal = "d40journal";
    private const string Amulet = "d40amulet";
    private const string Bracelet = "d40bracelet";
    private const string Ring = "d40ring";
    private const string Belt = "d40belt";
    private const string FasiusAmulet = "d40fasius";

    private static string QuestPath
    {
        get
        {
            DirectoryInfo? directory = new(AppContext.BaseDirectory);
            while (directory != null && !File.Exists(Path.Combine(directory.FullName,
                       "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion",
                       "albion-defenders-epic-40-the-craft-of-retribution.quest.xml")))
                directory = directory.Parent;

            return directory == null
                ? throw new DirectoryNotFoundException("Craft of Retribution quest file was not found.")
                : Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion",
                    "albion-defenders-epic-40-the-craft-of-retribution.quest.xml");
        }
    }

    private static XElement Quest => XDocument.Load(QuestPath).Root!;
    private static QuestDirectorDefinition Load() => QuestDirectorXmlLoader.LoadFile(QuestPath);

    [Fact]
    public void IdentityEligibilityOffersAndObjectiveOrderMatchTheArchiveRoute()
    {
        QuestDirectorDefinition definition = Load();

        Assert.Equal(QuestId, definition.Id);
        Assert.Equal("Epic - The Craft of Retribution", definition.Name);
        Assert.Equal(4, definition.Version);
        Assert.Equal(40, definition.MinLevel);
        Assert.Equal(50, definition.MaxLevel);
        Assert.Equal(1, definition.RepeatLimit);
        Assert.Equal(CaptainAlphin, definition.StartNpcId);
        Assert.Equal("albion-defenders-epic-43-feast-of-the-decadent-i", definition.NextQuestId);
        Assert.Contains(definition.Eligibility, condition => condition.Type == "realm" && condition.Value == "Albion");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "class-any" && condition.Value == "2, 10, 3, 5");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "quest-completed" &&
            condition.Value == "albion-defenders-epic-30-hands-of-fate");

        Dictionary<string, string> offers = definition.OfferNpcs.ToDictionary(offer => offer.ClassName, offer => offer.NpcId);
        Assert.Equal(4, offers.Count);
        Assert.Equal(CaptainAlphin, offers[Armsman]);
        Assert.Equal(LieutenantKaherdin, offers[Scout]);
        Assert.Equal(BrotherEthelbald, offers[Friar]);
        Assert.Equal(MasterCear, offers[Theurgist]);

        Assert.Equal(
            new[]
            {
                "00-armsman-trainer", "00-scout-trainer", "00-friar-trainer", "00-theurgist-trainer",
                "01-kuebler", "02-leri", "03-shamaness", "04-journal", "05-imaginifer", "06-aquilifer",
                "07-signifier", "08-draconarius", "09-assemble", "10-leri", "11-cynwik", "12-fasius", "13-reward"
            },
            definition.Steps.Select(step => step.Id));

        Assert.Equal(Kuebler, definition.Steps.Single(step => step.Id == "01-kuebler").Objectives.Single().Target);
        Assert.Equal(Leri, definition.Steps.Single(step => step.Id == "02-leri").Objectives.Single().Target);
        Assert.Equal(Cynwik, definition.Steps.Single(step => step.Id == "11-cynwik").Objectives.Single().Target);
        Assert.Equal(Fasius, definition.Steps.Single(step => step.Id == "12-fasius").Objectives.Single().Target);
        Assert.Equal("Forest Sauvage", definition.Steps.Single(step => step.Id == "01-kuebler").Goal.Split(" in ", StringSplitOptions.None)[1].TrimEnd('.'));
        Assert.Contains("Snowdonia Fortress", definition.Steps.Single(step => step.Id == "04-journal").Goal, StringComparison.Ordinal);
        Assert.Contains("Black Mtns. North", definition.Steps.Single(step => step.Id == "11-cynwik").Goal, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(Armsman, "00-armsman-trainer", CaptainAlphin, "Captain Alphin", "Armsman")]
    [InlineData(Scout, "00-scout-trainer", LieutenantKaherdin, "Lieutenant Kaherdin", "Scout")]
    [InlineData(Friar, "00-friar-trainer", BrotherEthelbald, "Brother Ethelbald", "Friar")]
    [InlineData(Theurgist, "00-theurgist-trainer", MasterCear, "Master Cear", "Theurgist")]
    public void RuntimeSelectsOnlyTheMatchingTrainerBranch(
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
        Assert.Equal("01-kuebler", runtime.CurrentStepId);
        Assert.True(runtime.ApplyObjectiveSignal(new("interact-npc", Kuebler)).StepCompleted);
        Assert.Equal("02-leri", runtime.CurrentStepId);
    }

    [Fact]
    public void NormalRomanObjectivesUseOneNameMatchedTargetEach()
    {
        QuestDirectorDefinition definition = Load();
        Dictionary<string, string> expected = new()
        {
            ["03-shamaness"] = "arawnite shamaness",
            ["05-imaginifer"] = "imaginifer",
            ["06-aquilifer"] = "aquilifer",
            ["07-signifier"] = "signifier",
            ["08-draconarius"] = "draconarius"
        };

        foreach (KeyValuePair<string, string> pair in expected)
        {
            QuestDirectorObjective objective = Assert.Single(definition.Steps.Single(step => step.Id == pair.Key).Objectives);
            Assert.Equal("kill", objective.Type);
            Assert.Equal(pair.Value, objective.Target);
            Assert.Equal("name", objective.Match);
        }

        Assert.Equal("id", definition.Steps.Single(step => step.Id == "12-fasius").Objectives.Single().Match);
        Assert.DoesNotContain(definition.Steps.SelectMany(step => step.Objectives), objective =>
            objective.Type == "kill" &&
            (objective.Target is "763431a2-b401-409d-97a6-a73f079bce7c" or
                "645038d0-5c96-4050-b39b-7671d923c09d" or
                "8ab01d34-b87c-4896-91ae-49c2e54b8e39" or
                "d2743119-0413-445e-8808-74e6550370f5"));
    }

    [Fact]
    public void FullRuntimeFlowAcquiresDeliversConsumesAndReturnsQuestItems()
    {
        QuestDirectorRuntimeState runtime = NewRuntime(Armsman);
        runtime.ApplyObjectiveSignal(new("interact-npc", CaptainAlphin));
        runtime.ApplyObjectiveSignal(new("interact-npc", Kuebler));
        runtime.ApplyObjectiveSignal(new("interact-npc", Leri));

        QuestDirectorProgressResult shaman = runtime.ApplyObjectiveSignal(new("kill", TargetName: "arawnite shamaness"));
        Assert.Contains(shaman.Actions, action => action.Type == "give-item" && action.Value == Journal);
        Assert.Equal("04-journal", runtime.CurrentStepId);

        QuestDirectorProgressResult journal = runtime.ApplyObjectiveSignal(new("deliver-item", Leri, ItemId: Journal));
        Assert.Contains(journal.Actions, action => action.Type == "remove-item" && action.Value == Journal);
        Assert.Equal("05-imaginifer", runtime.CurrentStepId);

        string[] mobNames = { "imaginifer", "aquilifer", "signifier", "draconarius" };
        string[] tokenIds = { Amulet, Bracelet, Ring, Belt };
        for (int index = 0; index < mobNames.Length; index++)
        {
            QuestDirectorProgressResult kill = runtime.ApplyObjectiveSignal(new("kill", TargetName: mobNames[index]));
            Assert.True(kill.StepCompleted);
            Assert.Contains(kill.Actions, action => action.Type == "give-item" && action.Value == tokenIds[index]);
        }

        Assert.Equal("09-assemble", runtime.CurrentStepId);
        QuestDirectorProgressResult assemble = runtime.ApplyObjectiveSignal(new("use-item", ItemId: Belt));
        Assert.Equal("10-leri", runtime.CurrentStepId);
        Assert.Contains(assemble.Actions, action => action.Type == "remove-item" && action.Value == Amulet);
        Assert.Contains(assemble.Actions, action => action.Type == "remove-item" && action.Value == Bracelet);
        Assert.Contains(assemble.Actions, action => action.Type == "remove-item" && action.Value == Ring);
        Assert.Contains(assemble.Actions, action => action.Type == "remove-item" && action.Value == Belt);
        Assert.Contains(assemble.Actions, action => action.Type == "give-item" && action.Value == FasiusAmulet);

        QuestDirectorProgressResult proof = runtime.ApplyObjectiveSignal(new("deliver-item", Leri, ItemId: FasiusAmulet));
        Assert.Contains(proof.Actions, action => action.Type == "remove-item" && action.Value == FasiusAmulet);
        Assert.Contains(proof.Actions, action => action.Type == "give-item" && action.Value == FasiusAmulet);
        Assert.Equal("11-cynwik", runtime.CurrentStepId);

        QuestDirectorProgressResult cynwik = runtime.ApplyObjectiveSignal(new("deliver-item", Cynwik, ItemId: FasiusAmulet));
        Assert.Contains(cynwik.Actions, action => action.Type == "remove-item" && action.Value == FasiusAmulet);
        Assert.Contains(cynwik.Actions, action => action.Type == "give-item" && action.Value == FasiusAmulet);
        Assert.Equal("12-fasius", runtime.CurrentStepId);

        Assert.True(runtime.ApplyObjectiveSignal(new("kill", Fasius)).StepCompleted);
        QuestDirectorProgressResult completion = runtime.ApplyObjectiveSignal(new("deliver-item", Leri, ItemId: FasiusAmulet));
        Assert.Contains(completion.Actions, action => action.Type == "remove-item" && action.Value == FasiusAmulet);
        Assert.Equal(QuestDirectorRuntimeStatus.AwaitingRewardChoice, runtime.Status);
    }

    [Fact]
    public void RewardsAndAbandonmentCleanupPreserveClassMapping()
    {
        QuestDirectorDefinition definition = Load();

        Assert.Equal(606058560, definition.Rewards.Experience);
        Assert.Equal(0, definition.Rewards.Money);
        Assert.Equal(0, definition.Rewards.RealmPoints);
        Assert.Equal(0, definition.Rewards.BountyPoints);
        Assert.Equal(15, definition.Rewards.Items.Count);
        Assert.Equal(8, definition.Rewards.Items.Count(item => item.ClassName == Armsman));
        Assert.Equal(2, definition.Rewards.Items.Count(item => item.ClassName == Friar));
        Assert.Equal(2, definition.Rewards.Items.Count(item => item.ClassName == Scout));
        Assert.Equal(3, definition.Rewards.Items.Count(item => item.ClassName == Theurgist));
        Assert.All(definition.Rewards.Items, item => Assert.True(item.Choice));

        foreach (string itemId in new[] { Journal, Amulet, Bracelet, Ring, Belt, FasiusAmulet })
            Assert.Contains(definition.OnAbandon, action => action.Type == "remove-item" && action.Value == itemId && action.Amount == 1);

        Assert.Single(definition.Steps.Single(step => step.Id == "03-shamaness").OnComplete,
            action => action.Type == "give-item" && action.Value == Journal);
        Assert.Single(definition.Steps.Single(step => step.Id == "04-journal").OnComplete,
            action => action.Type == "remove-item" && action.Value == Journal);
        Assert.Equal(3, definition.Steps.SelectMany(step => step.OnComplete).Count(action => action.Type == "give-item" && action.Value == FasiusAmulet));
        Assert.Equal(3, definition.Steps.SelectMany(step => step.OnComplete).Count(action => action.Type == "remove-item" && action.Value == FasiusAmulet));
    }

    [Fact]
    public void PlayerFacingTextIsSubstantialAndFreeOfTechnicalOrInventedObjectLanguage()
    {
        XElement root = Quest;
        Assert.DoesNotContain(QuestDirectorEpicStructureValidator.Validate(root), issue => issue.Severity == QuestDirectorStructureSeverity.Error);

        Assert.All(root.Descendants().Where(element => element.Name.LocalName is "say" or "say-to-player" or "dialogue"), element =>
            Assert.True(element.Value.Trim().Length >= 400, $"Dialogue was {element.Value.Trim().Length} characters."));

        foreach (XElement element in root.Descendants().Where(element =>
                     element.Name.LocalName is "summary" or "story" or "title" or "description" or "goal" or "message" or "complete-quest"))
        {
            Assert.DoesNotContain('[', element.Value);
            Assert.DoesNotContain(']', element.Value);
            Assert.DoesNotContain("UUID", element.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("template", element.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Quest Director", element.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("whisper", element.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotMatch(@"\b\d{4,6}\s*,\s*\d{4,6}\b", element.Value);
            Assert.DoesNotContain("round chamber", element.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("center of their chamber", element.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("aqueduct", element.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("pillars", element.Value, StringComparison.OrdinalIgnoreCase);
        }
    }

    private static QuestDirectorRuntimeState NewRuntime(string classId) =>
        new(Load(), conditionEvaluator: condition =>
            condition.Type.Equals("class", StringComparison.OrdinalIgnoreCase) && condition.Value == classId);
}
