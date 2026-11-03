using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Blackthorn.GS.QuestDirector;

namespace Blackthorn.UnitTests;

public sealed class SymbolOfTheBroken43QuestTests
{
    private const string QuestFile = "albion-academy-epic-43-symbol-of-the-broken-i.quest.xml";
    private const string Ferowl = "epic-albion-master-ferowl";
    private const string Berwick = "4adf6bdb-420f-49d3-b43a-32c7b3ec5fd0";
    private const string Cormac = "e0a4ea3f-d279-47ee-becf-d4e0db87256a";
    private const string Grundelth = "78ca1b9f-e4af-4ad9-a998-f7bc0983b78b";
    private const string Saelonna = "2f60bba8-363b-451d-8d64-a9833f87cd3d";
    private const string Treefall = "140ac0c7-51d1-45c0-9f47-9644610d5065";
    private const string Caelin = "7cfdce19-7740-45a9-abc8-679fc4b8b273";
    private const string Book = "albion_academy_epic_43_book_of_arawn";
    private const string Bark = "albion_academy_epic_43_dead_grimwood_bark";

    [Fact]
    public void UsesFerowlRouteAndNeverUsesVismer()
    {
        QuestDirectorDefinition definition = Load();

        Assert.Equal(Berwick, definition.StartNpcId);
        Assert.Equal(
            new[] { Berwick, Cormac, Grundelth },
            definition.OfferNpcs.Select(offer => offer.NpcId));
        Assert.Equal(
            new[]
            {
                "00-class-trainer-minstrel", "00-class-trainer-sorcerer", "00-class-trainer-wizard",
                "01-ferowl", "02-saelonna", "03-book", "04-treefall", "05-caelin",
                "06-trainer-minstrel", "06-trainer-sorcerer", "06-trainer-wizard"
            },
            definition.Steps.Select(step => step.Id));

        QuestDirectorObjective[] objectives = definition.Steps.SelectMany(step => step.Objectives).ToArray();
        Assert.Contains(objectives, objective => objective.Type == "whisper-npc" && objective.Target == Ferowl && objective.Phrase == "take up the cause");
        Assert.Contains(objectives, objective => objective.Type == "whisper-npc" && objective.Target == Ferowl && objective.Phrase == "Book of Arawn");
        Assert.Contains(objectives, objective => objective.Type == "whisper-npc" && objective.Target == Ferowl && objective.Phrase == "Treefall");
        Assert.Contains(objectives, objective => objective.Type == "whisper-npc" && objective.Target == Caelin && objective.Phrase == "Treefall");
        Assert.Contains(objectives, objective => objective.Type == "whisper-npc" && objective.Target == Berwick && objective.Phrase == "raising up demons");
        Assert.Contains(objectives, objective => objective.Type == "whisper-npc" && objective.Target == Cormac && objective.Phrase == "raising up demons");
        Assert.Contains(objectives, objective => objective.Type == "whisper-npc" && objective.Target == Grundelth && objective.Phrase == "raising up demons");
        Assert.Contains(objectives, objective => objective.Type == "deliver-item" && objective.Target == Ferowl && objective.ItemId == Book);
        Assert.Contains(objectives, objective => objective.Type == "kill" && objective.Target == Saelonna);
        Assert.Contains(objectives, objective => objective.Type == "kill" && objective.Target == Treefall);
        Assert.Contains(objectives, objective => objective.Type == "deliver-item" && objective.Target == Caelin && objective.ItemId == Bark);
        Assert.DoesNotContain(objectives, objective => objective.Target.Contains("4e4bf2e9-896a-49c8-a530-1f16e8604908", StringComparison.OrdinalIgnoreCase));
        QuestDirectorStep ferowlStep = definition.Steps.Single(step => step.Id == "01-ferowl");
        Assert.Equal(2, ferowlStep.RequiredObjectives);
        Assert.Contains("Speak with Master Ferowl", ferowlStep.Goal, StringComparison.Ordinal);
        QuestDirectorStep bookStep = definition.Steps.Single(step => step.Id == "03-book");
        Assert.Equal(2, bookStep.RequiredObjectives);
        Assert.Contains("Give the Book", bookStep.Goal, StringComparison.Ordinal);
        QuestDirectorStep caelinStep = definition.Steps.Single(step => step.Id == "05-caelin");
        Assert.Equal(2, caelinStep.RequiredObjectives);
        Assert.Contains("Speak with Caelin Finan", caelinStep.Goal, StringComparison.Ordinal);
        Assert.All(
            definition.Steps.Where(step => step.Id.StartsWith("06-trainer-", StringComparison.Ordinal)),
            step => Assert.Equal(2, step.RequiredObjectives));
    }

