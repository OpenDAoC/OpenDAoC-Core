using DOL.GS;
using DOL.GS.Quests;
using DOL.Database;
using Blackthorn.GS;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace Blackthorn.UnitTests;

public sealed class RewardQuestSeparationTests
{
    [Fact]
    [Trait("Category", "Unit")]
    public void TemplateAndPlayerProgress_AreDifferentConcreteClasses()
    {
        Assert.NotEqual(typeof(RewardQuestTemplate), typeof(PlayerRewardQuestProgress));
        Assert.False(typeof(RewardQuestTemplate).IsAssignableFrom(typeof(PlayerRewardQuestProgress)));
        Assert.False(typeof(PlayerRewardQuestProgress).IsAssignableFrom(typeof(RewardQuestTemplate)));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void LegacyRewardQuestType_NoLongerExists()
    {
        string removedTypeName = "DOL.GS.Quests.DQ" + "RewardQ";
        Assert.Null(typeof(RewardQuestTemplate).Assembly.GetType(removedTypeName));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void PlayerProgress_IsTheActualQuestRuntime()
    {
        Assert.True(typeof(AbstractQuest).IsAssignableFrom(typeof(PlayerRewardQuestProgress)));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Template_DoesNotContainPlayerProgress()
    {
        BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        Assert.DoesNotContain(
            typeof(RewardQuestTemplate).GetFields(flags),
            field => typeof(PlayerRewardQuestProgress).IsAssignableFrom(field.FieldType));
        Assert.DoesNotContain(
            typeof(RewardQuestTemplate).GetProperties(flags),
            property => typeof(PlayerRewardQuestProgress).IsAssignableFrom(property.PropertyType));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void HeatmapMarkers_AreOwnedOnlyByTheTemplate()
    {
        Assert.NotNull(typeof(RewardQuestTemplate).GetProperty(nameof(RewardQuestTemplate.Markers)));
        Assert.Null(typeof(PlayerRewardQuestProgress).GetProperty("Markers"));
        Assert.Null(typeof(RewardQuestBase).GetProperty("Markers"));

        var templateGoal = new DQRQuestGoal(
            new DBRewardQuestStep { ID = 991_004, InteractInternalIDs = string.Empty },
            quest: null,
            description: "Defeat the monsters",
            DQRQuestGoal.GoalType.Kill,
            index: 1,
            target: 1,
            questItem: null,
            targetobject: "Test monster");
        typeof(DQRQuestGoal)
            .GetMethod("AddMapMarkerGroup", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(templateGoal, new object[]
            {
                new BTUIMapMarker { id = "template-heatmap" },
                new[] { new BTUIQuestMapPoint(100, 200, 0, 1, "test-monster") }
            });

        var progressGoal = new DQRQuestGoal(templateGoal, quest: null);

        Assert.NotEmpty(templateGoal.MapMarkers);
        Assert.Empty(progressGoal.MapMarkers);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void CreatingTemplate_DoesNotInstantiateConfiguredPlayerProgressType()
    {
        TrackingPlayerProgress.ConstructionCount = 0;

        _ = Activator.CreateInstance(
            typeof(RewardQuestTemplate),
            BindingFlags.Instance | BindingFlags.NonPublic,
            binder: null,
            args: new object[]
            {
                new DBRewardQuest
                {
                    ID = 991_001,
                    Name = "Template-only test quest",
                    StartObject = "{}",
                    MinLevel = 1,
                    MaxLevel = 50,
                    MaxCount = 1
                },
                new List<DBRewardQuestStep>(),
                typeof(TrackingPlayerProgress)
            },
            culture: null);

        Assert.Equal(0, TrackingPlayerProgress.ConstructionCount);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void WorldAndPlayerIndexes_UseTheirDedicatedTypes()
    {
        Assert.Equal(
            typeof(IReadOnlyList<RewardQuestTemplate>),
            typeof(GameObject).GetProperty(nameof(GameObject.DataQuestCache))!.PropertyType);

        Type playerIndexType = typeof(GamePlayer)
            .GetField("_activeRewardQuestsById", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .FieldType;

        Assert.Equal(typeof(Dictionary<int, PlayerRewardQuestProgress>), playerIndexType);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void TemplateLookup_FindsActivePlayerProgressByQuestIdentity()
    {
        var definition = new DBRewardQuest
        {
            ID = 991_002,
            UUID = "template-progress-identity-test",
            Name = "Already accepted quest",
            StartObject = "{}",
            MinLevel = 1,
            MaxLevel = 50,
            MaxCount = 1
        };
        var template = (RewardQuestTemplate)Activator.CreateInstance(
            typeof(RewardQuestTemplate),
            BindingFlags.Instance | BindingFlags.NonPublic,
            binder: null,
            args: new object[] { definition, new List<DBRewardQuestStep>(), typeof(PlayerRewardQuestProgress) },
            culture: null)!;
        var progress = (PlayerRewardQuestProgress)RuntimeHelpers.GetUninitializedObject(typeof(PlayerRewardQuestProgress));

        typeof(RewardQuestBase).GetField("m_dataQuest", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(progress, definition);
        typeof(RewardQuestBase).GetField("m_charQuest", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(progress, new DbCharacterXRewardQuest { Step = 1 });

        var player = (GamePlayer)RuntimeHelpers.GetUninitializedObject(typeof(GamePlayer));
        var activeByIdentity = new Dictionary<string, PlayerRewardQuestProgress>(StringComparer.Ordinal)
        {
            ["template-progress-identity-test"] = progress
        };
        typeof(GamePlayer).GetField("_activeRewardQuestsByIdentity", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(player, activeByIdentity);

        AbstractQuest? activeQuest = (AbstractQuest?)typeof(GamePlayer)
            .GetMethod("IsDoingQuestUnsafe", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(player, new object[] { template });

        Assert.Same(progress, activeQuest);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void FinishedQuestIndex_TracksAddAndRemoveByTemplateIdentity()
    {
        var definition = new DBRewardQuest
        {
            ID = 991_003,
            UUID = "finished-template-identity-test",
            Name = "Finished quest index test",
            StartObject = "{}",
            MinLevel = 1,
            MaxLevel = 50,
            MaxCount = 1
        };
        var template = (RewardQuestTemplate)Activator.CreateInstance(
            typeof(RewardQuestTemplate),
            BindingFlags.Instance | BindingFlags.NonPublic,
            binder: null,
            args: new object[] { definition, new List<DBRewardQuestStep>(), typeof(PlayerRewardQuestProgress) },
            culture: null)!;
        var progress = (PlayerRewardQuestProgress)RuntimeHelpers.GetUninitializedObject(typeof(PlayerRewardQuestProgress));
        typeof(RewardQuestBase).GetField("m_dataQuest", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(progress, definition);
        typeof(RewardQuestBase).GetField("m_charQuest", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(progress, new DbCharacterXRewardQuest { Count = 1, Step = 0 });

        var player = (GamePlayer)RuntimeHelpers.GetUninitializedObject(typeof(GamePlayer));
        SetPrivateField(player, "_questListFinished", new List<AbstractQuest>());
        SetPrivateField(player, "_finishedRewardQuestsById", new Dictionary<int, List<PlayerRewardQuestProgress>>());
        SetPrivateField(player, "_finishedRewardQuestsByIdentity", new Dictionary<string, List<PlayerRewardQuestProgress>>(StringComparer.Ordinal));
        SetPrivateField(player, "_questListFinishedLock", Activator.CreateInstance(typeof(System.Threading.Lock))!);

        MethodInfo atLimit = typeof(GamePlayer).GetMethod(
            "HasFinishedRewardQuestAtLimit",
            BindingFlags.Instance | BindingFlags.NonPublic)!;

        player.AddFinishedQuest(progress);
        Assert.True((bool)atLimit.Invoke(player, new object[] { template, 1 })!);

        player.RemoveFinishedQuest(progress);
        Assert.False((bool)atLimit.Invoke(player, new object[] { template, 1 })!);
    }

    private static void SetPrivateField(object target, string fieldName, object value)
    {
        typeof(GamePlayer).GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(target, value);
    }

    private sealed class TrackingPlayerProgress : PlayerRewardQuestProgress
    {
        public static int ConstructionCount { get; set; }

        public TrackingPlayerProgress()
        {
            ConstructionCount++;
        }
    }
}
