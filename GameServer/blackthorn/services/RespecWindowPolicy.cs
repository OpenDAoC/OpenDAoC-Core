using System;

namespace DOL.GS
{
    public static class RespecWindowPolicy
    {
        public const int StandardWindowHours = 24;
        public const int RealmLoyalWindowHours = 48;

        public static int GetFreeWindowHours(bool isLoyalToCurrentRealm)
        {
            return isLoyalToCurrentRealm ? RealmLoyalWindowHours : StandardWindowHours;
        }

        public static bool IsWithinFreeLevelRespecWindow(double playedTimeSinceLevelSeconds, bool isLoyalToCurrentRealm)
        {
            double totalHours = TimeSpan.FromSeconds(Math.Max(0, playedTimeSinceLevelSeconds)).TotalHours;
            return totalHours <= GetFreeWindowHours(isLoyalToCurrentRealm);
        }

        public static bool IsWithinFreeLevelRespecWindow(GamePlayer player)
        {
            if (player == null)
                return false;

            bool isLoyalToCurrentRealm = player.Client != null && RealmLoyaltyService.IsLoyalTo(player.Client, player.Realm);
            return IsWithinFreeLevelRespecWindow(player.PlayedTimeSinceLevel, isLoyalToCurrentRealm);
        }

        public static int GetFreeWindowHours(GamePlayer player)
        {
            bool isLoyalToCurrentRealm = player?.Client != null && RealmLoyaltyService.IsLoyalTo(player.Client, player.Realm);
            return GetFreeWindowHours(isLoyalToCurrentRealm);
        }
    }
}
