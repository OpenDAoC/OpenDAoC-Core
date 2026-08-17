namespace DOL.GS.Quests
{
    /// <summary>
    /// Qualification rules for kill goals.
    ///
    /// <see cref="DQRQuestGoal.GoalType.KillNamed"/> always requires a named mob and may narrow
    /// further with a minimum level and a frontier requirement (both on the step trigger metadata)
    /// plus the step's own TargetRegionID.
    ///
    /// <see cref="DQRQuestGoal.GoalType.Kill"/> shares only the frontier requirement, and only when
    /// the step opts in by setting isFrontier. A plain kill goal without that key is not filtered at
    /// all, so existing quests keep counting every kill of the target.
    /// </summary>
    public static class NamedKillGoalRule
    {
        /// <summary>
        /// Trigger metadata key flagging a kill trigger as a named kill, used when authoring quests.
        /// </summary>
        public const string NamedMetadataKey = "killNamed";

        /// <summary>
        /// Trigger metadata key holding the minimum level the named mob must have.
        /// </summary>
        public const string MinLevelMetadataKey = "minLevel";

        /// <summary>
        /// Trigger metadata key requiring the named mob to die in a frontier zone.
        /// </summary>
        public const string FrontierMetadataKey = "isFrontier";

        public static bool IsFrontierZone(Zone zone)
        {
            return zone != null && zone.IsRvR && !zone.IsBG;
        }

        public static bool Qualifies(
            bool isNamed,
            int targetLevel,
            ushort targetRegionId,
            bool targetInFrontier,
            int minLevel,
            bool requireFrontier,
            ushort requiredRegionId,
            bool requireNamed = true)
        {
            if (requireNamed && !isNamed)
                return false;

            if (minLevel > 0 && targetLevel < minLevel)
                return false;

            if (requireFrontier && !targetInFrontier)
                return false;

            if (requiredRegionId > 0 && targetRegionId != requiredRegionId)
                return false;

            return true;
        }

        public static bool Qualifies(
            GameObject target,
            int minLevel,
            bool requireFrontier,
            ushort requiredRegionId,
            bool requireNamed = true)
        {
            if (target is not GameNPC npc)
                return false;

            return Qualifies(
                isNamed: npc.IsNamed,
                targetLevel: npc.Level,
                targetRegionId: npc.CurrentRegionID,
                targetInFrontier: IsFrontierZone(npc.CurrentZone),
                minLevel: minLevel,
                requireFrontier: requireFrontier,
                requiredRegionId: requiredRegionId,
                requireNamed: requireNamed);
        }
    }
}
