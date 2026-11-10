using System;
using DOL.GS;

namespace Blackthorn.GS.QuestDirector;

/// <summary>Calculates player-facing Quest Director experience rewards.</summary>
internal static class QuestDirectorRewardCalculator
{
    private const int EpicQuestRewardYellowsWorth = 2;

    /// <summary>Epic quests, and quests with experience="epic", pay level-scaled yellow-con experience.</summary>
    internal static bool UsesEpicExperience(QuestDirectorDefinition definition) =>
        definition != null && (definition.Rewards.EpicExperience || QuestDirectorNavigationService.IsEpicQuest(definition));

    internal static long GetExperience(GamePlayer player, QuestDirectorDefinition definition)
    {
        if (definition == null)
            return 0;

        if (!UsesEpicExperience(definition) || player == null)
            return definition.Rewards.Experience;

        return GetExperienceForLevel(definition, player.Level);
    }

    internal static long GetExperienceForLevel(QuestDirectorDefinition definition, int playerLevel)
    {
        if (definition == null)
            return 0;

        if (!UsesEpicExperience(definition))
            return definition.Rewards.Experience;

        long yellowExperience = GetExperienceForLiving(playerLevel);
        return CalculateEpicReward(playerLevel, yellowExperience, EpicQuestRewardYellowsWorth);
    }

    internal static long CalculateEpicReward(int level, long yellowExperience, int yellowsWorth)
    {
        if (level <= 0 || yellowExperience <= 0 || yellowsWorth <= 0)
            return 0;

        return checked((long)level * yellowExperience * yellowsWorth);
    }

    private static long GetExperienceForLiving(int level)
    {
        try
        {
            return GameServer.ServerRules.GetExperienceForLiving(level);
        }
        catch (NullReferenceException)
        {
            level = Math.Max(0, level);
            return level < GameLiving.XPForLiving.Length
                ? GameLiving.XPForLiving[level]
                : 0;
        }
    }
}
