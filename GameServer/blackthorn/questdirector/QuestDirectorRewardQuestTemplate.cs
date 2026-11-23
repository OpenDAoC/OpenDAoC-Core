using System.Collections.Generic;
using DOL.Database;
using DOL.GS.Quests;

namespace Blackthorn.GS.QuestDirector;

/// <summary>
/// Native reward-quest presentation for a Quest Director definition. The Director remains
/// authoritative for runtime progress, while this template supplies the standard DAoC quest UI.
/// </summary>
public sealed class QuestDirectorRewardQuestTemplate : RewardQuestTemplate
{
    internal QuestDirectorRewardQuestTemplate(
        QuestDirectorDefinition definition,
        DBRewardQuest rewardQuest,
        List<DBRewardQuestStep> steps)
        : base(rewardQuest, steps)
    {
        DirectorDefinition = definition;
    }

    public QuestDirectorDefinition DirectorDefinition { get; }

    public override bool CheckQuestQualification(DOL.GS.GameObject giver, DOL.GS.GamePlayer player) =>
        QuestDirectorRegistry.CanStart(DirectorDefinition.Id, player);

    public override long EffectiveRewardXP(DOL.GS.GamePlayer player)
    {
        if (!QuestDirectorRewardCalculator.ScalesWithPlayerLevel(DirectorDefinition))
            return base.EffectiveRewardXP(player);

        return QuestDirectorRewardCalculator.GetExperience(player, DirectorDefinition);
    }

    public override long EffectiveRewardXPForLevel(int playerLevel)
    {
        if (!QuestDirectorRewardCalculator.ScalesWithPlayerLevel(DirectorDefinition))
            return base.EffectiveRewardXPForLevel(playerLevel);

        return QuestDirectorRewardCalculator.GetExperienceForLevel(DirectorDefinition, playerLevel);
    }

    public override long EffectiveRewardXPForLevel(int playerLevel, bool capRewardToPlayerLevel)
    {
        if (!QuestDirectorRewardCalculator.ScalesWithPlayerLevel(DirectorDefinition))
            return base.EffectiveRewardXPForLevel(playerLevel, capRewardToPlayerLevel);

        return QuestDirectorRewardCalculator.GetExperienceForLevel(DirectorDefinition, playerLevel);
    }
}
