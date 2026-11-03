using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Blackthorn.GS.QuestDirector;

namespace Blackthorn.UnitTests;

public sealed class SymbolOfTheBrokenIiQuestTests
{
    private const string QuestId = "albion-academy-epic-45-symbol-of-the-broken-ii";
    private const string Dubri = "9fb00784-644e-4773-924d-be327e04bdb7";
    private const string Cormac = "e0a4ea3f-d279-47ee-becf-d4e0db87256a";
    private const string Grundelth = "78ca1b9f-e4af-4ad9-a998-f7bc0983b78b";
    private const string Alain = "85b3468b-5b92-4c69-80fa-790bf0ae3d22";
    private const string Dathmul = "60a6b1e0-1725-42fd-8ba4-9798972d1e0a";
    private const string Uther = "a59da764-aee8-4ca4-bf52-930a8b9547e3";
    private const string DathmulDust = "albion_academy_epic_45_dathmul_dust";

    private static string QuestPath
    {
        get
        {
            DirectoryInfo? directory = new(AppContext.BaseDirectory);
            while (directory != null && !File.Exists(Path.Combine(directory.FullName,
                       "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion",
                       "albion-academy-epic-45-symbol-of-the-broken-ii.quest.xml")))
                directory = directory.Parent;
            return directory == null
                ? throw new DirectoryNotFoundException("Symbol of the Broken II quest file was not found.")
                : Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion",
                    "albion-academy-epic-45-symbol-of-the-broken-ii.quest.xml");
        }
    }

    private static QuestDirectorDefinition Load() => QuestDirectorXmlLoader.LoadFile(QuestPath);

    [Fact]
    public void IdentityEligibilityAndClassOffersRemainBoundToTheArchiveChapter()
    {
        QuestDirectorDefinition definition = Load();
        Dictionary<string, string> offers = definition.OfferNpcs.ToDictionary(offer => offer.ClassName, offer => offer.NpcId);

        Assert.Equal(QuestId, definition.Id);
        Assert.Equal("Epic - Symbol of the Broken (Level 45)", definition.Name);
        Assert.Equal(3, definition.Version);
        Assert.Equal(45, definition.MinLevel);
        Assert.Equal(50, definition.MaxLevel);
        Assert.Equal(1, definition.RepeatLimit);
        Assert.Equal(Cormac, definition.StartNpcId);
        Assert.Equal("albion-academy-epic-48-symbol-of-the-broken-iii", definition.NextQuestId);
        Assert.Contains(definition.Eligibility, condition => condition.Type == "realm" && condition.Value == "Albion");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "class-any" && condition.Value == "4, 8, 7");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "quest-completed" && condition.Value == "albion-academy-epic-43-symbol-of-the-broken-i");
        Assert.Equal(Dubri, offers["4"]);
        Assert.Equal(Cormac, offers["8"]);
        Assert.Equal(Grundelth, offers["7"]);
    }

    [Theory]
    [InlineData("4", "00-trainer-minstrel", "04-trainer-minstrel", Dubri)]
    [InlineData("8", "00-trainer-sorcerer", "04-trainer-sorcerer", Cormac)]
    [InlineData("7", "00-trainer-wizard", "04-trainer-wizard", Grundelth)]
    public void EachClassUsesItsOwnTrainerAtTheOpeningAndReturn(string classId, string openingStepId, string returnStepId, string trainerId)
    {
        QuestDirectorDefinition definition = Load();
        QuestDirectorRuntimeState runtime = NewRuntime(definition, classId);

        Assert.Equal(openingStepId, runtime.CurrentStepId);
        Assert.False(runtime.ApplyObjectiveSignal(new("interact-npc", "wrong-trainer")).Matched);
        Assert.Equal(openingStepId, runtime.CurrentStepId);

        QuestDirectorProgressResult opening = runtime.ApplyObjectiveSignal(new("interact-npc", trainerId));
        Assert.True(opening.StepCompleted);
        Assert.Equal("01-dathmul", runtime.CurrentStepId);

        QuestDirectorProgressResult dathmul = runtime.ApplyObjectiveSignal(new("kill", Dathmul));
        Assert.True(dathmul.StepCompleted);
        Assert.Equal("02-alain", runtime.CurrentStepId);
        Assert.Contains(dathmul.Actions, action => action.Type == "give-item" && action.Value == DathmulDust && action.Amount == 1);

        QuestDirectorProgressResult alain = runtime.ApplyObjectiveSignal(new("deliver-item", Alain, DathmulDust));
        Assert.True(alain.StepCompleted);
        Assert.Equal("03-uther", runtime.CurrentStepId);
        Assert.DoesNotContain(alain.Actions, action => action.Type == "give-item");

        QuestDirectorProgressResult uther = runtime.ApplyObjectiveSignal(new("kill", Uther));
        Assert.True(uther.StepCompleted);
        Assert.Equal(returnStepId, runtime.CurrentStepId);
        Assert.DoesNotContain(uther.Actions, action => action.Type == "remove-item");

        Assert.False(runtime.ApplyObjectiveSignal(new("interact-npc", "4e4bf2e9-896a-49c8-a530-1f16e8604908")).Matched);
        QuestDirectorProgressResult finish = runtime.ApplyObjectiveSignal(new("interact-npc", trainerId));
        Assert.True(finish.StepCompleted);
        Assert.Equal(QuestDirectorRuntimeStatus.AwaitingRewardChoice, runtime.Status);
    }

    [Fact]
    public void ObjectivesUseUniqueMobIdsAndTheDeliveryConsumesOnlyTheDeliveredItem()
    {
        QuestDirectorDefinition definition = Load();
        QuestDirectorStep alain = definition.Steps.Single(step => step.Id == "02-alain");
        QuestDirectorStep dathmul = definition.Steps.Single(step => step.Id == "01-dathmul");
        QuestDirectorStep uther = definition.Steps.Single(step => step.Id == "03-uther");

        Assert.Equal(Dathmul, dathmul.Objectives.Single().Target);
        Assert.Equal("id", dathmul.Objectives.Single().Match);
        Assert.Equal(Uther, uther.Objectives.Single().Target);
        Assert.Equal("id", uther.Objectives.Single().Match);
        Assert.Equal("deliver-item", alain.Objectives.Single().Type);
        Assert.Equal(Alain, alain.Objectives.Single().Target);
        Assert.Equal(DathmulDust, alain.Objectives.Single().ItemId);
        Assert.DoesNotContain(alain.OnComplete, action => action.Type == "remove-item" && action.Value == DathmulDust);
        Assert.DoesNotContain(uther.OnComplete, action => action.Type == "remove-item");
        Assert.Single(definition.OnAbandon, action => action.Type == "remove-item" && action.Value == DathmulDust);
        Assert.DoesNotContain(definition.Items, item => item.Id == "albion_academy_epic_45_dust_of_a_hollowman");
        Assert.DoesNotContain(definition.Steps.SelectMany(step => step.OnComplete), action => action.Value == "albion_academy_epic_45_dust_of_a_hollowman");
    }

    [Fact]
    public void RewardsPreserveArchiveStatsAndNextQuestContract()
    {
        QuestDirectorDefinition definition = Load();

        Assert.Equal(1970786560, definition.Rewards.Experience);
        Assert.Equal(0, definition.Rewards.Money);
        Assert.Equal(0, definition.Rewards.RealmPoints);
        Assert.Equal(0, definition.Rewards.BountyPoints);
        Assert.Equal(3, definition.Rewards.Items.Count);
        Assert.Equal("4", definition.Rewards.Items.Single(item => item.ItemId.Contains("cape_of_coruscating", StringComparison.Ordinal)).ClassName);
        Assert.Equal("8", definition.Rewards.Items.Single(item => item.ItemId.Contains("mental_acuity", StringComparison.Ordinal)).ClassName);
        Assert.Equal("7", definition.Rewards.Items.Single(item => item.ItemId.Contains("bernors", StringComparison.Ordinal)).ClassName);

        QuestDirectorItemStats minstrel = LoadItem(definition, "albion_academy_epic_45_cape_of_coruscating_harmony").Stats!;
        QuestDirectorItemStats sorcerer = LoadItem(definition, "albion_academy_epic_45_cloak_of_mental_acuity").Stats!;
        QuestDirectorItemStats wizard = LoadItem(definition, "albion_academy_epic_45_bernors_well_used_cloak").Stats!;
        Assert.Equal("Glimmering_Mantle", LoadItem(definition, "albion_academy_epic_45_cape_of_coruscating_harmony").TemplateId);
        Assert.Equal(47, minstrel.Level);
        Assert.Equal(28, minstrel.BonusLevel);
        Assert.Equal("4", minstrel.AllowedClasses);
        Assert.Null(sorcerer.BonusLevel);
        Assert.Equal("8", sorcerer.AllowedClasses);
        Assert.Equal(28, wizard.BonusLevel);
        Assert.Equal(196, wizard.Bonus4Type);
        Assert.Equal("7", wizard.AllowedClasses);
    }

    [Fact]
    public void PlayerFacingTextHasNoTechnicalMarkupCoordinatesOrShortDialogue()
    {
        XElement quest = XDocument.Load(QuestPath).Root!;
        string[] playerTextElements = { "summary", "story", "title", "description", "goal", "message", "complete-quest", "say", "say-to-player", "prompt", "response" };
        IEnumerable<XElement> playerText = quest.Descendants().Where(element => playerTextElements.Contains(element.Name.LocalName));

        Assert.All(playerText, element =>
        {
            Assert.DoesNotContain("[", element.Value);
            Assert.DoesNotContain("]", element.Value);
            Assert.DoesNotContain("npcId", element.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("QuestDirector", element.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotMatch(@"\b\d{4,6}\s*,\s*\d{4,6}\b", element.Value);
        });
        Assert.All(quest.Descendants().Where(element => element.Name.LocalName is "say" or "say-to-player" or "prompt" or "response"),
            element => Assert.True(element.Value.Trim().Length >= 400, $"Short dialogue in {element.Name.LocalName}."));
    }

    private static QuestDirectorItemDefinition LoadItem(QuestDirectorDefinition definition, string itemId) =>
        definition.Items.Single(item => item.Id == itemId);

    private static QuestDirectorRuntimeState NewRuntime(QuestDirectorDefinition definition, string classId) =>
        new(definition, conditionEvaluator: condition => condition.Type == "class" && condition.Value == classId);
}
