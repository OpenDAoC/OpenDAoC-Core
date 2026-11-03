namespace DOL.GS
{
    /// <summary>
    /// The rules behind resetting the stats a character was created with: who may do it and what it
    /// costs. The /customise command and the /player/base-stats route both ask here, so the launcher
    /// window and the command can never disagree about whether a respec is allowed.
    /// </summary>
    public static class StatRespecPolicy
    {
        /// <summary>
        /// Coin one stat respec costs. It is taken when the new distribution is saved, not when the
        /// window is opened, so a player who changes their mind pays nothing.
        /// </summary>
        public static readonly long RespecCost = Money.GetMoney(0, 0, 1000, 0, 0);

        /// <summary>
        /// Whether the player may reset their starting stats. It is the
        /// <see cref="EStandingBonus.UnlockStatRespec"/> standing bonus that opens it; staff keep the
        /// access they had before it was a bonus at all.
        /// </summary>
        public static bool HasStatRespecUnlock(GamePlayer player)
        {
            if (player == null)
                return false;

            if (player.Client?.Account != null && player.Client.Account.PrivLevel > (uint) ePrivLevel.Player)
                return true;

            return RealmStandingBonusMgr.IsEligibleFor(player: player, bonus: EStandingBonus.UnlockStatRespec, value: out _);
        }

        /// <summary>
        /// True when the player may not respec, with the reason phrased for them. False leaves
        /// <paramref name="message"/> null.
        /// </summary>
        public static bool TryGetLockedMessage(GamePlayer player, out string message)
        {
            if (HasStatRespecUnlock(player))
            {
                message = null;
                return false;
            }

            message = "You have not unlocked stat respecs. It needs the Stat Respec realm standing bonus, granted at realm standing rank 3.";
            return true;
        }

        /// <summary>
        /// True when the player cannot pay for a respec, with the shortfall phrased for them. The
        /// coin itself is taken later, once the new distribution has been validated.
        /// </summary>
        public static bool TryGetCannotAffordMessage(GamePlayer player, out string message)
        {
            if (player != null && player.GetCurrentMoney() >= RespecCost)
            {
                message = null;
                return false;
            }

            message = $"Resetting your starting stats costs {Money.GetString(RespecCost)}, which you do not have.";
            return true;
        }
    }
}
