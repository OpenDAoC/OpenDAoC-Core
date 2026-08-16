namespace DOL.GS.Quests
{
    /// <summary>
    /// Qualification rules for <see cref="DQRQuestGoal.GoalType.KillNamed"/> goals.
    /// Only named mobs count, and the owning step can narrow that further with a minimum
    /// level and a frontier requirement (both stored on the step trigger metadata) plus the
    /// step's own TargetRegionID.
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
            ushort requiredRegionId)
        {
            if (!isNamed)
                return false;

            if (minLevel > 0 && targetLevel < minLevel)
                return false;

            if (requireFrontier && !targetInFrontier)
                return false;

            if (requiredRegionId > 0 && targetRegionId != requiredRegionId)
                return false;

            return true;
        }

        public static bool Qualifies(GameObject target, int minLevel, bool requireFrontier, ushort requiredRegionId)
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
                requiredRegionId: requiredRegionId);
        }
    }
}
