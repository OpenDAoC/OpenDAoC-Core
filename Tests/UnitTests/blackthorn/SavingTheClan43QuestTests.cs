using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Blackthorn.GS.QuestDirector;

namespace Blackthorn.UnitTests;

public sealed class SavingTheClan43QuestTests
{
    private const string QuestFile = "midgard-mystic-epic-43-saving-the-clan-i.quest.xml";
    private const string Anrid = "ff2858f4-53c0-4134-9cbf-89265f1cd764";
    private const string Danica = "epic-midgard-mystic-danica";
    private const string Freyana = "926b57d0-6417-43ff-983a-14af56dacea9";
    private const string Runil = "62e33eed-f94f-4618-a038-42f597c25890";
    private const string Book = "myst43book";
    private const string Scrolls = "myst43scrolls";
    private const string RuneNecklace = "dbe_631153";
    private const string SpiritNecklace = "dbe_629856";
    private const string BoneChoker = "dbe_993165";

    [Fact]
    public void IdentityRouteMobsAndRewardsMatchVerifiedSourceData()
    {
        QuestDirectorDefinition definition = Load();

        Assert.Equal("midgard-mystic-epic-43-saving-the-clan-i", definition.Id);
        Assert.Equal("Epic - Saving the Clan (Level 43)", definition.Name);
        Assert.Equal(4, definition.Version);
        Assert.Equal(43, definition.MinLevel);
        Assert.Equal(50, definition.MaxLevel);
        Assert.Equal(1, definition.RepeatLimit);
        Assert.Equal(Anrid, definition.StartNpcId);
        Assert.Equal(Anrid, Assert.Single(definition.OfferNpcs).NpcId);
        Assert.Equal("midgard-mystic-epic-45-saving-the-clan-ii", definition.NextQuestId);
        Assert.Contains(definition.Eligibility, condition => condition.Type == "realm" && condition.Value == "Midgard");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "class-any" && condition.Value == "29, 27, 30");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "quest-completed" && condition.Value == "midgard-mystic-epic-40-the-three-sisters");
        Assert.Equal(new[] { "00-anrid", "01-danica", "02-freyana", "03-book", "04-runil", "05-scrolls" }, definition.Steps.Select(step => step.Id));

        QuestDirectorObjective[] objectives = definition.Steps.SelectMany(step => step.Objectives).ToArray();
        Assert.DoesNotContain(objectives, objective => objective.Type == "interact-npc" && objective.Target == Anrid);
        Assert.Contains(objectives, objective => objective.Type == "whisper-npc" && objective.Target == Anrid && objective.Phrase == "a problem");
        Assert.Contains(objectives, objective => objective.Type == "whisper-npc" && objective.Target == Anrid && objective.Phrase == "are here for them");
        Assert.Contains(objectives, objective => objective.Type == "whisper-npc" && objective.Target == Anrid && objective.Phrase == "see her");
        Assert.DoesNotContain(objectives, objective => objective.Type == "interact-npc" && objective.Target == Danica);
        Assert.Contains(objectives, objective => objective.Type == "whisper-npc" && objective.Target == Danica && objective.Phrase == "Anrid");
        Assert.Contains(objectives, objective => objective.Type == "whisper-npc" && objective.Target == Danica && objective.Phrase == "solve the mystery");
        Assert.Contains(objectives, objective => objective.Type == "whisper-npc" && objective.Target == Danica && objective.Phrase == "something happened");
        Assert.Contains(objectives, objective => objective.Type == "whisper-npc" && objective.Target == Danica && objective.Phrase == "to torment him");
        Assert.Contains(objectives, objective => objective.Type == "whisper-npc" && objective.Target == Danica && objective.Phrase == "Ljagnid");
        Assert.Contains(objectives, objective => objective.Type == "whisper-npc" && objective.Target == Danica && objective.Phrase == "discover the truth");
        Assert.Contains(objectives, objective => objective.Type == "whisper-npc" && objective.Target == Danica && objective.Phrase == "listen to this story");
        Assert.Contains(objectives, objective => objective.Type == "whisper-npc" && objective.Target == Danica && objective.Phrase == "continues");
        Assert.Contains(objectives, objective => objective.Type == "whisper-npc" && objective.Target == Danica && objective.Phrase == "His next entry");
        Assert.Contains(objectives, objective => objective.Type == "whisper-npc" && objective.Target == Danica && objective.Phrase == "up to no good");
        Assert.Contains(objectives, objective => objective.Type == "whisper-npc" && objective.Target == Danica && objective.Phrase == "Interesting");
        Assert.Contains(objectives, objective => objective.Type == "whisper-npc" && objective.Target == Danica && objective.Phrase == "angry");
        Assert.Contains(objectives, objective => objective.Type == "whisper-npc" && objective.Target == Danica && objective.Phrase == "about the visitors");
        Assert.Contains(objectives, objective => objective.Type == "kill" && objective.Target == Freyana && objective.Match == "id");
        Assert.Contains(objectives, objective => objective.Type == "kill" && objective.Target == Runil && objective.Match == "id");
        Assert.DoesNotContain(objectives, objective => objective.Type == "kill" && objective.Match == "name");
        Assert.DoesNotContain(objectives, objective => objective.Target.Contains("Ljagnid", StringComparison.OrdinalIgnoreCase));

        Assert.Equal(2312972322, definition.Rewards.Experience);
        Assert.Equal(30000, definition.Rewards.Money);
        Assert.Equal(0, definition.Rewards.RealmPoints);
        Assert.Equal(0, definition.Rewards.BountyPoints);
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == RuneNecklace && reward.ClassName == "29");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == SpiritNecklace && reward.ClassName == "27");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == BoneChoker && reward.ClassName == "30");
        Assert.Empty(definition.Items);
    }

    [Theory]
    [InlineData("29")]
    [InlineData("27")]
    [InlineData("30")]
    public void RuntimeCompletesTheVerifiedBookAndScrollRoute(string classId)
    {
        QuestDirectorRuntimeState runtime = NewRuntime(classId);

        Assert.Equal("00-anrid", runtime.CurrentStepId);
        Assert.False(runtime.ApplyObjectiveSignal(new("interact-npc", Anrid)).Matched);
        Assert.False(runtime.ApplyObjectiveSignal(new("whisper-npc", Anrid, Phrase: "a problem")).StepCompleted);
        Assert.False(runtime.ApplyObjectiveSignal(new("whisper-npc", Anrid, Phrase: "are here for them")).StepCompleted);
        Assert.True(runtime.ApplyObjectiveSignal(new("whisper-npc", Anrid, Phrase: "see her")).StepCompleted);
        Assert.Equal("01-danica", runtime.CurrentStepId);
        Assert.False(runtime.ApplyObjectiveSignal(new("interact-npc", Danica)).Matched);
        Assert.False(runtime.ApplyObjectiveSignal(new("whisper-npc", Danica, Phrase: "Anrid")).StepCompleted);
        Assert.False(runtime.ApplyObjectiveSignal(new("whisper-npc", Danica, Phrase: "solve the mystery")).StepCompleted);
        Assert.False(runtime.ApplyObjectiveSignal(new("whisper-npc", Danica, Phrase: "something happened")).StepCompleted);
        Assert.False(runtime.ApplyObjectiveSignal(new("whisper-npc", Danica, Phrase: "to torment him")).StepCompleted);
        Assert.False(runtime.ApplyObjectiveSignal(new("whisper-npc", Danica, Phrase: "Ljagnid")).StepCompleted);
        Assert.True(runtime.ApplyObjectiveSignal(new("whisper-npc", Danica, Phrase: "discover the truth")).StepCompleted);
        Assert.Equal("02-freyana", runtime.CurrentStepId);

        QuestDirectorProgressResult freyana = runtime.ApplyObjectiveSignal(new("kill", Freyana));
        Assert.True(freyana.StepCompleted);
        Assert.Contains(freyana.Actions, action => action.Type == "give-item" && action.Value == Book && action.Amount == 1);
        Assert.Equal("03-book", runtime.CurrentStepId);

        QuestDirectorProgressResult book = runtime.ApplyObjectiveSignal(new("deliver-item", Danica, ItemId: Book));
        Assert.False(book.StepCompleted);
        Assert.DoesNotContain(book.Actions, action => action.Type == "remove-item" && action.Value == Book);
        Assert.Equal("03-book", runtime.CurrentStepId);
        Assert.False(runtime.ApplyObjectiveSignal(new("whisper-npc", Danica, Phrase: "listen to this story")).StepCompleted);
        Assert.False(runtime.ApplyObjectiveSignal(new("whisper-npc", Danica, Phrase: "continues")).StepCompleted);
        Assert.False(runtime.ApplyObjectiveSignal(new("whisper-npc", Danica, Phrase: "His next entry")).StepCompleted);
        Assert.False(runtime.ApplyObjectiveSignal(new("whisper-npc", Danica, Phrase: "up to no good")).StepCompleted);
        Assert.False(runtime.ApplyObjectiveSignal(new("whisper-npc", Danica, Phrase: "Interesting")).StepCompleted);
        Assert.False(runtime.ApplyObjectiveSignal(new("whisper-npc", Danica, Phrase: "angry")).StepCompleted);
        QuestDirectorProgressResult finalBookWhisper = runtime.ApplyObjectiveSignal(new("whisper-npc", Danica, Phrase: "Runil"));
        Assert.True(finalBookWhisper.StepCompleted);
        Assert.Contains(finalBookWhisper.Actions, action => action.Type == "remove-item" && action.Value == Book && action.Amount == 1);
        Assert.Equal("04-runil", runtime.CurrentStepId);

        QuestDirectorProgressResult runil = runtime.ApplyObjectiveSignal(new("kill", Runil));
        Assert.True(runil.StepCompleted);
        Assert.Contains(runil.Actions, action => action.Type == "give-item" && action.Value == Scrolls && action.Amount == 1);
        Assert.Equal("05-scrolls", runtime.CurrentStepId);

        QuestDirectorProgressResult scrolls = runtime.ApplyObjectiveSignal(new("deliver-item", Danica, ItemId: Scrolls));
        Assert.False(scrolls.StepCompleted);
        Assert.DoesNotContain(scrolls.Actions, action => action.Type == "remove-item" && action.Value == Scrolls);
        Assert.Equal("05-scrolls", runtime.CurrentStepId);
        Assert.False(runtime.ApplyObjectiveSignal(new("whisper-npc", Danica, Phrase: "solve the mystery")).StepCompleted);
        QuestDirectorProgressResult finalScrollWhisper = runtime.ApplyObjectiveSignal(new("whisper-npc", Danica, Phrase: "about the visitors"));
        Assert.True(finalScrollWhisper.StepCompleted);
        Assert.Contains(finalScrollWhisper.Actions, action => action.Type == "remove-item" && action.Value == Scrolls && action.Amount == 1);
        Assert.Equal(QuestDirectorRuntimeStatus.AwaitingRewardChoice, runtime.Status);
        Assert.True(runtime.TryCompleteWithoutRewardChoice(null));
        Assert.Equal(QuestDirectorRuntimeStatus.RewardsPending, runtime.Status);
    }

    [Fact]
    public void ItemLifecycleAndPlayerTextMeetQuestDirectorRules()
    {
        QuestDirectorDefinition definition = Load();
        XElement root = XDocument.Load(FindQuestPath()).Root!;

        Assert.Single(definition.Steps[2].OnComplete, action => action.Type == "give-item" && action.Value == Book && action.Amount == 1);
        Assert.Single(definition.Steps[3].OnComplete, action => action.Type == "remove-item" && action.Value == Book && action.Amount == 1);
        Assert.Equal(8, definition.Steps[3].RequiredObjectives);
        Assert.Single(definition.Steps[4].OnComplete, action => action.Type == "give-item" && action.Value == Scrolls && action.Amount == 1);
        Assert.Equal(3, definition.Steps[5].RequiredObjectives);
        Assert.Contains(definition.Steps[5].OnComplete, action => action.Type == "remove-item" && action.Value == Scrolls && action.Amount == 1);
        Assert.Contains(definition.OnAbandon, action => action.Type == "remove-item" && action.Value == Book && action.Amount == 1);
        Assert.Contains(definition.OnAbandon, action => action.Type == "remove-item" && action.Value == Scrolls && action.Amount == 1);
        Assert.Equal(1, definition.Steps.SelectMany(step => step.OnComplete).Count(action => action.Type == "give-item" && action.Value == Book));
        Assert.Equal(1, definition.Steps.SelectMany(step => step.OnComplete).Count(action => action.Type == "give-item" && action.Value == Scrolls));

        Assert.DoesNotContain(QuestDirectorEpicStructureValidator.Validate(root), issue => issue.Severity == QuestDirectorStructureSeverity.Error);
        XElement scrollStep = root.Descendants("step").Single(element => (string?)element.Attribute("id") == "05-scrolls");
        Assert.All(scrollStep.Descendants().Where(element => element.Name.LocalName is "say" or "say-to-player" or "dialogue" or "complete-quest"), element =>
            Assert.True(element.Value.Length >= 400, $"Dialogue was {element.Value.Length} characters."));
        Assert.All(root.Descendants().Where(element => element.Attribute("prompt") != null), element =>
            Assert.True(element.Attribute("prompt")!.Value.Length >= 400, "Dialogue prompt was too short."));

        foreach (XElement element in root.Descendants().Where(element =>
                     element.Name.LocalName is "summary" or "story" or "title" or "description" or "goal" or "complete-quest" or "message"))
        {
            Assert.DoesNotContain('[', element.Value);
            Assert.DoesNotContain(']', element.Value);
            Assert.DoesNotContain("npcId", element.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("mobId", element.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Quest Director", element.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("template", element.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("UUID", element.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("region ID", element.Value, StringComparison.OrdinalIgnoreCase);
        }
    }

    private static QuestDirectorRuntimeState NewRuntime(string classId) =>
        new(Load(), conditionEvaluator: condition =>
            condition.Type.Equals("class", StringComparison.OrdinalIgnoreCase) && condition.Value == classId);

    private static QuestDirectorDefinition Load() => QuestDirectorXmlLoader.LoadFile(FindQuestPath());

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
