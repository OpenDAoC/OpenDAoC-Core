using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Reflection;
using System.Runtime.CompilerServices;
using Blackthorn.GS;
using DOL.Database;
using DOL.GS;
using DOL.GS.Quests;

namespace QuestIndicatorBenchmark;

// Set up real runtime objects without starting a server or connecting to a database.
// Reflection is used only during setup, never in measured calls.
public static class QuestIndicatorFixture
{
    public static GamePlayer Player(params AbstractQuest[] quests)
    {
        var player = (GamePlayer)RuntimeHelpers.GetUninitializedObject(typeof(GamePlayer));
        var list = new Dictionary<AbstractQuest, byte>();
        foreach (var quest in quests)
            list.Add(quest, (byte)list.Count);
        SetField(typeof(GamePlayer), player, "_questList", list);
        SetField(typeof(GamePlayer), player, "_questListLock", new System.Threading.Lock());
        return player;
    }

    public static GameNPC Npc(string id)
    {
        var npc = (GameNPC)RuntimeHelpers.GetUninitializedObject(typeof(GameNPC));
        SetField(typeof(GameObject), npc, "m_InternalID", id);
        return npc;
    }

    public static T Quest<T>() where T : PlayerRewardQuestProgress
    {
        var quest = (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
        SetField(typeof(RewardQuestBase), quest, "m_goals", new List<DQRQuestGoal>());
        SetField(typeof(RewardQuestBase), quest, "m_DQcustomProperties", new HybridDictionary());
        SetField(typeof(RewardQuestBase), quest, "m_name", "Indicator fixture");
        quest.FinisherInternalIDs = new List<string>();
        return quest;
    }

    public static DQRQuestGoal Goal(PlayerRewardQuestProgress quest, int id, int index,
        bool completed = false, DQRQuestGoal.GoalType type = DQRQuestGoal.GoalType.Kill)
    {
        var goal = new DQRQuestGoal(new DBRewardQuestStep { ID = id, InteractInternalIDs = "" },
            quest, "Indicator fixture", type, index, 1, null, "Fixture target");
        // Write the same persisted property shape used by player-bound goals without save side effects.
        var properties = (HybridDictionary)typeof(RewardQuestBase)
            .GetField("m_DQcustomProperties", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(quest)!;
        properties[$"step{id}Current"] = completed ? "1" : "0";
        if (quest.QuestPlayer == null)
            goal.Current = completed ? 1 : 0;
        quest.Goals.Add(goal);
        return goal;
    }

    public static void EnableBaseEligibility(DQRQuestGoal goal, PlayerRewardQuestProgress quest)
    {
        goal.Triggers = new List<Trigger>
        {
            new(new DBTrigger { Target = quest.Name }, new List<DBTriggerResult>())
            {
                TriggerResults = new List<TriggerResult>
                {
                    new() { ResultType = ETriggerResult.AdvanceQuestStep }
                }
            }
        };
    }

    private static void SetField(Type type, object target, string name, object value) =>
        type.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(target, value);
}
