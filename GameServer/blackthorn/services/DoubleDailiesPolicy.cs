namespace DOL.GS
{
    /// <summary>
    /// How many times a player may complete the quest of one daily rotation category inside a
    /// rotation window, which <see cref="EStandingBonus.DoubleDailies"/> doubles.
    ///
    /// The allowance is spent per category, so a holder gets two runs of the solo daily and two of
    /// the group daily rather than two dailies in total. The repeat is the same quest the rotation
    /// has active for the realm, paying what it paid the first time, since the rotation offers one
    /// quest per category and the bonus buys another run of it rather than another quest.
    ///
    /// The count is held per quest row in DbCharacterXRewardQuest against the window it was earned
    /// in, so it survives a relog and resets itself at the next rotation without anything having to
    /// sweep it.
    /// </summary>
    public static class DoubleDailiesPolicy
    {
        /// <summary>Completions of one category a player without the bonus gets per window.</summary>
        public const int BaseCompletionsPerWindow = 1;

        /// <summary>Completions of one category a holder of the bonus gets per window.</summary>
        public const int BonusCompletionsPerWindow = 2;

        /// <summary>Whether the player holds the bonus.</summary>
        public static bool IsHeldBy(GamePlayer player)
        {
            return player != null && RealmStandingBonusMgr.IsEligibleFor(player: player, bonus: EStandingBonus.DoubleDailies, value: out _);
        }

        /// <summary>How many times this player may complete one category this window.</summary>
        public static int GetCompletionsPerWindow(GamePlayer player)
        {
            return IsHeldBy(player) ? BonusCompletionsPerWindow : BaseCompletionsPerWindow;
        }
    }
}
