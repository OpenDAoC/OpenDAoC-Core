using System.Runtime.CompilerServices;
using DOL.GS.Bots;

namespace Blackthorn.Bots.Tests;

internal static class BotHabitsOff
{
    // Greetings, town stays and launcher chores are random and add requests; the world tests
    // check plans step by step, so they run without them.
    [ModuleInitializer]
    internal static void Initialize() => BotHabits.Enabled = false;
}

public class BotHabitsTests
{
    [Theory]
    [InlineData(true, true, true, "Need")]
    [InlineData(true, true, false, "Need")]
    [InlineData(false, true, false, "Roll")]
    [InlineData(true, false, true, "Greed")]
    [InlineData(true, false, false, "Pass")]
    [InlineData(false, false, true, "Pass")]
    public void LootRollsTakeUpgradesAndLeaveTheRestToPlayers(bool needGreed, bool upgrade, bool onlyBots, string expected)
    {
        Assert.Equal(expected, BotHabits.ChooseRoll(needGreed, upgrade, onlyBots));
    }
}