    [Theory]
    [InlineData("4", "00-class-trainer-minstrel", Berwick, "06-trainer-minstrel")]
    [InlineData("8", "00-class-trainer-sorcerer", Cormac, "06-trainer-sorcerer")]
    [InlineData("7", "00-class-trainer-wizard", Grundelth, "06-trainer-wizard")]
    public void RoutesFromClassTrainerThroughFerowlAndBackToThatTrainer(
        string classId, string openingStepId, string trainerNpcId, string finalStepId)
    {
        QuestDirectorRuntimeState runtime = NewRuntime(classId);

        Assert.Equal(openingStepId, runtime.CurrentStepId);
        Assert.True(runtime.ApplyObjectiveSignal(new("interact-npc", trainerNpcId)).StepCompleted);
        Assert.Equal("01-ferowl", runtime.CurrentStepId);
        QuestDirectorProgressResult cause = runtime.ApplyObjectiveSignal(new("whisper-npc", Ferowl, Phrase: "take up the cause"));
        Assert.True(cause.Matched);
        Assert.False(cause.StepCompleted);
        Assert.Equal("01-ferowl", runtime.CurrentStepId);
        Assert.True(runtime.ApplyObjectiveSignal(new("whisper-npc", Ferowl, Phrase: "Book of Arawn")).StepCompleted);
        Assert.True(runtime.ApplyObjectiveSignal(new("kill", Saelonna)).StepCompleted);
        Assert.Equal("03-book", runtime.CurrentStepId);
        QuestDirectorProgressResult book = runtime.ApplyObjectiveSignal(new("deliver-item", Ferowl, ItemId: Book));
        Assert.True(book.Matched);
        Assert.False(book.StepCompleted);
        Assert.Equal("03-book", runtime.CurrentStepId);
        Assert.True(runtime.ApplyObjectiveSignal(new("whisper-npc", Ferowl, Phrase: "Treefall")).StepCompleted);
        Assert.Equal("04-treefall", runtime.CurrentStepId);
        Assert.True(runtime.ApplyObjectiveSignal(new("kill", Treefall)).StepCompleted);
        Assert.Equal("05-caelin", runtime.CurrentStepId);
        QuestDirectorProgressResult bark = runtime.ApplyObjectiveSignal(new("deliver-item", Caelin, ItemId: Bark));
        Assert.True(bark.Matched);
        Assert.False(bark.StepCompleted);
        Assert.Equal("05-caelin", runtime.CurrentStepId);
        Assert.True(runtime.ApplyObjectiveSignal(new("whisper-npc", Caelin, Phrase: "Treefall")).StepCompleted);
        Assert.Equal(finalStepId, runtime.CurrentStepId);
        QuestDirectorProgressResult trainer = runtime.ApplyObjectiveSignal(new("interact-npc", trainerNpcId));
        Assert.True(trainer.Matched);
        Assert.False(trainer.StepCompleted);
        Assert.Equal(finalStepId, runtime.CurrentStepId);
        Assert.True(runtime.ApplyObjectiveSignal(new("whisper-npc", trainerNpcId, Phrase: "raising up demons")).StepCompleted);
        Assert.Equal(QuestDirectorRuntimeStatus.AwaitingRewardChoice, runtime.Status);
    }

