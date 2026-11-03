using System.Collections.Generic;

namespace DOL.GS.Quests
{
    /// <summary>
    /// Satisfaction rules for alternative ("either/or") quest goals.
    ///
    /// Every goal carries a <see cref="DQRQuestGoal.GoalGroup"/>. A group of 0 - the default for every
    /// goal authored before this existed - means the goal is individually required and is satisfied
    /// only by its own progress. Goals sharing a non-zero group are alternatives: as soon as any one
    /// of them reaches its target the whole group counts as satisfied, so the quest can be finished
    /// down either path.
    /// </summary>
    public static class AlternativeGoalRule
    {
        /// <summary>
        /// Whether a goal counts as satisfied for quest completion and goal selection purposes.
        /// </summary>
        public static bool IsSatisfied(IReadOnlyList<DQRQuestGoal> goals, DQRQuestGoal goal)
        {
            if (goal == null)
                return false;

            if (goal.Current >= goal.Target)
                return true;

            if (goal.GoalGroup <= 0 || goals == null)
                return false;

            for (int i = 0; i < goals.Count; i++)
            {
                DQRQuestGoal sibling = goals[i];
                if (sibling == null || sibling.GoalGroup != goal.GoalGroup)
                    continue;

                if (sibling.Current >= sibling.Target)
                    return true;
            }

            return false;
        }
    }
}
