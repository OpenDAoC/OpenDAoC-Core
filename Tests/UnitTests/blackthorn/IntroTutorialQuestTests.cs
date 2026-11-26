using System;
using System.IO;
using System.Linq;
using Blackthorn.GS.QuestDirector;
using DOL.GS;

namespace Blackthorn.UnitTests;

public sealed class IntroTutorialQuestTests
{
    [Theory]
    [InlineData("intro-downlevel-albion")]
    [InlineData("intro-downlevel-midgard")]
    [InlineData("intro-downlevel-hibernia")]
    [InlineData("intro-thidranki-albion")]
    [InlineData("intro-thidranki-midgard")]
    [InlineData("intro-thidranki-hibernia")]
    [InlineData("intro-enhancing-albion")]
    [InlineData("intro-enhancing-midgard")]
    [InlineData("intro-enhancing-hibernia")]
    public void TutorialsPayEpicYellowExperience(string questId)
    {
        QuestDirectorDefinition definition = Load(questId);

        Assert.True(definition.Rewards.EpicExperience);
        Assert.True(QuestDirectorRewardCalculator.UsesEpicExperience(definition));
        Assert.Equal(20L * GameLiving.XPForLiving[20] * 2, QuestDirectorRewardCalculator.GetExperienceForLevel(definition, 20));
    }

    [Theory]
    [InlineData("intro-downlevel-albion")]
    [InlineData("intro-downlevel-midgard")]
    [InlineData("intro-downlevel-hibernia")]
    public void DownlevelTutorialStartsAtTwentyAndFightsTheCamp(string questId)
    {
        QuestDirectorDefinition definition = Load(questId);

        Assert.Equal(20, definition.MinLevel);
        string[] steps = definition.Steps.Select(step => step.Id).ToArray();
        Assert.Equal(new[] { "why", "grey", "worth", "downlevel", "hunt", "color", "challenge", "stop", "sync" }, steps);
        Assert.All(definition.Steps.Where(step => step.Id is "grey" or "hunt" or "challenge"),
            step => Assert.Contains(step.Objectives, objective => objective.Type == "kill" && objective.Match == "name"));
    }

    [Theory]
    [InlineData("intro-downlevel-albion", "brown bear")]
    [InlineData("intro-downlevel-midgard", "venomspitter")]
    [InlineData("intro-downlevel-hibernia", "red wolfhound")]
    public void DownlevelColorCommandMapsTheTargetWithoutChangingCommandProgression(string questId, string mapTarget)
    {
        QuestDirectorObjective objective = Assert.Single(Load(questId).Steps.Single(step => step.Id == "color").Objectives);

        Assert.Equal("use-command", objective.Type);
        Assert.Equal("downlevel color", objective.Target);
        Assert.Equal(mapTarget, objective.MapTarget);
        Assert.Equal("name", objective.MapMatch);
    }

    [Theory]
    [InlineData("intro-enhancing-albion", "enhancer-maud-alb")]
    [InlineData("intro-enhancing-midgard", "enhancer-ottar-mid")]
    [InlineData("intro-enhancing-hibernia", "enhancer-brid-hib")]
    public void EnhancingTutorialOpensTheWindowThenWaitsForARealEnhancement(string questId, string giverId)
    {
        QuestDirectorDefinition definition = Load(questId);

        Assert.Equal(giverId, definition.StartNpcId);
        Assert.Equal(10, definition.MinLevel);
        Assert.Equal(new[] { "why", "open", "stages", "enhance", "help" }, definition.Steps.Select(step => step.Id).ToArray());
        // Both commands are raised by the server: /enhance in EnhanceWindowCommandHandler, "enhance item" when an
        // enhancement lands on the player's item (AbstractCraftingSkill.HandleEnhancement).
        Assert.Contains(definition.Steps.Single(step => step.Id == "open").Objectives, o => o.Type == "use-command" && o.Target == "enhance");
        Assert.Contains(definition.Steps.Single(step => step.Id == "enhance").Objectives, o => o.Type == "use-command" && o.Target == "enhance item");
        Assert.All(definition.Steps.Where(step => step.Id is "why" or "stages" or "help"),
            step => Assert.Contains(step.Objectives, o => o.Type == "whisper-npc" && o.Target == giverId));
    }

