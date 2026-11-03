using DOL.Events;

namespace DOL.GS.Quests
{
    /// <summary>
    /// Qualification rules for the capture goals.
    ///
    /// <see cref="DQRQuestGoal.GoalType.CaptureScoutCamp"/> and <see cref="DQRQuestGoal.GoalType.CaptureKeep"/>
    /// both count a capture the player was credited with, optionally narrowed by the step's
    /// TargetRegionID, a frontier requirement, and - for keeps - a minimum keep level. All three
    /// narrowings are opt-in, so a step that sets none of them counts every capture.
    /// </summary>
    public static class CaptureGoalRule
    {
        /// <summary>
        /// Trigger metadata key holding the minimum level the captured keep must have.
        /// Scouting posts have no level and are never rejected by it.
        /// </summary>
        public const string MinKeepLevelMetadataKey = "minKeepLevel";

        public static bool Qualifies(
            ushort capturedRegionId,
            bool capturedInFrontier,
            int capturedLevel,
            ushort requiredRegionId,
            bool requireFrontier,
            int minLevel)
        {
            if (requiredRegionId > 0 && capturedRegionId != requiredRegionId)
                return false;

            if (requireFrontier && !capturedInFrontier)
                return false;

            if (minLevel > 0 && capturedLevel < minLevel)
                return false;

            return true;
        }

        public static bool Qualifies(
            ICapturedObjectiveEventArgs captureArgs,
            ushort requiredRegionId,
            bool requireFrontier,
            int minLevel)
        {
            if (captureArgs == null)
                return false;

            return Qualifies(
                capturedRegionId: captureArgs.CapturedRegionID,
                capturedInFrontier: captureArgs.CapturedInFrontier,
                capturedLevel: captureArgs.CapturedLevel,
                requiredRegionId: requiredRegionId,
                requireFrontier: requireFrontier,
                minLevel: minLevel);
        }
    }
}
