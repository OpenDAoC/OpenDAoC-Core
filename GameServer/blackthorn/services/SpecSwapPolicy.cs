namespace DOL.GS
{
    /// <summary>
    /// How many saved specs a character may hold. Both slots beyond the first are opened by the
    /// <see cref="EStandingBonus.UnlockSpecSwap"/> realm standing step unlock and nothing else: the
    /// first step, at rank 2, opens two, and the second, at rank 6, opens a third.
    /// </summary>
    public static class SpecSwapPolicy
    {
        public const int BaseUnlockedSpecSlots = 2;
        public const int MaximumSpecSlots = 3;

        /// <summary>The step of the standing unlock that opens the third spec slot.</summary>
        public const int ThirdSlotStandingTier = 2;

        /// <summary>The rank that step is reached at, for messages that have to name it.</summary>
        public const int ThirdSlotStandingRank = 6;

        /// <summary>
        /// How many slots the standing step has opened. Whether the player may use them at all is a
        /// separate question, answered by <see cref="SpecSwapService.HasSpecSwapUnlock"/>.
        /// </summary>
        public static int GetUnlockedSpecSlots(int standingTier)
        {
            return standingTier >= ThirdSlotStandingTier ? MaximumSpecSlots : BaseUnlockedSpecSlots;
        }

        public static bool IsSpecSlotUnlocked(int specId, int standingTier)
        {
            return specId >= 1 && specId <= GetUnlockedSpecSlots(standingTier);
        }
    }
}
