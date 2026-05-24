namespace Blackthorn.UnitTests;

public sealed class TaskmasterQuestTests
{
    [Fact]
    [Trait("Category", "Unit")]
    public void CreatePlayerTask_DoesNotCreateRepeatableQuestRows()
    {
        string repoRoot = FindRepoRoot();
        string taskmasterServicePath = Path.Combine(repoRoot, "GameServer", "ECS-Services", "TaskmasterService.cs");
        string source = File.ReadAllText(taskmasterServicePath);

        Assert.DoesNotContain(
            "GiveQuest(TaskmasterQuest.TASKMASTER_QUEST_ID, false, true)",
            source);
        Assert.Contains(
            "GiveQuest(TaskmasterQuest.TASKMASTER_QUEST_ID, false, false)",
            source);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void PlayerLogin_RemovesDuplicateActiveTaskmasterRows()
    {
        string repoRoot = FindRepoRoot();
        string gamePlayerPath = Path.Combine(repoRoot, "GameServer", "gameobjects", "GamePlayer.cs");
        string source = File.ReadAllText(gamePlayerPath);

        Assert.Contains("RemoveDuplicateActiveTaskmasterQuests(characterDataQuests)", source);
        Assert.Contains("quest.DataQuestID == TaskmasterQuest.TASKMASTER_QUEST_ID && quest.Step > 0", source);
        Assert.Contains("GameServer.Database.DeleteObject(duplicateQuest)", source);
    }

    private static string FindRepoRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "GameServer", "ECS-Services", "TaskmasterService.cs")) &&
                File.Exists(Path.Combine(directory.FullName, "Tests", "UnitTests", "blackthorn", "Blackthorn.UnitTests.csproj")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException("Could not find repository root from test output directory.");
    }
}
