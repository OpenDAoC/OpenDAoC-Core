namespace Blackthorn.UnitTests;

public sealed class QuestCacheStartupTests
{
    [Fact]
    [Trait("Category", "Unit")]
    public void CacheExpirationOnlyAppliesToTimedQuests()
    {
        string source = ReadRepoFile("GameServer", "gameobjects", "GameObject.cs");

        Assert.Contains("(EQuestType)quest.Type == EQuestType.DynamicTimed", source);
        Assert.Contains("quest.EndTime < expiredQuestCacheCutoff", source);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ActiveQuestTemplatesArePrioritizedDuringCacheBuild()
    {
        string source = ReadRepoFile("GameServer", "gameobjects", "GameObject.cs");

        Assert.Contains("LoadActiveRewardQuestIdentities()", source);
        Assert.Contains("OrderByDescending(quest => IsActiveRewardQuestTemplate", source);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void DataQuestCacheIsBuiltBeforeServerOpens()
    {
        string source = ReadRepoFile("GameServer", "GameServer.cs");
        int cacheInitialization = source.IndexOf("InitComponent(GameObject.FillDataQuestCache", StringComparison.Ordinal);
        int serverOpen = source.IndexOf("m_status = EGameServerStatus.GSS_Open;", StringComparison.Ordinal);

        Assert.True(cacheInitialization >= 0);
        Assert.True(serverOpen > cacheInitialization);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void JsonQuestBulkLoadingRemainsDisabled()
    {
        string source = ReadRepoFile("GameServer", "blackthorn", "quests", "JsonQuestLoader.cs");
        int method = source.IndexOf("LoadAllQuests(IEnumerable<int> occupiedQuestIds)", StringComparison.Ordinal);
        int disabledReturn = source.IndexOf("//temporary disable", method, StringComparison.Ordinal);
        int directoryCheck = source.IndexOf("if (!Directory.Exists(questDirectory))", method, StringComparison.Ordinal);

        Assert.True(method >= 0);
        Assert.True(disabledReturn > method);
        Assert.True(directoryCheck > disabledReturn);
        Assert.Contains("return loadedQuests;", source[disabledReturn..directoryCheck]);
    }

    private static string ReadRepoFile(params string[] pathParts)
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null)
        {
            string candidate = Path.Combine(new[] { directory.FullName }.Concat(pathParts).ToArray());
            if (File.Exists(candidate))
            {
                return File.ReadAllText(candidate);
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException($"Could not find repository file {Path.Combine(pathParts)}.");
    }
}
