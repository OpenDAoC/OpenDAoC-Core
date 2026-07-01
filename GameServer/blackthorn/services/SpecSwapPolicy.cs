using System;

namespace DOL.GS
{
    public static class SpecSwapPolicy
    {
        public const int DefaultUnlockedSpecSlots = 2;
        public const int ThirdSpecSlotLoyaltyTier = 3;
        public const int MaximumSpecSlots = 3;
        public const long GoldFallbackCostCopper = 25 * 10000L;

        public static int GetUnlockedSpecSlots(bool isLoyalToCurrentRealm, int loyaltyTier)
        {
            if (isLoyalToCurrentRealm && loyaltyTier >= ThirdSpecSlotLoyaltyTier)
                return MaximumSpecSlots;

            return DefaultUnlockedSpecSlots;
        }

        public static bool IsSpecSlotUnlocked(int specId, bool isLoyalToCurrentRealm, int loyaltyTier)
        {
            return specId >= 1 && specId <= GetUnlockedSpecSlots(isLoyalToCurrentRealm, loyaltyTier);
        }

        public static int GetRemainingStoneSwaps(int investedStoneCount, int usedStoneSwapsLast24Hours)
        {
            return Math.Max(0, investedStoneCount - usedStoneSwapsLast24Hours);
        }
    }
}
