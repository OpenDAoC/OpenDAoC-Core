using Blackthorn.GS;
using Blackthorn.GS.Tasks;
using DOL.Database;
using DOL.GS;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace Blackthorn.UnitTests;

[CollectionDefinition(CollectionName, DisableParallelization = true)]
public sealed class BtTaskCreatureTypeRuleTestCollection
{
    public const string CollectionName = "BtTask creature type rule tests";
}

[Collection(BtTaskCreatureTypeRuleTestCollection.CollectionName)]
public sealed class BtTaskCreatureTypeRuleTests : IDisposable
{
    public BtTaskCreatureTypeRuleTests()
    {
        GroupTaskQuestManager.InitializeCreatureTypeRuleCache(Array.Empty<DbMobCreatureTypeRule>());
    }

    public void Dispose()
    {
        GroupTaskQuestManager.InitializeCreatureTypeRuleCache(Array.Empty<DbMobCreatureTypeRule>());
    }

    [Fact]
    public void GetCreatureTypeNames_WhenNoCustomRuleMatches_ReturnsOnlyBodyType()
    {
        GameNPC mob = CreateMob(
            name: "forest spider",
            bodyType: NpcTemplateMgr.eBodyType.Insect);

        List<string> types = GroupTaskQuestManager.GetCreatureTypeNames(mob);

        Assert.Equal(["insect"], types);
    }

    [Fact]
    public void GetCreatureTypeNames_WhenCustomRuleMatches_DoesNotAddBodyType()
    {
        GroupTaskQuestManager.InitializeCreatureTypeRuleCache(
        [
            CreateRule(
                creatureType: "spider",
                matchField: "Name",
                matchOperator: "Contains",
                matchValue: "spider",
                priority: 10)
        ]);

        GameNPC mob = CreateMob(
            name: "forest spider",
            bodyType: NpcTemplateMgr.eBodyType.Insect);

        List<string> types = GroupTaskQuestManager.GetCreatureTypeNames(mob);

        Assert.Equal(["spider"], types);
    }

    [Fact]
    public void GetCreatureTypeNames_WhenMultipleCustomRulesMatch_ReturnsAllCustomTypesWithoutBodyType()
    {
        GroupTaskQuestManager.InitializeCreatureTypeRuleCache(
        [
            CreateRule(
                creatureType: "spider",
                matchField: "Name",
                matchOperator: "Contains",
                matchValue: "spider",
                priority: 20),
            CreateRule(
                creatureType: "widow",
                matchField: "Name",
                matchOperator: "Contains",
                matchValue: "widow",
                priority: 5)
        ]);

        GameNPC mob = CreateMob(
            name: "widow spider",
            bodyType: NpcTemplateMgr.eBodyType.Insect);

        List<string> types = GroupTaskQuestManager.GetCreatureTypeNames(mob);

        Assert.Equal(["widow", "spider"], types);
    }

    [Fact]
    public void GetCreatureTypeNames_WhenBodyTypeCustomRuleMatches_ReturnsCustomCreatureTypeOnly()
    {
        GroupTaskQuestManager.InitializeCreatureTypeRuleCache(
        [
            CreateRule(
                creatureType: "restless dead",
                matchField: "BodyType",
                matchOperator: "Equals",
                matchValue: "Undead",
                priority: 1)
        ]);

        GameNPC mob = CreateMob(
            name: "restless soldier",
            bodyType: NpcTemplateMgr.eBodyType.Undead);

        List<string> types = GroupTaskQuestManager.GetCreatureTypeNames(mob);

        Assert.Equal(["restless dead"], types);
    }

    [Fact]
    public void SelectMobTypeTaskToProgress_WhenMatchingTypesAreUnstarted_UsesFirstMatchingType()
    {
        string? selected = MobTypeTaskHandler.SelectMobTypeTaskToProgress(
            [],
            ["pig", "stinky"]);

        Assert.Equal("pig", selected);
    }

    [Fact]
    public void SelectMobTypeTaskToProgress_WhenSameTierTaskAlreadyStarted_KeepsStartedTask()
    {
        string? selected = MobTypeTaskHandler.SelectMobTypeTaskToProgress(
            [
                CreateProgressItem("pig", tier: 1, current: 1),
                CreateProgressItem("stinky", tier: 1, current: 0)
            ],
            ["pig", "stinky"]);

        Assert.Equal("pig", selected);
    }

    [Fact]
    public void SelectMobTypeTaskToProgress_WhenLaterMatchingTypeHasLowerTier_UsesLowerTierTask()
    {
        string? selected = MobTypeTaskHandler.SelectMobTypeTaskToProgress(
            [
                CreateProgressItem("pig", tier: 2, current: 1),
                CreateProgressItem("stinky", tier: 1, current: 0)
            ],
            ["pig", "stinky"]);

        Assert.Equal("stinky", selected);
    }

