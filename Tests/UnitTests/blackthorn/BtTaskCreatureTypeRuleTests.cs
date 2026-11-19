using Blackthorn.GS;
using Blackthorn.GS.Tasks;
using DOL.AI;
using DOL.AI.Brain;
using DOL.Database;
using DOL.GS;
using DOL.GS.Commands;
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
        MobCreatureTypeRuleManager.InitializeCreatureTypeRuleCache(Array.Empty<DbMobCreatureTypeRule>());
    }

    public void Dispose()
    {
        MobCreatureTypeRuleManager.InitializeCreatureTypeRuleCache(Array.Empty<DbMobCreatureTypeRule>());
    }

    [Fact]
    public void GetCreatureTypeNames_WhenNoCustomRuleMatches_ReturnsOnlyBodyType()
    {
        GameNPC mob = CreateMob(
            name: "forest spider",
            bodyType: NpcTemplateMgr.eBodyType.Insect);

        List<string> types = MobCreatureTypeRuleManager.GetCreatureTypeNames(mob);

        Assert.Equal(["insect"], types);
    }

    [Fact]
    public void GetCreatureTypeNames_WhenCustomRuleMatches_DoesNotAddBodyType()
    {
        MobCreatureTypeRuleManager.InitializeCreatureTypeRuleCache(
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

        List<string> types = MobCreatureTypeRuleManager.GetCreatureTypeNames(mob);

        Assert.Equal(["spider"], types);
    }

    [Fact]
    public void GetCreatureTypeNames_WhenMultipleCustomRulesMatch_ReturnsOnlyRarestCustomType()
    {
        GameNPC targetMob = CreateMob(
            name: "widow spider",
            bodyType: NpcTemplateMgr.eBodyType.Insect);

        MobCreatureTypeRuleManager.InitializeCreatureTypeRuleCache(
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
        ],
        [
            targetMob,
            CreateMob(name: "forest spider", bodyType: NpcTemplateMgr.eBodyType.Insect),
            CreateMob(name: "cave spider", bodyType: NpcTemplateMgr.eBodyType.Insect),
            CreateMob(name: "garden spider", bodyType: NpcTemplateMgr.eBodyType.Insect)
        ]);

        List<string> types = MobCreatureTypeRuleManager.GetCreatureTypeNames(targetMob);

        Assert.Equal(["widow"], types);
    }

    [Fact]
    public void GetCreatureTypeNames_WhenRarestCustomTypeHasLowerPriority_ReturnsRarestCustomType()
    {
        GameNPC targetMob = CreateMob(
            name: "stinky pig",
            bodyType: NpcTemplateMgr.eBodyType.Animal);

        MobCreatureTypeRuleManager.InitializeCreatureTypeRuleCache(
        [
            CreateRule(
                creatureType: "pig",
                matchField: "Name",
                matchOperator: "Contains",
                matchValue: "pig",
                priority: 1),
            CreateRule(
                creatureType: "stinky",
                matchField: "Name",
                matchOperator: "Contains",
                matchValue: "stinky",
                priority: 50)
        ],
        [
            targetMob,
            CreateMob(name: "pig", bodyType: NpcTemplateMgr.eBodyType.Animal),
            CreateMob(name: "muddy pig", bodyType: NpcTemplateMgr.eBodyType.Animal),
            CreateMob(name: "old pig", bodyType: NpcTemplateMgr.eBodyType.Animal)
        ]);

        List<string> types = MobCreatureTypeRuleManager.GetCreatureTypeNames(targetMob);

        Assert.Equal(["stinky"], types);
    }

    [Fact]
    public void GetCreatureTypeNames_WhenBodyTypeCustomRuleMatches_ReturnsCustomCreatureTypeOnly()
    {
        MobCreatureTypeRuleManager.InitializeCreatureTypeRuleCache(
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

        List<string> types = MobCreatureTypeRuleManager.GetCreatureTypeNames(mob);

        Assert.Equal(["restless dead"], types);
    }

    [Theory]
    [InlineData("Name", "Contains", "special")]
    [InlineData("Name", "StartsWith", "marker special")]
    [InlineData("Model", "Equals", "7")]
    [InlineData("Flags", "HasFlag", "1")]
    [InlineData("BodyType", "Equals", "7")]
    public void WorldRarity_CountsEveryDuplicateSpawnAndDistinguishesRuleFields(
        string field, string matchOperator, string value)
    {
        GameNPC ordinary = CreateMob("marker", NpcTemplateMgr.eBodyType.Animal);
        GameNPC special = CreateMob("marker", NpcTemplateMgr.eBodyType.Animal);
        switch (field)
        {
            case "Name": special.Name = "marker SpEcIaL"; break;
            case "Model": special.Model = 7; break;
            case "Flags": special.Flags = (GameNPC.eFlags)1; break;
            case "BodyType": special.BodyType = 7; break;
        }

        MobCreatureTypeRuleManager.InitializeCreatureTypeRuleCache(
        [
            CreateRule("common", "Name", "Contains", "marker", 0),
            CreateRule("special", field, matchOperator, value, 10)
        ],
        [ordinary, ordinary, ordinary, special, special, special, special]);

        // Seven common matches and four special matches. Counting signatures
        // instead of spawns would tie and incorrectly select the common rule.
        Assert.Equal(["special"], MobCreatureTypeRuleManager.GetCreatureTypeNames(special));
        Assert.Equal(["common"], MobCreatureTypeRuleManager.GetCreatureTypeNames(ordinary));
    }

    [Fact]
    public void GetCreatureTypeNames_WhenSpecificRuleAndLegacyBodyFallbackMatch_ReturnsSpecificType()
    {
        GameNPC targetMob = CreateMob(
            name: "the moorlich",
            bodyType: NpcTemplateMgr.eBodyType.Undead);

        MobCreatureTypeRuleManager.InitializeCreatureTypeRuleCache(
        [
            CreateRule(
                creatureType: "lich",
                matchField: "Name",
                matchOperator: "Contains",
                matchValue: "lich",
                priority: 0),
            CreateRule(
                creatureType: "undead",
                matchField: "BodyType",
                matchOperator: "Equals",
                matchValue: "Undead",
                priority: 100)
        ],
        [
            targetMob,
            CreateMob(name: "barrow lich", bodyType: NpcTemplateMgr.eBodyType.Undead),
            CreateMob(name: "cave lich", bodyType: NpcTemplateMgr.eBodyType.Undead),
            CreateMob(name: "forgotten lich", bodyType: NpcTemplateMgr.eBodyType.Undead)
        ]);

        List<string> types = MobCreatureTypeRuleManager.GetCreatureTypeNames(targetMob);

        Assert.Equal(["lich"], types);
    }

    [Fact]
    public void BTBodyTypes_WhenCreatureTypeRuleCacheIsRebuilt_RefreshesRaritySelection()
    {
        GameNPC targetMob = CreateMob(
            name: "stinky pig",
            bodyType: NpcTemplateMgr.eBodyType.Animal);
        DbMobCreatureTypeRule[] rules =
        [
            CreateRule(
                creatureType: "pig",
                matchField: "Name",
                matchOperator: "Contains",
                matchValue: "pig",
                priority: 1),
            CreateRule(
                creatureType: "stinky",
                matchField: "Name",
                matchOperator: "Contains",
                matchValue: "stinky",
                priority: 50)
        ];

        MobCreatureTypeRuleManager.InitializeCreatureTypeRuleCache(rules);
        Assert.Equal(["pig"], targetMob.BTBodyTypes);

        MobCreatureTypeRuleManager.InitializeCreatureTypeRuleCache(
            rules,
            [
                targetMob,
                CreateMob(name: "pig", bodyType: NpcTemplateMgr.eBodyType.Animal),
                CreateMob(name: "muddy pig", bodyType: NpcTemplateMgr.eBodyType.Animal),
                CreateMob(name: "old pig", bodyType: NpcTemplateMgr.eBodyType.Animal)
            ]);

        Assert.Equal(["stinky"], targetMob.BTBodyTypes);
    }

    [Fact]
    public void BTBodyTypes_WhenCachedBodyTypeIsStale_RefreshesFromCustomRules()
    {
        MobCreatureTypeRuleManager.InitializeCreatureTypeRuleCache(
        [
            CreateRule(
                creatureType: "scorpion",
                matchField: "Name",
                matchOperator: "Contains",
                matchValue: "cliffhanger",
                priority: 1)
        ]);

        GameNPC mob = CreateMob(
            name: "cliffhanger",
            bodyType: NpcTemplateMgr.eBodyType.Insect);
        SetCachedBtBodyTypes(mob, ["insect"]);

        Assert.Equal(["scorpion"], mob.BTBodyTypes);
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
    public void GetTargetProgressLabel_WhenMobConsGreen_ReturnsNull()
    {
        GamePlayer player = CreatePlayer([], levelToUse: 50);
        GameNPC mob = CreateMob(
            name: "mud frog",
            bodyType: NpcTemplateMgr.eBodyType.Animal,
            level: 40);

        string? label = MobTypeTaskHandler.GetTargetProgressLabel(player, mob);

        Assert.Null(label);
    }

    [Fact]
    public void GetTargetProgressLabel_WhenMobConsBlue_ReturnsDisplayProgress()
    {
        GamePlayer player = CreatePlayer([], levelToUse: 50);
        GameNPC mob = CreateMob(
            name: "mud frog",
            bodyType: NpcTemplateMgr.eBodyType.Animal,
            level: 41);

        string? label = MobTypeTaskHandler.GetTargetProgressLabel(player, mob);

        Assert.Equal("Animal 0/10", label);
    }

    [Fact]
    public void GetTargetProgressLabel_WhenMobIsAControlledPet_ReturnsNull()
    {
        GamePlayer player = CreatePlayer([], levelToUse: 50);
        GameNPC mob = CreateMob(
            name: "underhill companion",
            bodyType: NpcTemplateMgr.eBodyType.Magical,
            level: 50);
        SetMobBrain(mob, new ControlledMobBrain(player));

        string? label = MobTypeTaskHandler.GetTargetProgressLabel(player, mob);

        Assert.Null(label);
    }

    [Fact]
    public void GetTargetProgressLabel_WhenMobIsFriendly_ReturnsNull()
    {
        GamePlayer player = CreatePlayer([], levelToUse: 50);
        GameNPC mob = CreateMob(
            name: "stable horse",
            bodyType: NpcTemplateMgr.eBodyType.Animal,
            level: 50);
        mob.Flags = GameNPC.eFlags.PEACE;

        string? label = MobTypeTaskHandler.GetTargetProgressLabel(player, mob);

        Assert.Null(label);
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

    [Fact]
    public void BuildTaskLines_WhenCreatureAndLocationTasksExist_SeparatesTaskGroups()
    {
        List<TaskCurrentTypeProgressItem> items =
        [
            CreateProgressItem("humanoid", tier: 1, current: 2, category: EBlackthornDailyTaskCategory.mobtype),
            CreateProgressItem("monsters in an RvR zone", tier: 1, current: 0, category: EBlackthornDailyTaskCategory.rvrzone),
            CreateProgressItem("bear", tier: 1, current: 0, category: EBlackthornDailyTaskCategory.mobtype),
            CreateProgressItem("dungeon monsters", tier: 1, current: 0, category: EBlackthornDailyTaskCategory.dungeon),
            CreateProgressItem("horse", tier: 1, current: 0, category: EBlackthornDailyTaskCategory.mobtype)
        ];

        List<string> lines = BtTaskCommandHandler.BuildTaskLines(items);

        Assert.Equal(
        [
            "=== Personal Tasks ===",
            "Slay 0/10 bear (Tier 1)",
            "Slay 0/10 horse (Tier 1)",
            "Slay 2/10 humanoid (Tier 1)",
            " ",
            "Slay 0/10 dungeon monsters (Tier 1)",
            "Slay 0/10 monsters in an RvR zone (Tier 1)"
        ],
        lines);
    }

    [Fact]
    public void ProcessTutorialTask_WhenProgressItemsAreMissing_DoesNotThrow()
    {
        var player = (GamePlayer)RuntimeHelpers.GetUninitializedObject(typeof(GamePlayer));
        MethodInfo? method = typeof(MobTypeTaskHandler).GetMethod(
            "ProcessTutorialTask",
            BindingFlags.Static | BindingFlags.NonPublic);

        Assert.NotNull(method);
        Exception? exception = Record.Exception(() => method.Invoke(null, [player]));

        Assert.Null(exception);
    }

    private static GameNPC CreateMob(string name, NpcTemplateMgr.eBodyType bodyType, byte level = 0)
    {
        var mob = (GameNPC)RuntimeHelpers.GetUninitializedObject(typeof(GameNPC));
        SetMobBrainStorage(mob);
        mob.Name = name;
        mob.BodyType = (ushort)bodyType;
        SetObjectLevel(mob, level);
        return mob;
    }

    private static GamePlayer CreatePlayer(List<TaskCurrentTypeProgressItem> progressItems, byte levelToUse = 0)
    {
        var player = (TestGamePlayer)RuntimeHelpers.GetUninitializedObject(typeof(TestGamePlayer));
        player.TestLevelToUse = levelToUse;
        player.MobTypeTaskProgressItems = progressItems;
        return player;
    }

    private static void SetCachedBtBodyTypes(GameNPC mob, List<string> bodyTypes)
    {
        FieldInfo? field = typeof(GameNPC).GetField("m_BTBodyTypes", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(field);
        field.SetValue(mob, bodyTypes);
    }

    private static void SetObjectLevel(GameObject gameObject, byte level)
    {
        FieldInfo? field = typeof(GameObject).GetField("m_level", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(field);
        field.SetValue(gameObject, level);
    }

    private static void SetMobBrain(GameNPC mob, ABrain brain)
    {
        FieldInfo? field = typeof(GameNPC).GetField("m_ownBrain", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(field);
        field.SetValue(mob, brain);
    }

    private static void SetMobBrainStorage(GameNPC mob)
    {
        FieldInfo? field = typeof(GameNPC).GetField("m_brains", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(field);
        field.SetValue(mob, new System.Collections.ArrayList(1));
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

    private static TaskCurrentTypeProgressItem CreateProgressItem(
        string type,
        int tier,
        int current,
        EBlackthornDailyTaskCategory category = EBlackthornDailyTaskCategory.mobtype)
    {
        return new TaskCurrentTypeProgressItem
        {
            Type = type,
            Category = category,
            Tier = tier,
            Current = current,
            Max = 10
        };
    }

    private sealed class TestGamePlayer : GamePlayer
    {
        public TestGamePlayer() : base(null!, null!)
        {
        }

        public byte TestLevelToUse { get; set; }

        public override byte LevelToUse => TestLevelToUse;
    }
}
