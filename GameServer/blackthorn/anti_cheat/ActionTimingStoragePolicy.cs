using System;

namespace DOL.GS.AntiCheat
{
    public static class ActionTimingStoragePolicy
    {
        public const int CaptureEventLimit = 512;
        public const int CaptureDurationSeconds = 120;
        public static bool DifferentActions(ActionTimingKey first, ActionTimingKey second) =>
            first != second && (string.IsNullOrWhiteSpace(first.Name) ||
                !string.Equals(first.Name, second.Name, StringComparison.OrdinalIgnoreCase));

        public static bool HasDifferentActions(ActionTimingKey[] actions)
        {
            for (int i = 1; i < actions.Length; i++)
                if (DifferentActions(actions[0], actions[i])) return true;
            return false;
        }

        public static bool CanRecord(int ordinal, DateTime startedAt, DateTime observedAt) =>
            ordinal < CaptureEventLimit && observedAt <= startedAt.AddSeconds(CaptureDurationSeconds);
    }
}
