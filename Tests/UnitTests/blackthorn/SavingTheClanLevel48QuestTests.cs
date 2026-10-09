using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Blackthorn.GS.QuestDirector;

namespace Blackthorn.UnitTests;

public sealed class SavingTheClanLevel48QuestTests
{
    private const string QuestFile = "midgard-mystic-epic-48-saving-the-clan-iii.quest.xml";
    private const string QuestId = "midgard-mystic-epic-48-saving-the-clan-iii";
    private const string PreviousQuestId = "midgard-mystic-epic-45-saving-the-clan-ii";
    private const string NextQuestId = "midgard-mystic-epic-50-saving-the-clan-iv";
    private const string Danica = "epic-midgard-mystic-danica";
    private const string Arnfinn = "d2482862-ac01-45b5-9d9c-69ba37f5659b";
    private const string Aud = "d0677f9f-979c-40ad-9297-e74215837cd3";
    private const string Serk = "d825f70a-a2ca-4dc6-9e98-bd5baa4850d6";
    private const string Jango = "100005160";
    private const string Poison = "myst48poison";
    private const string Totem = "myst48totem";
    private const string Cure = "myst48cure";
    private const string Map = "myst48map";

    [Fact]
    public void PreservesIdentityEligibilityOfferAndNextChapter()
    {
        QuestDirectorDefinition definition = LoadDefinition();

        Assert.Equal(QuestId, definition.Id);
        Assert.Equal("Epic - Saving the Clan (Level 48)", definition.Name);
        Assert.Equal(5, definition.Version);
        Assert.Equal(48, definition.MinLevel);
        Assert.Equal(50, definition.MaxLevel);
        Assert.Equal(1, definition.RepeatLimit);
        Assert.Equal(Danica, definition.StartNpcId);
        Assert.Equal(NextQuestId, definition.NextQuestId);
        Assert.Contains(definition.Eligibility, condition => condition.Type == "realm" && condition.Value == "Midgard");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "class-any" && condition.Value == "29, 27, 30");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "quest-completed" && condition.Value == PreviousQuestId);
        Assert.Equal(new[] { (NpcId: Danica, ClassName: "") }, definition.OfferNpcs.Select(offer => (offer.NpcId, offer.ClassName)));
    }

    [Fact]
    public void KeepsTheArchiveOrderAndUsesTheSingleJangoEncounterStep()
    {
        QuestDirectorDefinition definition = LoadDefinition();

        Assert.Equal(
            new[] { "00-danica", "01-arnfinn", "02-serk", "03-aud", "04-arnfinn", "05-danica", "06-danica-totem", "07-jango", "08-map" },
            definition.Steps.Select(step => step.Id));

        Assert.DoesNotContain(definition.Steps, step => step.Id == "07-followers");

        QuestDirectorObjective serk = Assert.Single(definition.Steps.Single(step => step.Id == "02-serk").Objectives);
        Assert.Equal("kill", serk.Type);
        Assert.Equal(Serk, serk.Target);
        Assert.Equal("id", serk.Match);

        QuestDirectorStep jangoStep = definition.Steps.Single(step => step.Id == "07-jango");
        Assert.Contains("night", jangoStep.Description, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("5k/60k", jangoStep.Description, StringComparison.Ordinal);
        Assert.Contains("first four followers", jangoStep.Description, StringComparison.Ordinal);
        Assert.Contains("two more followers", jangoStep.Description, StringComparison.Ordinal);
        QuestDirectorObjective jango = Assert.Single(jangoStep.Objectives);
        Assert.Equal("kill", jango.Type);
        Assert.Equal(Jango, jango.Target);
        Assert.Equal("id", jango.Match);
    }

    [Fact]
    public void DanicaOpensTheChapterAndSendsThePlayerToArnfinn()
    {
        QuestDirectorDefinition definition = LoadDefinition();
        QuestDirectorStep opening = definition.Steps.Single(step => step.Id == "00-danica");
        QuestDirectorObjective objective = Assert.Single(opening.Objectives);
        Assert.Equal("interact-npc", objective.Type);
        Assert.Equal(Danica, objective.Target);

        var interaction = Assert.Single(opening.NpcBehaviors.Single().Events, eventDefinition => eventDefinition.Type == Blackthorn.GS.NpcDirector.NpcDirectorEventType.Interact);
        var response = Assert.Single(interaction.Actions, action => action.Type == Blackthorn.GS.NpcDirector.NpcDirectorActionType.SayToPlayer);
        Assert.True(response.Text.Length >= 400);
        Assert.Contains("Arnfinn", response.Text, StringComparison.Ordinal);
        Assert.Contains("Vasudheim", response.Text, StringComparison.Ordinal);
        Assert.Contains("Serk", response.Text, StringComparison.Ordinal);
        Assert.Contains("poison sac", response.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void ArnfinnExplainsSerkAndRequestsThePoisonSac()
    {
        QuestDirectorDefinition definition = LoadDefinition();
        QuestDirectorStep arnfinnStep = definition.Steps.Single(step => step.Id == "01-arnfinn");
        QuestDirectorObjective objective = Assert.Single(arnfinnStep.Objectives);
        Assert.Equal("interact-npc", objective.Type);
        Assert.Equal(Arnfinn, objective.Target);

        var interaction = Assert.Single(arnfinnStep.NpcBehaviors.Single().Events, eventDefinition => eventDefinition.Type == Blackthorn.GS.NpcDirector.NpcDirectorEventType.Interact);
        var response = Assert.Single(interaction.Actions, action => action.Type == Blackthorn.GS.NpcDirector.NpcDirectorActionType.SayToPlayer);
        Assert.True(response.Text.Length >= 400);
        Assert.Contains("Serk", response.Text, StringComparison.Ordinal);
        Assert.Contains("poison sac", response.Text, StringComparison.Ordinal);
        Assert.Contains("Aud", response.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void AudAndArnfinnRespondWhenTheyReceiveTheQuestItems()
    {
        QuestDirectorDefinition definition = LoadDefinition();

        QuestDirectorStep audStep = definition.Steps.Single(step => step.Id == "03-aud");
        var audResponse = Assert.Single(
            audStep.NpcBehaviors.Single(behavior => behavior.NpcId == Aud).Events,
            eventDefinition => eventDefinition.Type == Blackthorn.GS.NpcDirector.NpcDirectorEventType.ReceiveItem && eventDefinition.ItemId == Poison);
        var audDialogue = Assert.Single(audResponse.Actions, action => action.Type == Blackthorn.GS.NpcDirector.NpcDirectorActionType.SayToPlayer);
        Assert.True(audDialogue.Text.Length >= 400);
        Assert.Contains("Serk's poison sac", audDialogue.Text, StringComparison.Ordinal);
        Assert.Contains("Aud's Cure", audDialogue.Text, StringComparison.Ordinal);
        Assert.Contains("Arnfinn", audDialogue.Text, StringComparison.Ordinal);

        QuestDirectorStep arnfinnStep = definition.Steps.Single(step => step.Id == "04-arnfinn");
        var arnfinnResponse = Assert.Single(
            arnfinnStep.NpcBehaviors.Single(behavior => behavior.NpcId == Arnfinn).Events,
            eventDefinition => eventDefinition.Type == Blackthorn.GS.NpcDirector.NpcDirectorEventType.ReceiveItem && eventDefinition.ItemId == Cure);
        var arnfinnDialogue = Assert.Single(arnfinnResponse.Actions, action => action.Type == Blackthorn.GS.NpcDirector.NpcDirectorActionType.SayToPlayer);
        Assert.True(arnfinnDialogue.Text.Length >= 400);
        Assert.Contains("Aud's Cure", arnfinnDialogue.Text, StringComparison.Ordinal);
        Assert.Contains("Danica", arnfinnDialogue.Text, StringComparison.Ordinal);
        Assert.Contains("Cup-Engraved Totem", arnfinnDialogue.Text, StringComparison.Ordinal);

        QuestDirectorStep totemStep = definition.Steps.Single(step => step.Id == "06-danica-totem");
        var totemResponse = Assert.Single(
            totemStep.NpcBehaviors.Single(behavior => behavior.NpcId == Danica).Events,
            eventDefinition => eventDefinition.Type == Blackthorn.GS.NpcDirector.NpcDirectorEventType.ReceiveItem && eventDefinition.ItemId == Totem);
        var totemDialogue = Assert.Single(totemResponse.Actions, action => action.Type == Blackthorn.GS.NpcDirector.NpcDirectorActionType.SayToPlayer);
        Assert.True(totemDialogue.Text.Length >= 400);
        Assert.Contains("Cup-Engraved Totem", totemDialogue.Text, StringComparison.Ordinal);
        Assert.Contains("four followers", totemDialogue.Text, StringComparison.Ordinal);
        Assert.Contains("Jango", totemDialogue.Text, StringComparison.Ordinal);

        QuestDirectorStep mapStep = definition.Steps.Single(step => step.Id == "08-map");
        var mapResponse = Assert.Single(
            mapStep.NpcBehaviors.Single(behavior => behavior.NpcId == Danica).Events,
            eventDefinition => eventDefinition.Type == Blackthorn.GS.NpcDirector.NpcDirectorEventType.ReceiveItem && eventDefinition.ItemId == Map);
        var mapDialogue = Assert.Single(mapResponse.Actions, action => action.Type == Blackthorn.GS.NpcDirector.NpcDirectorActionType.SayToPlayer);
        Assert.True(mapDialogue.Text.Length >= 400);
        Assert.Contains("Kelic's location", mapDialogue.Text, StringComparison.Ordinal);
        Assert.Contains("level 50", mapDialogue.Text, StringComparison.Ordinal);
        Assert.Contains("experience", mapDialogue.Text, StringComparison.Ordinal);
        Assert.Contains("no separate item reward", mapDialogue.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void DanicaReportUsesTheExactClickablePhraseAndSubstantialDialogue()
    {
        QuestDirectorDefinition definition = LoadDefinition();
        QuestDirectorStep report = definition.Steps.Single(step => step.Id == "05-danica");
        QuestDirectorObjective objective = Assert.Single(report.Objectives);
        Assert.Equal("whisper-npc", objective.Type);
        Assert.Equal(Danica, objective.Target);
        Assert.Equal("Arnfinn is well", objective.Phrase);
        Assert.Contains("[Arnfinn is well]", objective.Prompt, StringComparison.Ordinal);
        Assert.True(objective.Prompt.Length >= 400);

        var interaction = Assert.Single(report.NpcBehaviors.Single().Events, eventDefinition => eventDefinition.Type == Blackthorn.GS.NpcDirector.NpcDirectorEventType.Interact);
        var interactionResponse = Assert.Single(interaction.Actions, action => action.Type == Blackthorn.GS.NpcDirector.NpcDirectorActionType.SayToPlayer);
        Assert.True(interactionResponse.Text.Length >= 400);
        Assert.Contains("[Arnfinn is well]", interactionResponse.Text, StringComparison.Ordinal);

        var whisper = Assert.Single(report.NpcBehaviors.Single().Events, eventDefinition => eventDefinition.Type == Blackthorn.GS.NpcDirector.NpcDirectorEventType.Whisper);
        Assert.Equal("Arnfinn is well", whisper.Phrase);
        Assert.All(whisper.Actions.Where(action => action.Type == Blackthorn.GS.NpcDirector.NpcDirectorActionType.SayToPlayer), action => Assert.True(action.Text.Length >= 400));
    }

    [Fact]
    public void QuestItemsHaveReachableAcquisitionDeliveryConsumptionAndAbandonmentCleanup()
    {
        QuestDirectorDefinition definition = LoadDefinition();

        Assert.Equal(new[] { Poison, Totem, Cure, Map }, definition.Items.Select(item => item.Id));
        foreach (string itemId in new[] { Poison, Totem, Cure, Map })
            Assert.Single(definition.OnAbandon, action => action.Type == "remove-item" && action.Value == itemId && action.Amount == 1);

        Assert.Contains(definition.Steps.Single(step => step.Id == "02-serk").OnComplete, action => action.Type == "give-item" && action.Value == Poison);
        Assert.Contains(definition.Steps.Single(step => step.Id == "02-serk").OnComplete, action => action.Type == "give-item" && action.Value == Totem);
        Assert.Contains(definition.Steps.Single(step => step.Id == "03-aud").Objectives, objective => objective.Type == "deliver-item" && objective.Target == Aud && objective.ItemId == Poison);
        Assert.Contains(definition.Steps.Single(step => step.Id == "03-aud").OnComplete, action => action.Type == "remove-item" && action.Value == Poison);
        Assert.Contains(definition.Steps.Single(step => step.Id == "03-aud").OnComplete, action => action.Type == "give-item" && action.Value == Cure);
        Assert.Contains(definition.Steps.Single(step => step.Id == "04-arnfinn").Objectives, objective => objective.Type == "deliver-item" && objective.Target == Arnfinn && objective.ItemId == Cure);
        Assert.Contains(definition.Steps.Single(step => step.Id == "06-danica-totem").Objectives, objective => objective.Type == "deliver-item" && objective.Target == Danica && objective.ItemId == Totem);
        Assert.Contains(definition.Steps.Single(step => step.Id == "08-map").Objectives, objective => objective.Type == "deliver-item" && objective.Target == Danica && objective.ItemId == Map);
        Assert.Contains(definition.Steps.Single(step => step.Id == "08-map").OnComplete, action => action.Type == "remove-item" && action.Value == Map);
        Assert.DoesNotContain(definition.Steps.SelectMany(step => step.OnComplete), action => action.Type == "remove-item" && action.Value == "myst45totem");

        Assert.Empty(definition.Rewards.Items);
        Assert.Equal(871995801, definition.Rewards.Experience);
        Assert.Equal(0, definition.Rewards.Money);
        Assert.Equal(0, definition.Rewards.RealmPoints);
        Assert.Equal(0, definition.Rewards.BountyPoints);
    }

    [Fact]
    public void RuntimeCompletesTheVerifiedSequenceThroughJango()
    {
        QuestDirectorRuntimeState runtime = new(LoadDefinition());

        Assert.True(runtime.ApplyObjectiveSignal(new("interact-npc", Danica)).StepCompleted);
        Assert.True(runtime.ApplyObjectiveSignal(new("interact-npc", Arnfinn)).StepCompleted);
        Assert.True(runtime.ApplyObjectiveSignal(new("kill", Serk)).StepCompleted);

        QuestDirectorProgressResult poison = runtime.ApplyObjectiveSignal(new("deliver-item", Aud, ItemId: Poison));
        Assert.True(poison.StepCompleted);
        Assert.Contains(poison.Actions, action => action.Type == "remove-item" && action.Value == Poison);
        Assert.Contains(poison.Actions, action => action.Type == "give-item" && action.Value == Cure);

        QuestDirectorProgressResult cure = runtime.ApplyObjectiveSignal(new("deliver-item", Arnfinn, ItemId: Cure));
        Assert.True(cure.StepCompleted);
        Assert.Contains(cure.Actions, action => action.Type == "remove-item" && action.Value == Cure);

        Assert.True(runtime.ApplyObjectiveSignal(new("whisper-npc", Danica, Phrase: "Arnfinn is well")).StepCompleted);
        QuestDirectorProgressResult totem = runtime.ApplyObjectiveSignal(new("deliver-item", Danica, ItemId: Totem));
        Assert.True(totem.StepCompleted);
        Assert.Contains(totem.Actions, action => action.Type == "remove-item" && action.Value == Totem);
        Assert.Equal("07-jango", runtime.CurrentStepId);

        QuestDirectorProgressResult jango = runtime.ApplyObjectiveSignal(new("kill", Jango));
        Assert.True(jango.StepCompleted);
        Assert.Contains(jango.Actions, action => action.Type == "give-item" && action.Value == Map);

        QuestDirectorProgressResult final = runtime.ApplyObjectiveSignal(new("deliver-item", Danica, ItemId: Map));
        Assert.True(final.StepCompleted);
        Assert.Contains(final.Actions, action => action.Type == "remove-item" && action.Value == Map);
        Assert.Contains(final.Actions, action => action.Type == "complete-quest");
        Assert.Equal(QuestDirectorRuntimeStatus.AwaitingRewardChoice, runtime.Status);
        Assert.True(runtime.TryCompleteWithoutRewardChoice(null));
        Assert.Equal(QuestDirectorRuntimeStatus.RewardsPending, runtime.Status);
    }

    [Fact]
    public void HasNoStructureErrorsTechnicalPlayerTextOrShortDialogue()
    {
        string path = FindQuestPath();
        XDocument xml = XDocument.Load(path, LoadOptions.SetLineInfo);
        Assert.DoesNotContain(QuestDirectorEpicStructureValidator.Validate(xml.Root!), issue => issue.Severity == QuestDirectorStructureSeverity.Error);

        string[] playerFacingNames = { "summary", "story", "title", "description", "goal", "message", "complete-quest" };
        Regex technicalText = new(@"\b(uuid|database|xml|whisper-npc|on-whisper|trigger|coordinate|region id|template id)\b", RegexOptions.IgnoreCase);
        foreach (XElement text in xml.Root!.DescendantsAndSelf().Where(element => playerFacingNames.Contains(element.Name.LocalName)))
        {
            Assert.DoesNotContain('[', text.Value);
            Assert.DoesNotContain(']', text.Value);
            Assert.DoesNotMatch(technicalText, text.Value);
        }

        Assert.All(xml.Descendants("say-to-player"), dialogue => Assert.True(dialogue.Value.Length >= 400));
        Assert.NotEmpty(xml.Descendants("say-to-player"));
        Assert.All(xml.Descendants("whisper-npc"), whisper => Assert.True(((string?)whisper.Attribute("prompt"))?.Length >= 400));
    }

    private static QuestDirectorDefinition LoadDefinition() => QuestDirectorXmlLoader.LoadFile(FindQuestPath());

    private static string FindQuestPath()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null)
        {
            string candidate = Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "midgard", QuestFile);
            if (File.Exists(candidate)) return candidate;
            directory = directory.Parent;
        }

        throw new FileNotFoundException($"Could not find {QuestFile}.");
    }
}