    [Fact]
    public void GetTargetProgressLabel_WhenMobHasMatchingTask_ReturnsDisplayProgress()
    {
        GamePlayer player = CreatePlayer(
        [
            CreateProgressItem("magical", tier: 1, current: 6)
        ]);
        GameNPC mob = CreateMob(
            name: "wrath sprite",
            bodyType: NpcTemplateMgr.eBodyType.Magical);

        string? label = MobTypeTaskHandler.GetTargetProgressLabel(player, mob);

        Assert.Equal("Magical 6/10", label);
    }

    [Fact]
    public void GetTargetProgressLabel_WhenTaskIsUnstarted_ReturnsZeroProgressForFirstTier()
    {
        GamePlayer player = CreatePlayer([]);
        GameNPC mob = CreateMob(
            name: "forest spider",
            bodyType: NpcTemplateMgr.eBodyType.Insect);

        string? label = MobTypeTaskHandler.GetTargetProgressLabel(player, mob);

        Assert.Equal("Insect 0/10", label);
    }

    [Fact]
    public void GetWorldMobTasks_WhenMobIsInDungeon_ReturnsDungeonTask()
    {
        IReadOnlyList<WorldMobTaskDefinition> tasks = MobTypeTaskHandler.GetWorldMobTasks(
            isDungeon: true,
            isRvR: false);

        WorldMobTaskDefinition task = Assert.Single(tasks);
        Assert.Equal("dungeon monsters", task.Type);
        Assert.Equal(EBlackthornDailyTaskCategory.dungeon, task.Category);
        Assert.Equal("Dungeon Task", task.MessagePrefix);
    }

    [Fact]
    public void GetWorldMobTasks_WhenMobIsInRvRZone_ReturnsRvRZoneTask()
    {
        IReadOnlyList<WorldMobTaskDefinition> tasks = MobTypeTaskHandler.GetWorldMobTasks(
            isDungeon: false,
            isRvR: true);

        WorldMobTaskDefinition task = Assert.Single(tasks);
        Assert.Equal("monsters in an RvR zone", task.Type);
        Assert.Equal(EBlackthornDailyTaskCategory.rvrzone, task.Category);
        Assert.Equal("RvR Zone Task", task.MessagePrefix);
    }

    [Fact]
    public void GetWorldMobTasks_WhenMobIsDungeonAndRvR_ReturnsBothLocationTasks()
    {
        IReadOnlyList<WorldMobTaskDefinition> tasks = MobTypeTaskHandler.GetWorldMobTasks(
            isDungeon: true,
            isRvR: true);

        Assert.Equal(2, tasks.Count);
        Assert.Contains(tasks, task =>
            task.Type == "dungeon monsters" &&
            task.Category == EBlackthornDailyTaskCategory.dungeon);
        Assert.Contains(tasks, task =>
            task.Type == "monsters in an RvR zone" &&
            task.Category == EBlackthornDailyTaskCategory.rvrzone);
    }

    [Fact]
    public void CreateWorldMobTaskProgressItem_UsesWorldTierTarget()
    {
        TaskCurrentTypeProgressItem item = MobTypeTaskHandler.CreateWorldMobTaskProgressItem(
            "monsters in an RvR zone",
            EBlackthornDailyTaskCategory.rvrzone,
            tier: 2);

        Assert.Equal("monsters in an RvR zone", item.Type);
        Assert.Equal(EBlackthornDailyTaskCategory.rvrzone, item.Category);
        Assert.Equal(2, item.Tier);
        Assert.Equal(0, item.Current);
        Assert.Equal(MobTypeTaskHandler.CalculateTargetForTier(2), item.Max);
    }

    private static GameNPC CreateMob(string name, NpcTemplateMgr.eBodyType bodyType)
    {
        var mob = (GameNPC)RuntimeHelpers.GetUninitializedObject(typeof(GameNPC));
        mob.Name = name;
        mob.BodyType = (ushort)bodyType;
        SetCachedBtBodyTypes(mob, GroupTaskQuestManager.GetCreatureTypeNames(mob));
        return mob;
    }

    private static GamePlayer CreatePlayer(List<TaskCurrentTypeProgressItem> progressItems)
    {
        var player = (GamePlayer)RuntimeHelpers.GetUninitializedObject(typeof(GamePlayer));
        player.MobTypeTaskProgressItems = progressItems;
        return player;
    }

    private static void SetCachedBtBodyTypes(GameNPC mob, List<string> bodyTypes)
    {
        FieldInfo? field = typeof(GameNPC).GetField("m_BTBodyTypes", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(field);
        field.SetValue(mob, bodyTypes);
    }

    private static DbMobCreatureTypeRule CreateRule(
        string creatureType,
        string matchField,
        string matchOperator,
        string matchValue,
        int priority)
    {
        return new DbMobCreatureTypeRule
        {
            CreatureType = creatureType,
            MatchField = matchField,
            MatchOperator = matchOperator,
            MatchValue = matchValue,
            Priority = priority,
            Enabled = true
        };
    }

    private static TaskCurrentTypeProgressItem CreateProgressItem(string type, int tier, int current)
    {
        return new TaskCurrentTypeProgressItem
        {
            Type = type,
            Category = EBlackthornDailyTaskCategory.mobtype,
            Tier = tier,
            Current = current,
            Max = 10
        };
    }
}
