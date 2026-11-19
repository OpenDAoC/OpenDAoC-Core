using DOL.GS;
using DOL.GS.Quests;
using DOL.Database;
using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace Blackthorn.UnitTests;

public sealed class QuestDependencyQualificationTests
{
    private const BindingFlags InstanceFields = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

    [Fact]
    [Trait("Category", "Unit")]
    public void Dependencies_RequireEveryNamedFinishedQuest_IgnoringCase()
    {
        RewardQuestTemplate template = Template(991_100, "Dependent quest", "first lore quest||SECOND LORE QUEST");
        GamePlayer player = Player();

        Assert.False(template.CheckQuestQualification(null, player));

        PlayerRewardQuestProgress first = Finished(991_101, "First Lore Quest");
        player.AddFinishedQuest(first);
        Assert.False(template.CheckQuestQualification(null, player));

        PlayerRewardQuestProgress second = Finished(991_102, "Second Lore Quest");
        player.AddFinishedQuest(second);
        Assert.True(template.CheckQuestQualification(null, player));

        player.RemoveFinishedQuest(first);
        Assert.False(template.CheckQuestQualification(null, player));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Dependencies_DoNotMatchPartialNames_AndEmptyDependencyPasses()
    {
        GamePlayer player = Player();
        player.AddFinishedQuest(Finished(991_111, "Lore Quest Part One"));

        Assert.False(Template(991_112, "Partial", "Lore Quest").CheckQuestQualification(null, player));
        Assert.False(Template(991_113, "Padded", " Lore Quest Part One").CheckQuestQualification(null, player));
        Assert.True(Template(991_114, "Separators only", "|").CheckQuestQualification(null, player));
        Assert.True(Template(991_115, "Exact", "lore quest part one").CheckQuestQualification(null, player));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void NonDailyRewardQuestsAreNotOfferedByDailyQuestGivers()
    {
        RewardQuestTemplate template = Template(991_116, "Non-daily daily-giver quest", string.Empty);

        Assert.False(template.CheckQuestQualification(new GameNPC { GuildName = "Daily Quest" }, Player()));
    }

    private static RewardQuestTemplate Template(int id, string name, string dependency)
    {
        var definition = new DBRewardQuest
        {
            ID = id,
            UUID = $"dependency-template-{id}",
            Name = name,
            StartObject = "{}",
            MinLevel = 1,
            MaxLevel = 50,
            MaxCount = 1,
            QuestDependency = dependency
        };
        var template = (RewardQuestTemplate)Activator.CreateInstance(
            typeof(RewardQuestTemplate),
            BindingFlags.Instance | BindingFlags.NonPublic,
            binder: null,
            args: new object[] { definition, new List<DBRewardQuestStep>(), typeof(PlayerRewardQuestProgress) },
            culture: null)!;
        if (template.Goals.Count == 0)
            template.Goals.Add(new DQRQuestGoal(new DBRewardQuestStep { ID = 1, InteractInternalIDs = "" },
                template, "Dependency step", DQRQuestGoal.GoalType.Kill, 0, 1, null, "Dependency target"));
        return template;
    }

    private static PlayerRewardQuestProgress Finished(int id, string name)
    {
        var definition = new DBRewardQuest { ID = id, UUID = $"dependency-finished-{id}", Name = name, StartObject = "{}", MaxCount = 1 };
        var progress = (PlayerRewardQuestProgress)RuntimeHelpers.GetUninitializedObject(typeof(PlayerRewardQuestProgress));
        typeof(RewardQuestBase).GetField("m_dataQuest", InstanceFields)!.SetValue(progress, definition);
        typeof(RewardQuestBase).GetField("m_questID", InstanceFields)!.SetValue(progress, id);
        typeof(RewardQuestBase).GetField("m_name", InstanceFields)!.SetValue(progress, name);
        typeof(RewardQuestBase).GetField("m_charQuest", InstanceFields)!.SetValue(progress, new DbCharacterXRewardQuest { Count = 1, Step = 0 });
        return progress;
    }

    private static GamePlayer Player()
    {
        var player = (GamePlayer)RuntimeHelpers.GetUninitializedObject(typeof(GamePlayer));
        // Field initialisers do not run on an uninitialised object; create the quest bookkeeping
        // collections the qualification check reads.
        foreach (FieldInfo field in typeof(GamePlayer).GetFields(InstanceFields | BindingFlags.DeclaredOnly))
        {
            if (!(field.Name.StartsWith("_quest") || field.Name.StartsWith("_finished") || field.Name.StartsWith("_active") || field.Name.StartsWith("_staticEncounter")))
                continue;
            if (field.GetValue(player) != null) continue;
            Type type = field.FieldType;
            if (type == typeof(System.Threading.Lock))
                field.SetValue(player, new System.Threading.Lock());
            else if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Dictionary<,>) && type.GetGenericArguments()[0] == typeof(string))
                field.SetValue(player, Activator.CreateInstance(type, field.Name == "_finishedRewardQuestsByName" || field.Name == "_finishedRewardQuestsByDailyCategory" || field.Name == "_activeQuestsByInstanceIdentity"
                    ? StringComparer.OrdinalIgnoreCase
                    : StringComparer.Ordinal));
            else if (type.IsGenericType && typeof(IEnumerable).IsAssignableFrom(type) && type.GetConstructor(Type.EmptyTypes) != null)
                field.SetValue(player, Activator.CreateInstance(type));
        }
        typeof(GameObject).GetField("m_level", InstanceFields)!.SetValue(player, (byte)20);
        return player;
    }
}
