using System;
using System.Linq;
using DOL.Database;
using DOL.GS;
using DOL.GS.Bots;

namespace Blackthorn.TimeTrials.Tests;

public sealed class TimeTrialBotTests
{
    [Fact]
    public void BotOnTheRosterCanFollowItsOwnerIntoTheTrial()
    {
        string botId = "bot-" + Guid.NewGuid().ToString("N");
        TimeTrialInstance instance = CreateRunningInstance(65100, botId);

        Assert.True(TimeTrialService.Instance.IsOnRoster(botId, instance));
        Assert.False(TimeTrialService.Instance.IsOnRoster("stranger-" + Guid.NewGuid().ToString("N"), instance));
    }

    [Fact]
    public void FinishedOrLeavingTrialAcceptsNoMoreBots()
    {
        string botId = "bot-" + Guid.NewGuid().ToString("N");
        TimeTrialInstance completed = CreateRunningInstance(65101, botId);
        completed.Run.Status = "Completed";
        TimeTrialInstance leaving = CreateRunningInstance(65102, botId);
        leaving.Run.ExitRequested = true;

        Assert.False(TimeTrialService.Instance.IsOnRoster(botId, completed));
        Assert.False(TimeTrialService.Instance.IsOnRoster(botId, leaving));
        Assert.False(TimeTrialService.Instance.IsOnRoster(botId, (Region) null));
    }

    [Fact]
    public void ObjectivesOnlyComeFromARunningTrial()
    {
        TimeTrialInstance instance = CreateRunningInstance(65103, "bot-x");
        instance.Run.Status = "Abandoned";

        Assert.Empty(TimeTrialService.Instance.GetLivingObjectives(instance));
        Assert.Empty(TimeTrialService.Instance.GetLivingObjectives(null));
    }

    [Theory]
    [InlineData(eCharacterClass.Armsman, BotRole.Tank)]
    [InlineData(eCharacterClass.Warrior, BotRole.Tank)]
    [InlineData(eCharacterClass.Hero, BotRole.Tank)]
    [InlineData(eCharacterClass.Cleric, BotRole.Healer)]
    [InlineData(eCharacterClass.Healer, BotRole.Healer)]
    [InlineData(eCharacterClass.Druid, BotRole.Healer)]
    [InlineData(eCharacterClass.Wizard, BotRole.Caster)]
    [InlineData(eCharacterClass.Runemaster, BotRole.Caster)]
    [InlineData(eCharacterClass.Eldritch, BotRole.Caster)]
    [InlineData(eCharacterClass.Berserker, BotRole.Melee)]
    [InlineData(eCharacterClass.Scout, BotRole.Archer)]
    [InlineData(eCharacterClass.Hunter, BotRole.Archer)]
    [InlineData(eCharacterClass.Ranger, BotRole.Archer)]
    [InlineData(eCharacterClass.Blademaster, BotRole.Melee)]
    public void ClassesGetASensibleDefaultRole(eCharacterClass characterClass, BotRole expected)
    {
        Assert.Equal(expected, BotRoles.DefaultRole(characterClass));
    }

    [Fact]
    public void TrialModeIsOffUntilTheOwnerTurnsItOn()
    {
        GamePlayer owner = GamePlayer.CreateTestableGamePlayer();
        owner.InternalID = "owner-" + Guid.NewGuid().ToString("N");

        Assert.False(BotTrialMode.IsEnabled(owner));
        BotTrialMode.SetEnabled(owner, true);
        Assert.True(BotTrialMode.IsEnabled(owner));
        BotTrialMode.SetEnabled(owner, false);
        Assert.False(BotTrialMode.IsEnabled(owner));
    }

    private static TimeTrialInstance CreateRunningInstance(ushort id, params string[] rosterIds)
    {
        TimeTrialRunState run = new()
        {
            RunId = "run-" + Guid.NewGuid().ToString("N"),
            Status = "Running",
            Definition = new TimeTrialDefinition { DefinitionId = "test_trial" },
            DbRun = new DbTimeTrialRun { Status = "Running" }
        };
        foreach (string rosterId in rosterIds)
            run.ReturnLocations[rosterId] = new GameLocation("return", 1, 1, 1, 1, 0);

        TimeTrialInstance instance = new(id, new RegionData { Mobs = Array.Empty<DbMob>() }) { Run = run };
        run.Instance = instance;
        return instance;
    }
}
