namespace DOL.GS
{
    public static class SpecSwapPolicy
    {
        public const int BaseUnlockedSpecSlots = 1;
        public const int StonesRequiredForSecondSpecSlot = 1;
        public const int StonesRequiredForThirdSpecSlot = 2;
        public const int MaximumPermanentStoneUnlocks = 2;
        public const int MaximumSpecSlots = 3;

        public static int GetUnlockedSpecSlots(int investedStoneCount, bool isLoyalToCurrentRealm)
        {
            if (investedStoneCount >= StonesRequiredForThirdSpecSlot && isLoyalToCurrentRealm)
                return MaximumSpecSlots;

            if (investedStoneCount >= StonesRequiredForSecondSpecSlot)
                return 2;

            return BaseUnlockedSpecSlots;
        }

        public static bool IsSpecSlotUnlocked(int specId, int investedStoneCount, bool isLoyalToCurrentRealm)
        {
            return specId >= 1 && specId <= GetUnlockedSpecSlots(investedStoneCount, isLoyalToCurrentRealm);
        }

        public static int GetRequiredStoneCountForSlot(int specId)
        {
            if (specId <= BaseUnlockedSpecSlots)
                return 0;

            if (specId >= MaximumSpecSlots)
                return StonesRequiredForThirdSpecSlot;

            return StonesRequiredForSecondSpecSlot;
        }
    }
}
