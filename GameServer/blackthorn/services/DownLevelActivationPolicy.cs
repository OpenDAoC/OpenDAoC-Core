namespace DOL.GS
{
    /// <summary>
    /// Rules governing activation and adjustment of the downlevel effect.
    /// </summary>
    public static class DownLevelActivationPolicy
    {
        public const int InitialActivationCombatLockoutMilliseconds = 2 * 60 * 1000;
        public const int ActiveAdjustmentCombatLockoutMilliseconds = 30 * 1000;

        /// <summary>
        /// A hardcore run plays at its real level: no /downlevel and no group level sync.
        /// </summary>
        public static bool IsHardcoreRun(GamePlayer player)
        {
            return player.HCFlag && !player.HCCompleted;
        }

        public static int GetCombatLockoutMilliseconds(bool hasActiveDownlevel)
        {
            return hasActiveDownlevel
                ? ActiveAdjustmentCombatLockoutMilliseconds
                : InitialActivationCombatLockoutMilliseconds;
        }
    }
}
