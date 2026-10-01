using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Blackthorn.GS.QuestDirector;

namespace Blackthorn.UnitTests;

public sealed class ArcOfAgesQuestTests
{
    private const string QuestId = "albion-academy-epic-40-arc-of-ages";
    private const string Vismer = "4e4bf2e9-896a-49c8-a530-1f16e8604908";
    private const string MinstrelTrainer = "9fb00784-644e-4773-924d-be327e04bdb7";
    private const string SorcererTrainer = "e0a4ea3f-d279-47ee-becf-d4e0db87256a";
    private const string WizardTrainer = "78ca1b9f-e4af-4ad9-a998-f7bc0983b78b";
    private const string Nimue = "99992215";
    private const string ForgottenEmperor = "b692c138-9d49-4596-aede-4911fd9988c7";
    private const string Scroll = "albion_academy_epic_40_vismers_scroll";
    private const string Staff = "albion_academy_epic_40_staff_of_enlightenment";
    private const string Tome = "albion_academy_epic_40_tome_of_summoning";

    private static string QuestPath
    {
        get
        {
            DirectoryInfo? directory = new(AppContext.BaseDirectory);
            while (directory != null && !File.Exists(Path.Combine(directory.FullName,
                       "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion",
                       "albion-academy-epic-40-arc-of-ages.quest.xml")))
                directory = directory.Parent;
            return directory == null
                ? throw new DirectoryNotFoundException("Arc of Ages quest file was not found.")
                : Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion",
                    "albion-academy-epic-40-arc-of-ages.quest.xml");
        }
    }

    private static QuestDirectorDefinition Load() => QuestDirectorXmlLoader.LoadFile(QuestPath);

    [Fact]
    public void IdentityEligibilityAndNextQuestRemainBoundToTheAcademyChapter()
    {
        QuestDirectorDefinition definition = Load();

        Assert.Equal(QuestId, definition.Id);
        Assert.Equal("Epic - Arc of Ages", definition.Name);
        Assert.Equal(7, definition.Version);
        Assert.Equal(40, definition.MinLevel);
        Assert.Equal(50, definition.MaxLevel);
        Assert.Equal(1, definition.RepeatLimit);
        Assert.Equal(Vismer, definition.StartNpcId);
        Assert.Equal("albion-academy-epic-43-symbol-of-the-broken-i", definition.NextQuestId);
        Assert.Contains(definition.Eligibility, condition => condition.Type == "realm" && condition.Value == "Albion");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "class-any" && condition.Value == "4, 8, 7");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "quest-completed" && condition.Value == "albion-academy-epic-30-legione-perso");
    }

    [Fact]
    public void OfferNpcsUseTheVerifiedClassTrainerRows()
    {
        QuestDirectorDefinition definition = Load();
        Dictionary<string, string> offers = definition.OfferNpcs.ToDictionary(offer => offer.ClassName, offer => offer.NpcId);

        Assert.Equal(3, offers.Count);
        Assert.Equal(MinstrelTrainer, offers["4"]);
        Assert.Equal(SorcererTrainer, offers["8"]);
        Assert.Equal(WizardTrainer, offers["7"]);
        Assert.Equal(MinstrelTrainer, definition.Steps.Single(step => step.Id == "00-trainer-minstrel").Objectives.Single().Target);
        Assert.Equal(SorcererTrainer, definition.Steps.Single(step => step.Id == "00-trainer-sorcerer").Objectives.Single().Target);
        Assert.Equal(WizardTrainer, definition.Steps.Single(step => step.Id == "00-trainer-wizard").Objectives.Single().Target);
        Assert.Contains("Master Dubri", definition.Steps.Single(step => step.Id == "00-trainer-minstrel").Goal);
        Assert.Contains("Magess Cormac", definition.Steps.Single(step => step.Id == "00-trainer-sorcerer").Goal);
        Assert.Contains("Master Grundelth", definition.Steps.Single(step => step.Id == "00-trainer-wizard").Goal);
    }

    [Theory]
    [InlineData("4", "00-trainer-minstrel", MinstrelTrainer)]
    [InlineData("8", "00-trainer-sorcerer", SorcererTrainer)]
    [InlineData("7", "00-trainer-wizard", WizardTrainer)]
    public void CorrectClassEntersItsTrainerBranchThenContinuesToSharedVismer(string classId, string trainerStepId, string trainerNpcId)
    {
        QuestDirectorDefinition definition = Load();
        QuestDirectorRuntimeState runtime = new(definition,
            conditionEvaluator: condition => condition.Type == "class" && condition.Value == classId);

        Assert.Equal(trainerStepId, runtime.CurrentStepId);
        Assert.False(runtime.ApplyObjectiveSignal(new("interact-npc", "wrong-trainer")).Matched);

        QuestDirectorProgressResult trainer = runtime.ApplyObjectiveSignal(new("interact-npc", trainerNpcId));
        Assert.True(trainer.StepCompleted);
        Assert.Equal("00-vismer", runtime.CurrentStepId);

        QuestDirectorProgressResult vismer = runtime.ApplyObjectiveSignal(new("interact-npc", Vismer));
        Assert.True(vismer.StepCompleted);
        Assert.Equal("01-nimue", runtime.CurrentStepId);
    }

    [Fact]
    public void ObjectiveOrderAndPersistedFieldStepsRemainStable()
    {
        QuestDirectorDefinition definition = Load();
        Assert.Equal(
            new[]
            {
                "00-trainer-minstrel", "00-trainer-sorcerer", "00-trainer-wizard", "00-vismer",
                "01-nimue", "02-emperor", "03-awaken-staff", "04-lethantis", "05-forest-sauvage",
                "04-arc", "05-survive", "06-vismer"
            },
            definition.Steps.Select(step => step.Id));

        QuestDirectorObjective kill = definition.Steps.Single(step => step.Id == "02-emperor").Objectives.Single();
        Assert.Equal("kill", kill.Type);
        Assert.Equal(ForgottenEmperor, kill.Target);
        Assert.Equal("id", kill.Match);

        Assert.Equal(Nimue, definition.Steps.Single(step => step.Id == "01-nimue").Objectives.Single().Target);
        Assert.Equal(Vismer, definition.Steps.Single(step => step.Id == "06-vismer").Objectives.Single().Target);
        Assert.All(new[] { "04-lethantis", "05-forest-sauvage", "04-arc" }, stepId =>
            Assert.Contains(definition.Steps.Single(step => step.Id == stepId).Objectives,
                objective => objective.Type == "enter-area" && objective.AreaId.StartsWith("description:", StringComparison.Ordinal)));
    }

    [Fact]
    public void ItemsHaveAcquisitionDeliveryAndAbandonmentLifecycle()
    {
        QuestDirectorDefinition definition = Load();
        QuestDirectorStep vismerStep = definition.Steps.Single(step => step.Id == "00-vismer");
        QuestDirectorStep nimueStep = definition.Steps.Single(step => step.Id == "01-nimue");
        QuestDirectorStep emperorStep = definition.Steps.Single(step => step.Id == "02-emperor");
        QuestDirectorStep ritualStep = definition.Steps.Single(step => step.Id == "05-survive");
        QuestDirectorStep completionStep = definition.Steps.Single(step => step.Id == "06-vismer");

        Assert.Contains(vismerStep.OnComplete, action => action.Type == "give-item" && action.Value == Scroll);
        Assert.Contains(nimueStep.OnComplete, action => action.Type == "remove-item" && action.Value == Scroll);
        Assert.Contains(emperorStep.OnComplete, action => action.Type == "give-item" && action.Value == Staff);
        Assert.Contains(ritualStep.OnComplete, action => action.Type == "remove-item" && action.Value == Staff);
        Assert.Contains(ritualStep.OnComplete, action => action.Type == "give-item" && action.Value == Tome);
        Assert.Contains(completionStep.OnComplete, action => action.Type == "remove-item" && action.Value == Tome);
        Assert.Contains(definition.OnAbandon, action => action.Type == "remove-item" && action.Value == Scroll);
        Assert.Contains(definition.OnAbandon, action => action.Type == "remove-item" && action.Value == Staff);
        Assert.Contains(definition.OnAbandon, action => action.Type == "remove-item" && action.Value == Tome);
    }

    [Fact]
    public void RewardsPreserveTheEightClassChoicesAndTheRitualTransition()
    {
        QuestDirectorDefinition definition = Load();
        Assert.Equal(190245590, definition.Rewards.Experience);
        Assert.Equal(0, definition.Rewards.Money);
        Assert.Equal(0, definition.Rewards.RealmPoints);
        Assert.Equal(0, definition.Rewards.BountyPoints);
        Assert.Equal(8, definition.Rewards.Items.Count);
        Assert.Equal(2, definition.Rewards.Items.Count(item => item.ClassName == "4"));
        Assert.Equal(3, definition.Rewards.Items.Count(item => item.ClassName == "8"));
        Assert.Equal(3, definition.Rewards.Items.Count(item => item.ClassName == "7"));
        Assert.All(definition.Rewards.Items, item => Assert.True(item.Choice));
        Assert.Contains(definition.Items, item => item.Id == "albion_academy_epic_40_deathtale" && item.TemplateId == "dbe_435536");
        Assert.Contains(definition.Items, item => item.Id == Staff && item.TemplateId == "Tribunus_Staff_of_the_Damned");
        Assert.Contains(definition.Steps.Single(step => step.Id == "05-survive").OnComplete,
            action => action.Type == "play-effect" && action.Value == "7011");
    }

    [Fact]
    public void PlayerFacingTextHasNoCoordinatesTechnicalMarkupOrShortDialogue()
    {
        XElement quest = XDocument.Load(QuestPath).Root!;
        string[] playerTextElements = { "summary", "story", "title", "description", "goal", "message", "complete-quest", "say", "say-to-player" };
        IEnumerable<XElement> playerText = quest.Descendants().Where(element => playerTextElements.Contains(element.Name.LocalName));

        Assert.All(playerText, element =>
        {
            Assert.DoesNotContain("[", element.Value);
            Assert.DoesNotContain("]", element.Value);
            Assert.DoesNotContain("npcId", element.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("QuestDirector", element.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotMatch(@"\b\d{4,6}\s*,\s*\d{4,6}\b", element.Value);
        });
        Assert.All(quest.Descendants().Where(element => element.Name.LocalName is "say" or "say-to-player"),
            element => Assert.True(element.Value.Trim().Length >= 400, $"Short dialogue in {element.Name.LocalName}."));
    }
}
