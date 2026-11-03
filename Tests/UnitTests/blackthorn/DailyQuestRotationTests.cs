using Blackthorn.GS;
using DOL.Database;

namespace Blackthorn.UnitTests;

public sealed class DailyQuestRotationTests
{
    private const int RotationHour = 20;
    private const int EasternOffsetHours = -5;

    [Fact]
    [Trait("Category", "Unit")]
    public void RotationWindow_StartsAtTheConfiguredHourInUtc()
    {
        // 8pm at UTC-5 is 01:00 UTC the following day.
        (DateTime rotationStartUtc, _) = DailyQuestRotationManager.GetRotationWindow(
            utcNow: new DateTime(2026, 8, 15, 3, 0, 0, DateTimeKind.Utc),
            rotationHour: RotationHour,
            utcOffsetHours: EasternOffsetHours);

        Assert.Equal(new DateTime(2026, 8, 15, 1, 0, 0, DateTimeKind.Utc), rotationStartUtc);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void RotationWindow_ChangesDayAcrossTheRotationHour()
    {
        // 19:59 and 20:01 local on the same calendar day belong to different windows.
        (_, int beforeDay) = DailyQuestRotationManager.GetRotationWindow(
            utcNow: new DateTime(2026, 8, 15, 0, 59, 0, DateTimeKind.Utc),
            rotationHour: RotationHour,
            utcOffsetHours: EasternOffsetHours);

        (_, int afterDay) = DailyQuestRotationManager.GetRotationWindow(
            utcNow: new DateTime(2026, 8, 15, 1, 1, 0, DateTimeKind.Utc),
            rotationHour: RotationHour,
            utcOffsetHours: EasternOffsetHours);

        Assert.Equal(20260813, beforeDay);
        Assert.Equal(20260814, afterDay);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void RotationWindow_JustAfterLocalMidnightBelongsToThePreviousDay()
    {
        // 00:30 local on the 15th is still inside the window that opened at 8pm on the 14th.
        (DateTime rotationStartUtc, int rotationDay) = DailyQuestRotationManager.GetRotationWindow(
            utcNow: new DateTime(2026, 8, 15, 5, 30, 0, DateTimeKind.Utc),
            rotationHour: RotationHour,
            utcOffsetHours: EasternOffsetHours);

        Assert.Equal(20260814, rotationDay);
        Assert.Equal(new DateTime(2026, 8, 15, 1, 0, 0, DateTimeKind.Utc), rotationStartUtc);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void RotationWindow_IsStableForEveryInstantInsideTheWindow()
    {
        DateTime windowStart = new DateTime(2026, 8, 15, 1, 0, 0, DateTimeKind.Utc);

        (DateTime firstStart, int firstDay) = DailyQuestRotationManager.GetRotationWindow(windowStart, RotationHour, EasternOffsetHours);
        (DateTime lastStart, int lastDay) = DailyQuestRotationManager.GetRotationWindow(windowStart.AddHours(23).AddMinutes(59), RotationHour, EasternOffsetHours);

        Assert.Equal(firstStart, lastStart);
        Assert.Equal(firstDay, lastDay);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void PickNextQuestId_NeverReturnsThePreviousQuest()
    {
        int[] pool = { 100, 200, 300, 400 };

        // Walk every possible random draw to prove the excluded quest is unreachable.
        for (int draw = 0; draw < pool.Length; draw++)
        {
            int picked = DailyQuestRotationManager.PickNextQuestId(pool, excludedQuestId: 300, randomBelow: _ => draw);
            Assert.NotEqual(300, picked);
            Assert.Contains(picked, pool);
        }
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void PickNextQuestId_CoversEveryEligibleQuest()
    {
        int[] pool = { 10, 20, 30 };
        HashSet<int> picked = new();

        for (int draw = 0; draw < pool.Length - 1; draw++)
        {
            picked.Add(DailyQuestRotationManager.PickNextQuestId(pool, excludedQuestId: 20, randomBelow: _ => draw));
        }

        Assert.Equal(new HashSet<int> { 10, 30 }, picked);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void PickNextQuestId_RepeatsWhenThePoolHasASingleQuest()
    {
        int[] pool = { 42 };

        Assert.Equal(42, DailyQuestRotationManager.PickNextQuestId(pool, excludedQuestId: 42, randomBelow: _ => 0));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void PickNextQuestId_ReturnsNothingForAnEmptyPool()
    {
        Assert.Equal(0, DailyQuestRotationManager.PickNextQuestId(Array.Empty<int>(), excludedQuestId: 0, randomBelow: _ => 0));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void PickNextQuestId_ClampsOutOfRangeRandomDraws()
    {
        int[] pool = { 1, 2, 3 };

        Assert.Contains(DailyQuestRotationManager.PickNextQuestId(pool, excludedQuestId: 2, randomBelow: _ => -1), pool);
        Assert.Contains(DailyQuestRotationManager.PickNextQuestId(pool, excludedQuestId: 2, randomBelow: _ => 99), pool);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Categories_AreParsedFromTheConfiguredList()
    {
        DOL.GS.ServerProperties.Properties.DAILY_QUEST_ROTATION_CATEGORIES = "Daily;Daily_Group";

        Assert.Equal(new[] { "Daily", "Daily_Group" }, DailyQuestRotationManager.GetCategories());
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Categories_IgnoreBlankEntriesSurroundingWhitespaceAndDuplicates()
    {
        DOL.GS.ServerProperties.Properties.DAILY_QUEST_ROTATION_CATEGORIES = " Daily ; ;Daily_Group;daily;";

        Assert.Equal(new[] { "Daily", "Daily_Group" }, DailyQuestRotationManager.GetCategories());
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void IsRotationCategory_MatchesCaseInsensitivelyAndRejectsUnknownCategories()
    {
        DOL.GS.ServerProperties.Properties.DAILY_QUEST_ROTATION_CATEGORIES = "Daily;Daily_Group";

        Assert.True(DailyQuestRotationManager.IsRotationCategory("daily"));
        Assert.True(DailyQuestRotationManager.IsRotationCategory("DAILY_GROUP"));
        Assert.False(DailyQuestRotationManager.IsRotationCategory("Introduction"));
        Assert.False(DailyQuestRotationManager.IsRotationCategory(""));
        Assert.False(DailyQuestRotationManager.IsRotationCategory(null));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void RecordCompletion_StartsTheCountInANewWindow()
    {
        DateTime windowStartUtc = new DateTime(2026, 8, 15, 1, 0, 0, DateTimeKind.Utc);
        DbCharacterXRewardQuest charQuest = new();

        DailyQuestRotationManager.RecordCompletion(charQuest, windowStartUtc);

        Assert.Equal(windowStartUtc, charQuest.DailyWindowStartUtc);
        Assert.Equal(1, charQuest.DailyWindowCount);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void RecordCompletion_AddsToTheCountInsideTheSameWindow()
    {
        DateTime windowStartUtc = new DateTime(2026, 8, 15, 1, 0, 0, DateTimeKind.Utc);
        DbCharacterXRewardQuest charQuest = new();

        DailyQuestRotationManager.RecordCompletion(charQuest, windowStartUtc);
        DailyQuestRotationManager.RecordCompletion(charQuest, windowStartUtc);

        Assert.Equal(2, charQuest.DailyWindowCount);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void RecordCompletion_ForgetsAnEarlierWindowRatherThanAddingToIt()
    {
        DateTime firstWindowStartUtc = new DateTime(2026, 8, 15, 1, 0, 0, DateTimeKind.Utc);
        DateTime secondWindowStartUtc = firstWindowStartUtc.AddDays(1);
        DbCharacterXRewardQuest charQuest = new();

        DailyQuestRotationManager.RecordCompletion(charQuest, firstWindowStartUtc);
        DailyQuestRotationManager.RecordCompletion(charQuest, firstWindowStartUtc);
        DailyQuestRotationManager.RecordCompletion(charQuest, secondWindowStartUtc);

        Assert.Equal(secondWindowStartUtc, charQuest.DailyWindowStartUtc);
        Assert.Equal(1, charQuest.DailyWindowCount);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void GetWindowCompletions_CountsOnlyTheCurrentWindow()
    {
        DateTime windowStartUtc = new DateTime(2026, 8, 15, 1, 0, 0, DateTimeKind.Utc);
        DbCharacterXRewardQuest charQuest = new();

        DailyQuestRotationManager.RecordCompletion(charQuest, windowStartUtc);
        DailyQuestRotationManager.RecordCompletion(charQuest, windowStartUtc);

        Assert.Equal(2, DailyQuestRotationManager.GetWindowCompletions(charQuest, windowStartUtc));
        Assert.Equal(0, DailyQuestRotationManager.GetWindowCompletions(charQuest, windowStartUtc.AddDays(1)));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void GetWindowCompletions_FallsBackToTheCompletionInstantForARowWrittenBeforeTheCounter()
    {
        DateTime windowStartUtc = new DateTime(2026, 8, 15, 1, 0, 0, DateTimeKind.Utc);
        DbCharacterXRewardQuest completedThisWindow = new() { LastCompletedUtc = windowStartUtc.AddHours(2) };
        DbCharacterXRewardQuest completedLastWindow = new() { LastCompletedUtc = windowStartUtc.AddHours(-2) };

        Assert.Equal(1, DailyQuestRotationManager.GetWindowCompletions(completedThisWindow, windowStartUtc));
        Assert.Equal(0, DailyQuestRotationManager.GetWindowCompletions(completedLastWindow, windowStartUtc));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void GetWindowCompletions_IgnoresAQuestThatWasNeverCompleted()
    {
        Assert.Equal(0, DailyQuestRotationManager.GetWindowCompletions(new DbCharacterXRewardQuest(), new DateTime(2026, 8, 15, 1, 0, 0, DateTimeKind.Utc)));
        Assert.Equal(0, DailyQuestRotationManager.GetWindowCompletions(null, new DateTime(2026, 8, 15, 1, 0, 0, DateTimeKind.Utc)));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Categories_AreRebuiltWhenThePropertyChanges()
    {
        DOL.GS.ServerProperties.Properties.DAILY_QUEST_ROTATION_CATEGORIES = "Daily";
        Assert.Equal(new[] { "Daily" }, DailyQuestRotationManager.GetCategories());

        DOL.GS.ServerProperties.Properties.DAILY_QUEST_ROTATION_CATEGORIES = "Daily;Daily_Group;Daily_Raid";
        Assert.Equal(new[] { "Daily", "Daily_Group", "Daily_Raid" }, DailyQuestRotationManager.GetCategories());
        Assert.True(DailyQuestRotationManager.IsRotationCategory("Daily_Raid"));
    }
}
