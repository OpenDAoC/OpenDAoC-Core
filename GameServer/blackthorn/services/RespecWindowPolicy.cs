using System;

namespace DOL.GS
{
    public static class RespecWindowPolicy
    {
        public const int FreeWindowHours = 24;

        public static bool IsWithinFreeLevelRespecWindow(double playedTimeSinceLevelSeconds)
        {
            double totalHours = TimeSpan.FromSeconds(Math.Max(0, playedTimeSinceLevelSeconds)).TotalHours;
            return totalHours <= FreeWindowHours;
        }

        public static bool IsEligibleForFreeRespec(bool isI50, double playedTimeSinceLevelSeconds)
        {
            return isI50 || IsWithinFreeLevelRespecWindow(playedTimeSinceLevelSeconds);
        }

        public static bool IsEligibleForFreeRespec(GamePlayer player)
        {
            if (player == null)
                return false;

            return IsEligibleForFreeRespec(CharacterModeRules.IsI50(player), player.PlayedTimeSinceLevel);
        }

        public static bool IsWithinFreeLevelRespecWindow(GamePlayer player)
        {
            return player != null && IsWithinFreeLevelRespecWindow(player.PlayedTimeSinceLevel);
        }
    }
}