    [Fact]
    public void KeepsAllPlayerDialogueSubstantialAndFreeOfArchiveMarkup()
    {
        XElement root = XDocument.Load(FindQuestPath()).Root!;
        XElement[] dialogue = root.Descendants("say-to-player").ToArray();

        Assert.Equal(13, dialogue.Length);
        Assert.All(dialogue, line => Assert.True(line.Value.Length >= 400));
        Assert.DoesNotContain(
            QuestDirectorEpicStructureValidator.Validate(root),
            issue => issue.Severity == QuestDirectorStructureSeverity.Error);
        Assert.DoesNotContain("Vismer", root.Value, StringComparison.OrdinalIgnoreCase);
        string nonPopupText = string.Join(" ", root.DescendantsAndSelf()
            .Where(element => element.Name.LocalName is "title" or "description" or "goal" or "summary" or "story" or "notes" or "message" or "complete-quest")
            .Select(element => element.Value));
        Assert.DoesNotContain('[', nonPopupText);
        Assert.DoesNotContain(']', nonPopupText);

        Assert.Contains("I have requested The Academy send someone who would be able to help. I am far to weak to travel and fear my powers would fail in battle. You don't need to assist this old man, but if you will [take up the cause] to defend this realm from Morgana's evil ways then your help would be welcome.", root.Value, StringComparison.Ordinal);
        Assert.Contains("Your choice is a wise one! I will not waste anymore time with banter. There is a rumor of an Arawnite shaman by the name of Saelonna who has seen into the future. The rumors say the shaman has been driven insane by her visions. It is my hope that Saelonna has seen Morgana's evil and perhaps inscribed it in her [Book of Arawn].", root.Value, StringComparison.Ordinal);
        Assert.Contains("Seek out this Saelonna within the borders of Snowdonia and retrieve this book at whatever the cost. Return to me when you have completed this task. May your travel be swift and uneventful!", root.Value, StringComparison.Ordinal);
        Assert.Contains("Oh my! The shaman writes of an undead beast that walks within the Pennine Mountains. This undead beast was not the creation of Morgana, but a beast spawned by the Grimwoods. It seems the wood used in the creation of some acient tower was drawn from the Grimwoods themselves. Some of the necromancers, who harvested this wood, fell prey to the Grimwoods' spells and were turned into eternal slaves. Over the years it seems many of these undead slaves were destroyed. Yet, one of the original necromancers still roams through the mountains. It appears that Morgana has used her own powers to reveal all this beast knew, including its name, Treefall. If this [Treefall] has told Morgana the location of this ancient tower, then it is imperative we locate the beast as well.", root.Value, StringComparison.Ordinal);
        Assert.Contains("There have been sightings of this beast in the southern portions of the Pennine Mountains. You would be wise to start your search there. Should you encounter this Treefall, slay it and return its remains to Caelin Finan of Castle Sauvage. I believe with the right combination of spells he may be able to delve the location of this tower. Now be on your way! Time is short!", root.Value, StringComparison.Ordinal);
        Assert.Contains("Interesting, I have never heard of that name. I will attempt to determine what use this wood may have. One moment please!", root.Value, StringComparison.Ordinal);
        Assert.Contains("Quite interesting indeed! This wood has only been used for one purpose, to build a necromantic altar! This is very bad. If this altar exists, it could be used to summon up demons from places best not spoken about. I assume The Academy has sent you on this mission? It may be wise to inform them of this evil wood and the power it commands!", root.Value, StringComparison.Ordinal);
        Assert.Contains("Oh my! This is indeed troubling. I will ask Master Ferowl to consult with us immediately. We must determine if this is truly Morgana's goal. If her chosen path is to summon these demons then we must act at once. Locating and destroying this altar before she has a chance to use it is our only hope. Take this ring as a reward for your trouble. Return to me later and I will inform you of our decision.", root.Value, StringComparison.Ordinal);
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
            string candidate = Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", QuestFile);
            if (File.Exists(candidate)) return candidate;
            directory = directory.Parent;
        }

        throw new FileNotFoundException($"Could not find {QuestFile}.");
    }
}
