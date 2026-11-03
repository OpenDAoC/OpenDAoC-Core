using Blackthorn.GS;
using DOL.Database;
using DOL.GS;
using DOL.GS.Quests;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace Blackthorn.UnitTests;

public sealed class TaskmasterQuestTests
{
    [Fact]
    [Trait("Category", "Unit")]
    public void LegacyButtonAssignment_ReportsNpcOnlyCompletion()
    {
        var task = (TaskmasterQuest)RuntimeHelpers.GetUninitializedObject(typeof(TaskmasterQuest));
        typeof(RewardQuestBase).GetField("m_finishType", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(task, (int)eQuestFinishType.Button);

        RewardQuestBase quest = task;
        Assert.Equal((int)eQuestFinishType.None, quest.FinishType);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void RemoteCompletion_IsRejectedBeforeChangingQuestState()
    {
        var task = (TaskmasterQuest)RuntimeHelpers.GetUninitializedObject(typeof(TaskmasterQuest));
        var player = (GamePlayer)RuntimeHelpers.GetUninitializedObject(typeof(GamePlayer));
        var npc = (GameNPC)RuntimeHelpers.GetUninitializedObject(typeof(GameNPC));

        Assert.False(task.FinishQuest(null));
        Assert.False(task.FinishQuest(player));
        Assert.False(task.FinishQuest(npc));
    }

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

    [Fact]
    [Trait("Category", "Unit")]
    public void NewTask_ResetsReusedQuestRowProgress()
    {
        string repoRoot = FindRepoRoot();
        string taskmasterServiceSource = File.ReadAllText(Path.Combine(repoRoot, "GameServer", "ECS-Services", "TaskmasterService.cs"));
        string taskmasterQuestSource = File.ReadAllText(Path.Combine(repoRoot, "GameServer", "blackthorn", "quests", "TaskmasterQuest.cs"));

        Assert.Contains("task.ResetForNewAssignment();", taskmasterServiceSource);
        Assert.Contains("public void ResetForNewAssignment()", taskmasterQuestSource);
        Assert.Contains("Current = 0;", taskmasterQuestSource);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Completion_PaysRewardOnlyAfterQuestFinishes()
    {
        string repoRoot = FindRepoRoot();
        string source = File.ReadAllText(Path.Combine(repoRoot, "GameServer", "ECS-Services", "TaskmasterService.cs"));

        int finishIndex = source.IndexOf("if (!task.FinishQuest(npc))", StringComparison.Ordinal);
        int rewardIndex = source.IndexOf("long awardXP", StringComparison.Ordinal);

        Assert.True(finishIndex >= 0);
        Assert.True(rewardIndex > finishIndex);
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
