using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Blackthorn.GS.QuestDirector;

namespace Blackthorn.UnitTests;

public sealed class TheThreeSistersQuestTests
{
    private const string QuestFile = "midgard-mystic-epic-40-the-three-sisters.quest.xml";
    private const string QuestId = "midgard-mystic-epic-40-the-three-sisters";
    private const string Anrid = "ff2858f4-53c0-4134-9cbf-89265f1cd764";
    private const string Jodis = "2f8ce216-15a7-4683-bb9c-78abdcd08c75";
    private const string Edonia = "bbc6f10e-e829-40b9-8858-90e0fc831721";
    private const string Coplin = "epic-midgard-coplin-alfevson";
    private const string Noma = "5883f65b-00cb-41fb-881c-83ea06b08981";
    private const string Arnfinn = "d2482862-ac01-45b5-9d9c-69ba37f5659b";
    private const string Hilt = "myst40hilt";
    private const string Drawings = "myst40drawings";
    private const string Book = "myst40book";
    private const string Pommel = "myst40pommel";
    private const string Blade = "myst40blade";
    private const string Sword = "myst40sword";

    [Fact]
    public void PreservesIdentityEligibilityOfferAndNextChapter()
    {
        QuestDirectorDefinition definition = Load();

        Assert.Equal(QuestId, definition.Id);
        Assert.Equal("Epic - The Three Sisters", definition.Name);
        Assert.Equal(6, definition.Version);
        Assert.Equal(40, definition.MinLevel);
        Assert.Equal(50, definition.MaxLevel);
        Assert.Equal(1, definition.RepeatLimit);
        Assert.Equal(Anrid, definition.StartNpcId);
        Assert.Equal("midgard-mystic-epic-43-saving-the-clan-i", definition.NextQuestId);
        Assert.Contains(definition.Eligibility, condition => condition.Type == "realm" && condition.Value == "Midgard");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "class-any" && condition.Value == "29, 27, 30");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "quest-completed" && condition.Value == "midgard-mystic-epic-30-forgotten-journey");
        Assert.Single(definition.OfferNpcs, offer => offer.NpcId == Anrid && string.IsNullOrWhiteSpace(offer.ClassName));

        QuestDirectorDefinition next = QuestDirectorXmlLoader.LoadFile(PathFor("midgard-mystic-epic-43-saving-the-clan-i.quest.xml"));
        Assert.Equal(Anrid, next.StartNpcId);
        Assert.Equal(43, next.MinLevel);
        Assert.Contains(next.Eligibility, condition => condition.Type == "quest-completed" && condition.Value == QuestId);
    }

    [Fact]
    public void UsesNameMatchedAlternativeCombatObjectivesAndVerifiedUniqueNoma()
    {
        QuestDirectorDefinition definition = Load();

        QuestDirectorStep drawings = definition.Steps.Single(step => step.Id == "05-drawings");
        Assert.Equal(1, drawings.RequiredObjectives);
        Assert.Equal(new[] { "wyvern", "frost giant", "ice creature" }, drawings.Objectives.Select(objective => objective.Target));
        Assert.All(drawings.Objectives, objective =>
        {
            Assert.Equal("kill", objective.Type);
            Assert.Equal("name", objective.Match);
            Assert.Equal(1, objective.Count);
        });

        QuestDirectorObjective shaman = Assert.Single(definition.Steps.Single(step => step.Id == "02-hilt").Objectives);
        Assert.Equal("werewolf shaman", shaman.Target);
        Assert.Equal("name", shaman.Match);

        QuestDirectorObjective spineRipper = Assert.Single(definition.Steps.Single(step => step.Id == "06-book").Objectives);
        Assert.Equal("bone-eater spine-ripper", spineRipper.Target);
        Assert.Equal("name", spineRipper.Match);

        QuestDirectorObjective noma = Assert.Single(definition.Steps.Single(step => step.Id == "09-noma").Objectives);
        Assert.Equal(Noma, noma.Target);
        Assert.Equal("id", noma.Match);
        Assert.DoesNotContain(definition.Steps.SelectMany(step => step.Objectives), objective =>
            objective.Type == "kill" && objective.Match == "id" && objective.Target.Length == 36);
    }

    [Theory]
    [InlineData("wyvern")]
    [InlineData("frost giant")]
    [InlineData("ice creature")]
    public void EachArchiveSupportedDrawingTargetAdvancesTheSharedRoute(string target)
    {
        QuestDirectorRuntimeState runtime = ReachDrawingStep();

        QuestDirectorProgressResult result = runtime.ApplyObjectiveSignal(new("kill", TargetName: target));

        Assert.True(result.Matched);
        Assert.True(result.StepCompleted);
        Assert.Contains(result.Actions, action => action.Type == "give-item" && action.Value == Drawings && action.Amount == 1);
        Assert.Equal("06-book", runtime.CurrentStepId);
    }

    [Fact]
    public void PreservesPommelAcquisitionAndConsumesEachDeliveryOnce()
    {
        QuestDirectorDefinition definition = Load();
        string[] questItems = { Hilt, Drawings, Book, Pommel, Blade, Sword };

        Assert.Single(definition.Items,
            item => item.Id == Pommel && item.Name == "Sword Pommel of the Sisters" && item.Model == 504);
        Assert.Equal(questItems.OrderBy(item => item), definition.OnAbandon
            .Where(action => action.Type == "remove-item")
            .Select(action => action.Value)
            .OrderBy(item => item));

        Assert.Single(definition.Steps.Single(step => step.Id == "02-hilt").OnComplete,
            action => action.Type == "give-item" && action.Value == Hilt);
        Assert.Single(definition.Steps.Single(step => step.Id == "03-jodis").OnComplete,
            action => action.Type == "give-item" && action.Value == Hilt);
        Assert.Single(definition.Steps.Single(step => step.Id == "08-coplin").OnComplete,
            action => action.Type == "give-item" && action.Value == Pommel);
        Assert.Single(definition.Steps.Single(step => step.Id == "09-noma").OnComplete,
            action => action.Type == "give-item" && action.Value == Blade);
        Assert.Single(definition.Steps.Single(step => step.Id == "11-arnfinn").OnComplete,
            action => action.Type == "give-item" && action.Value == Sword);

        Assert.Equal(2, definition.Steps.SelectMany(step => step.Objectives)
            .Count(objective => objective.Type == "deliver-item" && objective.ItemId == Hilt));
        Assert.Equal(1, definition.Steps.SelectMany(step => step.Objectives)
            .Count(objective => objective.Type == "deliver-item" && objective.ItemId == Pommel));
        Assert.Equal(1, definition.Steps.SelectMany(step => step.Objectives)
            .Count(objective => objective.Type == "deliver-item" && objective.ItemId == Blade));
        Assert.Equal(1, definition.Steps.SelectMany(step => step.Objectives)
            .Count(objective => objective.Type == "deliver-item" && objective.ItemId == Sword));
        Assert.Equal(2, definition.Steps.SelectMany(step => step.Objectives)
            .Count(objective => objective.Type == "deliver-item" && objective.ItemId == Drawings));
        Assert.Equal(2, definition.Steps.SelectMany(step => step.Objectives)
            .Count(objective => objective.Type == "deliver-item" && objective.ItemId == Book));
        Assert.DoesNotContain(definition.Steps.SelectMany(step => step.OnComplete), action =>
            action.Type == "remove-item" && questItems.Contains(action.Value, StringComparer.OrdinalIgnoreCase));
    }

    [Fact]
    public void CompletesTheCanonicalRouteInOrderAndReachesRewardChoice()
    {
        QuestDirectorRuntimeState runtime = new(Load());

        Assert.Equal("00-anrid", runtime.CurrentStepId);
        Assert.Equal("01-jodis", runtime.ApplyObjectiveSignal(new("interact-npc", Anrid)).CurrentStepId);
        Assert.Equal("02-hilt", runtime.ApplyObjectiveSignal(new("interact-npc", Jodis)).CurrentStepId);
        Assert.Equal("03-jodis", runtime.ApplyObjectiveSignal(new("kill", TargetName: "werewolf shaman")).CurrentStepId);
        Assert.Equal("04-edonia", runtime.ApplyObjectiveSignal(new("deliver-item", Jodis, ItemId: Hilt)).CurrentStepId);
        Assert.Equal("05-drawings", runtime.ApplyObjectiveSignal(new("interact-npc", Edonia)).CurrentStepId);
        Assert.Equal("06-book", runtime.ApplyObjectiveSignal(new("kill", TargetName: "frost giant")).CurrentStepId);
        Assert.Equal("07-edonia", runtime.ApplyObjectiveSignal(new("kill", TargetName: "bone-eater spine-ripper")).CurrentStepId);
        Assert.False(runtime.ApplyObjectiveSignal(new("deliver-item", Edonia, ItemId: Drawings)).StepCompleted);
        Assert.Equal("08-coplin", runtime.ApplyObjectiveSignal(new("deliver-item", Edonia, ItemId: Book)).CurrentStepId);
        Assert.False(runtime.ApplyObjectiveSignal(new("deliver-item", Coplin, ItemId: Drawings)).StepCompleted);
        Assert.Equal("09-noma", runtime.ApplyObjectiveSignal(new("deliver-item", Coplin, ItemId: Book)).CurrentStepId);
        Assert.Equal("10-anrid-forge", runtime.ApplyObjectiveSignal(new("kill", Noma)).CurrentStepId);
        Assert.Equal("11-arnfinn", runtime.ApplyObjectiveSignal(new("interact-npc", Anrid)).CurrentStepId);
        Assert.False(runtime.ApplyObjectiveSignal(new("deliver-item", Arnfinn, ItemId: Hilt)).StepCompleted);
        Assert.False(runtime.ApplyObjectiveSignal(new("deliver-item", Arnfinn, ItemId: Pommel)).StepCompleted);
        Assert.Equal("12-anrid", runtime.ApplyObjectiveSignal(new("deliver-item", Arnfinn, ItemId: Blade)).CurrentStepId);

        QuestDirectorProgressResult completion = runtime.ApplyObjectiveSignal(new("deliver-item", Anrid, ItemId: Sword));
        Assert.False(completion.QuestCompleted);
        Assert.Contains(completion.Actions, action => action.Type == "complete-quest");
        Assert.Equal(QuestDirectorRuntimeStatus.AwaitingRewardChoice, runtime.Status);
    }

    [Fact]
    public void PreservesEightLiveClassMappedRewardsAndNoTechnicalPlayerText()
    {
        QuestDirectorDefinition definition = Load();

        Assert.Equal(455300073, definition.Rewards.Experience);
        Assert.Equal(0, definition.Rewards.Money);
        Assert.Equal(0, definition.Rewards.RealmPoints);
        Assert.Equal(0, definition.Rewards.BountyPoints);
        Assert.Equal(8, definition.Rewards.Items.Count);
        Assert.Equal(2, definition.Rewards.Items.Count(item => item.ClassName == "29"));
        Assert.Equal(3, definition.Rewards.Items.Count(item => item.ClassName == "27"));
        Assert.Equal(3, definition.Rewards.Items.Count(item => item.ClassName == "30"));
        Assert.DoesNotContain(definition.Rewards.Items, item => item.ItemId == "myst40spirit-summoning");

        XDocument xml = XDocument.Load(PathFor(QuestFile));
        Assert.DoesNotContain(QuestDirectorEpicStructureValidator.Validate(xml.Root!),
            issue => issue.Severity == QuestDirectorStructureSeverity.Error);
        string[] spokenNames = { "say", "say-to-player", "dialogue", "prompt", "response" };
        XElement[] spoken = xml.Descendants().Where(element => spokenNames.Contains(element.Name.LocalName)).ToArray();
        Assert.All(spoken, element => Assert.True(element.Value.Trim().Length >= 400,
            $"Dialogue at line {((System.Xml.IXmlLineInfo)element).LineNumber} was too short."));
        Assert.Empty(xml.Descendants("whisper-npc"));
        Assert.Empty(xml.Descendants("dialog_choice_to_npc"));

        foreach (XElement text in xml.Root!.DescendantsAndSelf().Where(element =>
                     element.Name.LocalName is "title" or "description" or "goal" or "summary" or "story" or "message" or "complete-quest"))
        {
            Assert.DoesNotContain('[', text.Value);
            Assert.DoesNotContain(']', text.Value);
            Assert.DoesNotMatch(new Regex(@"\b(uuid|database|xml|quest director|whisper-npc|coordinate|region id|template id|mob id|npc id)\b", RegexOptions.IgnoreCase), text.Value);
        }

        Assert.Contains("Yggdra Forest", xml.Root!.Value, StringComparison.Ordinal);
        Assert.Contains("Odin's Gate", xml.Root!.Value, StringComparison.Ordinal);
        Assert.Contains("Myrkwood Forest", xml.Root!.Value, StringComparison.Ordinal);
        Assert.DoesNotContain("Iset Kjempe Pass", xml.Root!.Value, StringComparison.Ordinal);
        Assert.DoesNotContain("Spindelhalla", xml.Root!.Value, StringComparison.Ordinal);
    }

    private static QuestDirectorRuntimeState ReachDrawingStep()
    {
        QuestDirectorRuntimeState runtime = new(Load());
        Assert.Equal("01-jodis", runtime.ApplyObjectiveSignal(new("interact-npc", Anrid)).CurrentStepId);
        Assert.Equal("02-hilt", runtime.ApplyObjectiveSignal(new("interact-npc", Jodis)).CurrentStepId);
        Assert.Equal("03-jodis", runtime.ApplyObjectiveSignal(new("kill", TargetName: "werewolf shaman")).CurrentStepId);
        Assert.Equal("04-edonia", runtime.ApplyObjectiveSignal(new("deliver-item", Jodis, ItemId: Hilt)).CurrentStepId);
        Assert.Equal("05-drawings", runtime.ApplyObjectiveSignal(new("interact-npc", Edonia)).CurrentStepId);
        return runtime;
    }

    private static QuestDirectorDefinition Load() => QuestDirectorXmlLoader.LoadFile(PathFor(QuestFile));

    private static string PathFor(string fileName)
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName,
                   "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "midgard", fileName)))
            directory = directory.Parent;

        Assert.NotNull(directory);
        return Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "midgard", fileName);
    }
}
