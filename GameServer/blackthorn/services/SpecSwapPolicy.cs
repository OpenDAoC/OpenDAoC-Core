using System;

namespace DOL.GS
{
    public static class SpecSwapPolicy
    {
        public const int BaseUnlockedSpecSlots = 2;
        public const int StonesRequiredForSecondSpecSlot = 1;
        public const int StonesRequiredForThirdSpecSlot = 2;
        public const int MaximumPermanentStoneUnlocks = 2;
        public const int MaximumSpecSlots = 3;
        public const long PaidSpecSwapCost = 250000;

        public static int GetUnlockedSpecSlots(int investedStoneCount, bool isLoyalToCurrentRealm)
        {
            return isLoyalToCurrentRealm ? MaximumSpecSlots : BaseUnlockedSpecSlots;
        }

        public static bool IsSpecSlotUnlocked(int specId, int investedStoneCount, bool isLoyalToCurrentRealm)
        {
            return specId >= 1 && specId <= GetUnlockedSpecSlots(investedStoneCount, isLoyalToCurrentRealm);
        }

        public static int GetRequiredStoneCountForFreeSwap(int specId)
        {
            if (specId <= BaseUnlockedSpecSlots)
                return specId <= 1 ? 0 : StonesRequiredForSecondSpecSlot;

            if (specId >= MaximumSpecSlots)
                return StonesRequiredForThirdSpecSlot;

            return StonesRequiredForSecondSpecSlot;
        }

        public static int GetRequiredStoneCountForSlot(int specId)
        {
            return GetRequiredStoneCountForFreeSwap(specId);
        }

        public static int GetFreeSpecSwapSlots(int investedStoneCount)
        {
            return Math.Min(MaximumSpecSlots, Math.Max(1, 1 + investedStoneCount));
        }

        public static bool IsSpecSwapFeeWaived(int specId, int investedStoneCount, bool hasFreeRespecEligibility = false)
        {
            return specId >= 1
                && specId <= MaximumSpecSlots
                && (hasFreeRespecEligibility || investedStoneCount >= GetRequiredStoneCountForFreeSwap(specId));
        }
    }
}
