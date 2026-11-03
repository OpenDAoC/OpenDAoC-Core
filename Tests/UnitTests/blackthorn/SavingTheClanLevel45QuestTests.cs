using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Blackthorn.GS.QuestDirector;

namespace Blackthorn.UnitTests;

public sealed class SavingTheClanLevel45QuestTests
{
    private static string QuestPath
    {
        get
        {
            DirectoryInfo? directory = new(AppContext.BaseDirectory);
            while (directory != null && !File.Exists(Path.Combine(directory.FullName,
                       "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "midgard",
                       "midgard-mystic-epic-45-saving-the-clan-ii.quest.xml")))
                directory = directory.Parent;
            return directory == null
                ? throw new DirectoryNotFoundException("Could not find the Saving the Clan level-45 quest.")
                : Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic",
                    "prologue", "midgard", "midgard-mystic-epic-45-saving-the-clan-ii.quest.xml");
        }
    }

    [Fact]
    public void PreservesArchiveIdentityRouteRewardsAndItemLifecycle()
    {
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(QuestPath);

        Assert.Equal("midgard-mystic-epic-45-saving-the-clan-ii", definition.Id);
        Assert.Equal("Epic - Saving the Clan (Level 45)", definition.Name);
        Assert.Equal("epic-midgard-mystic-danica", definition.StartNpcId);
        Assert.Equal("epic-midgard-mystic-danica", Assert.Single(definition.OfferNpcs).NpcId);
        Assert.Equal(45, definition.MinLevel);
        Assert.Equal(50, definition.MaxLevel);
        Assert.Equal(1, definition.RepeatLimit);
        Assert.Equal("midgard-mystic-epic-48-saving-the-clan-iii", definition.NextQuestId);
        Assert.Contains(definition.Eligibility, condition => condition.Type == "realm" && condition.Value == "Midgard");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "class-any" && condition.Value == "29, 27, 30");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "quest-completed" &&
            condition.Value == "midgard-mystic-epic-43-saving-the-clan-i");

        Assert.Equal(new[] { "00-danica", "01-cnute", "02-valthjof", "03-cnute", "04-danica" },
            definition.Steps.Select(step => step.Id));
        Assert.DoesNotContain(definition.Steps, step => step.Conditions.Any(condition => condition.Type == "class"));

        QuestDirectorObjective cnuteOpening = Assert.Single(definition.Steps.Single(step => step.Id == "01-cnute").Objectives);
        Assert.Equal("whisper-npc", cnuteOpening.Type);
        Assert.Equal("f4dbbad1-aae8-473a-94d5-ce81f5f44ee5", cnuteOpening.Target);
        Assert.Equal("help the clan", cnuteOpening.Phrase);
        Assert.Equal("[help the clan]", $"[{cnuteOpening.Phrase}]");

        QuestDirectorObjective valthjof = Assert.Single(definition.Steps.Single(step => step.Id == "02-valthjof").Objectives);
        Assert.Equal("kill", valthjof.Type);
        Assert.Equal("0948164e-2587-4aab-996d-085a594c3e41", valthjof.Target);
        Assert.Equal("id", valthjof.Match);
        Assert.DoesNotContain(definition.Steps.SelectMany(step => step.Objectives), objective =>
            objective.Type == "kill" && objective.Match == "name");

        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "myst45runepin" && reward.ClassName == "29");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "myst45spiritpin" && reward.ClassName == "27");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "myst45bonepin" && reward.ClassName == "30");
        Assert.Equal(1541981548, definition.Rewards.Experience);
        Assert.Equal(30000, definition.Rewards.Money);
        Assert.Equal(0, definition.Rewards.RealmPoints);
        Assert.Equal(0, definition.Rewards.BountyPoints);

        Assert.Empty(definition.Items);

        Assert.Single(definition.Steps.Single(step => step.Id == "02-valthjof").OnComplete,
            action => action.Type == "give-item" && action.Value == "myst45body");
        Assert.Single(definition.Steps.Single(step => step.Id == "02-valthjof").OnComplete,
            action => action.Type == "give-item" && action.Value == "myst45plants");
        Assert.Single(definition.Steps.Single(step => step.Id == "02-valthjof").OnComplete,
            action => action.Type == "give-item" && action.Value == "myst45totem");
        var cnuteBehavior = Assert.Single(definition.Steps.Single(step => step.Id == "03-cnute").NpcBehaviors,
            behavior => behavior.NpcId == "f4dbbad1-aae8-473a-94d5-ce81f5f44ee5");
        Assert.Equal(2, cnuteBehavior.Events.Count);
        var remainsResponse = Assert.Single(cnuteBehavior.Events, eventDefinition => eventDefinition.ItemId == "myst45body");
        var remainsSpeech = Assert.Single(remainsResponse.Actions);
        Assert.True(remainsSpeech.Text.Length >= 400);
        Assert.Contains("farewell", remainsSpeech.Text, StringComparison.Ordinal);
        var plantsResponse = Assert.Single(cnuteBehavior.Events, eventDefinition => eventDefinition.ItemId == "myst45plants");
        var plantsSpeech = Assert.Single(plantsResponse.Actions);
        Assert.True(plantsSpeech.Text.Length >= 400);
        Assert.Contains("Danica", plantsSpeech.Text, StringComparison.Ordinal);
        Assert.Equal(2, definition.Steps.Single(step => step.Id == "03-cnute").Objectives.Count(objective => objective.Type == "deliver-item"));
        Assert.Equal(1, definition.Steps.Single(step => step.Id == "04-danica").Objectives.Count(objective => objective.Type == "deliver-item"));
        Assert.Equal(1, definition.OnAbandon.Count(action => action.Type == "remove-item" && action.Value == "myst45body"));
        Assert.Equal(1, definition.OnAbandon.Count(action => action.Type == "remove-item" && action.Value == "myst45plants"));
        Assert.Equal(1, definition.OnAbandon.Count(action => action.Type == "remove-item" && action.Value == "myst45totem"));
    }

    [Fact]
    public void RuntimeFollowsDanicaCnuteValthjofDeliveriesAndCompletionInOrder()
    {
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(QuestPath);
        QuestDirectorRuntimeState runtime = new(definition);
        string danica = "epic-midgard-mystic-danica";
        string cnute = "f4dbbad1-aae8-473a-94d5-ce81f5f44ee5";

        Assert.Equal("00-danica", runtime.CurrentStepId);
        Assert.True(runtime.ApplyObjectiveSignal(new("interact-npc", danica)).StepCompleted);
        Assert.Equal("01-cnute", runtime.CurrentStepId);
        Assert.False(runtime.ApplyObjectiveSignal(new("interact-npc", cnute)).Matched);
        Assert.False(runtime.ApplyObjectiveSignal(new("whisper-npc", "wrong-npc", Phrase: "help the clan")).Matched);
        Assert.True(runtime.ApplyObjectiveSignal(new("whisper-npc", cnute, Phrase: "help the clan")).StepCompleted);
        Assert.Equal("02-valthjof", runtime.CurrentStepId);

        Assert.True(runtime.ApplyObjectiveSignal(new("kill", "0948164e-2587-4aab-996d-085a594c3e41")).StepCompleted);
        Assert.Equal("03-cnute", runtime.CurrentStepId);
        Assert.False(runtime.ApplyObjectiveSignal(new("deliver-item", cnute, ItemId: "myst45body")).StepCompleted);
        Assert.True(runtime.ApplyObjectiveSignal(new("deliver-item", cnute, ItemId: "myst45plants")).StepCompleted);
        Assert.Equal("04-danica", runtime.CurrentStepId);
        Assert.True(runtime.ApplyObjectiveSignal(new("deliver-item", danica, ItemId: "myst45totem")).StepCompleted);
        Assert.True(runtime.Status is QuestDirectorRuntimeStatus.AwaitingRewardChoice or
            QuestDirectorRuntimeStatus.RewardsPending or QuestDirectorRuntimeStatus.Completed);
    }

    [Fact]
    public void PlayerTextAndDialogueFollowQuestDirectorContracts()
    {
        XDocument xml = XDocument.Load(QuestPath);
        XElement root = xml.Root!;

        Assert.DoesNotContain(QuestDirectorEpicStructureValidator.Validate(root),
            issue => issue.Severity == QuestDirectorStructureSeverity.Error);
        Assert.DoesNotContain(root.Descendants().Where(element => element.Name.LocalName is
            "title" or "description" or "goal" or "summary" or "story" or "notes" or "message" or "complete-quest"),
            element => element.Value.Contains('[') || element.Value.Contains(']'));
        Assert.All(root.Descendants().Where(element => element.Name.LocalName is "say" or "say-to-player"),
            dialogue => Assert.True(dialogue.Value.Trim().Length >= 400, $"Short NPC dialogue: {dialogue.Value.Length}"));
        Assert.All(root.Descendants("whisper-npc"), objective =>
            Assert.True(((string?)objective.Attribute("prompt"))?.Length >= 400, "Whisper prompt was too short."));
        Assert.Contains(root.Descendants("say-to-player"), dialogue => dialogue.Value.Contains("[help the clan]", StringComparison.Ordinal));
        Assert.Contains(root.Descendants("whisper-npc"), objective =>
            ((string?)objective.Attribute("prompt"))?.Contains("[help the clan]", StringComparison.Ordinal) == true);
        IEnumerable<XElement> playerText = root.Descendants().Where(element => element.Name.LocalName is
            "title" or "description" or "goal" or "summary" or "story" or "message" or "complete-quest" or
            "say" or "say-to-player" or "prompt" or "response");
        Assert.DoesNotContain(playerText, element => element.Value.Contains("UUID", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(playerText, element => element.Value.Contains("whisper-npc", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(playerText, element => element.Value.Contains("on-whisper", StringComparison.OrdinalIgnoreCase));
    }
}
