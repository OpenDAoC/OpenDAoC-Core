namespace Blackthorn.UnitTests;

public sealed class AreaQuestCompletionTests
{
    [Fact]
    [Trait("Category", "Unit")]
    public void AreaQuest_OnlyAttemptsAutoCompleteAfterStepAdvances()
    {
        string repoRoot = FindRepoRoot();
        string areaQuestPath = Path.Combine(repoRoot, "GameServer", "blackthorn", "quests", "AreaQuest.cs");
        string source = File.ReadAllText(areaQuestPath);

        Assert.Contains(
            "if (advanced)\r\n            {\r\n                TryAutoCompleteAreaTask(obj);\r\n            }",
            source.ReplaceLineEndings("\r\n"));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void RewardQuest_FinishQuestGuardsAgainstDuplicatePayout()
    {
        string repoRoot = FindRepoRoot();
        string rewardQuestPath = Path.Combine(repoRoot, "GameServer", "quests", "QuestsMgr", "rewardquests", "DataQuestRewardQuest.cs");
        string source = File.ReadAllText(rewardQuestPath);

        Assert.Contains(
            "if (isFinished || m_charQuest.Step == 0 || !m_questPlayer.QuestList.ContainsKey(this)) return false;",
            source);
        Assert.Contains("isFinished = true;", source);
    }

    private static string FindRepoRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "quests", "AreaQuest.cs")) &&
                File.Exists(Path.Combine(directory.FullName, "Tests", "UnitTests", "blackthorn", "Blackthorn.UnitTests.csproj")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException("Could not find repository root from test output directory.");
    }
}