    [Theory]
    [InlineData("intro-downlevel-albion")]
    [InlineData("intro-downlevel-midgard")]
    [InlineData("intro-downlevel-hibernia")]
    [InlineData("intro-thidranki-albion")]
    [InlineData("intro-thidranki-midgard")]
    [InlineData("intro-thidranki-hibernia")]
    [InlineData("intro-enhancing-albion")]
    [InlineData("intro-enhancing-midgard")]
    [InlineData("intro-enhancing-hibernia")]
    public void TutorialGiversExplainTooLowAndAlreadyDone(string questId)
    {
        QuestDirectorDefinition definition = Load(questId);

        // Shown instead of the giver's greeting by QuestDirectorOfferService.TryGiverReply.
        Assert.Contains("{level}", definition.TooLowReply);
        Assert.False(string.IsNullOrWhiteSpace(definition.CompletedReply));
    }

    [Theory]
    [InlineData("intro-mentorship-albion", "veteran-edric-alb")]
    [InlineData("intro-mentorship-midgard", "veteran-sigrun-mid")]
    [InlineData("intro-mentorship-hibernia", "veteran-cathal-hib")]
    public void MentorshipTutorialWaitsForTwoHundredMentorshipGoldAndPaysFiveHundred(string questId, string giverId)
    {
        QuestDirectorDefinition definition = Load(questId);

        Assert.Equal(giverId, definition.StartNpcId);
        Assert.Equal(40, definition.MinLevel);
        Assert.Equal(new[] { "why", "measure", "pupil", "fight", "travel", "earn", "report" }, definition.Steps.Select(step => step.Id).ToArray());
        // MentorshipService raises these: a fitting pupil, the first paid minute, a new area while earning, whole gold per payout.
        Assert.Contains(definition.Steps.Single(step => step.Id == "pupil").Objectives, o => o.Type == "use-command" && o.Target == DOL.GS.Mentorship.MentorshipService.PupilSignal);
        Assert.Contains(definition.Steps.Single(step => step.Id == "fight").Objectives, o => o.Type == "use-command" && o.Target == DOL.GS.Mentorship.MentorshipService.StartSignal);
        Assert.Contains(definition.Steps.Single(step => step.Id == "travel").Objectives, o => o.Type == "use-command" && o.Target == DOL.GS.Mentorship.MentorshipService.TravelSignal);
        Assert.All(definition.Steps.Where(step => step.Id is "why" or "measure" or "report"),
            step => Assert.Contains(step.Objectives, o => o.Type == "whisper-npc" && o.Target == giverId));
        QuestDirectorObjective earn = Assert.Single(definition.Steps.Single(step => step.Id == "earn").Objectives);
        Assert.Equal(DOL.GS.Mentorship.MentorshipService.GoldSignal, earn.Target);
        Assert.Equal(200, earn.Count);
        Assert.Equal(500L * 100 * 100, definition.Rewards.Money);
        Assert.False(definition.Rewards.EpicExperience);
        Assert.Equal(0L, definition.Rewards.Experience);
    }

    [Fact]
    public void MentorshipQuestSignalsDoNotCountAsTakingPart()
    {
        Assert.True(DOL.GS.Mentorship.MentorshipService.IsOwnSignal(new QuestDirectorObjectiveSignal("use-command", "mentorship gold", Amount: 40)));
        Assert.True(DOL.GS.Mentorship.MentorshipService.IsOwnSignal(new QuestDirectorObjectiveSignal("use-command", "mentorship start")));
        Assert.True(DOL.GS.Mentorship.MentorshipService.IsOwnSignal(new QuestDirectorObjectiveSignal("use-command", "mentorship pupil")));
        Assert.True(DOL.GS.Mentorship.MentorshipService.IsOwnSignal(new QuestDirectorObjectiveSignal("use-command", "mentorship travel")));
        Assert.False(DOL.GS.Mentorship.MentorshipService.IsOwnSignal(new QuestDirectorObjectiveSignal("use-command", "enhance item")));
        Assert.False(DOL.GS.Mentorship.MentorshipService.IsOwnSignal(new QuestDirectorObjectiveSignal("kill", "mentorship gold")));
    }

    private static QuestDirectorDefinition Load(string questId)
    {
        string relative = Path.Combine("GameServer", "blackthorn", "director", "quest", "tutorials", questId + ".quest.xml");
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, relative)))
            directory = directory.Parent;
        return QuestDirectorXmlLoader.LoadFile(Path.Combine(directory?.FullName ?? throw new DirectoryNotFoundException("Could not find repository root."), relative));
    }
}
