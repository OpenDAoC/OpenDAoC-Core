using DOL.GS.Housing;

namespace DOL.GS
{
    /// <summary>
    /// Which pages of an account vault a player may use. The first page is always theirs; the
    /// second is opened by the <see cref="EStandingBonus.AccountVault"/> bonus.
    ///
    /// A page the player has lost the standing for is never emptied. Its items sit where they have
    /// always sat, and the page opens withdraw only, the same way a repossessed house vault is
    /// handed back by <c>RecoveredHouseVault</c>: nothing new goes in, everything already in it
    /// comes out. Taking the bonus again finds the page exactly as it was left.
    ///
    /// Account vaults are owned per account and realm, and so is realm standing, so the two line up
    /// without any translation.
    /// </summary>
    public static class AccountVaultPolicy
    {
        /// <summary>Pages every account has, with no standing at all.</summary>
        public const int FreePageCount = 1;

        /// <summary>Pages an account vault has in total.</summary>
        public const int PageCount = 2;

        /// <summary>Slots on one page.</summary>
        public const int PageSize = HousingConstants.VaultSize;

        /// <summary>The page a raw account vault DB slot belongs to, or -1 for a slot outside them.</summary>
        public static int GetPageForDbSlot(int dbSlot)
        {
            if (dbSlot < (int) eInventorySlot.AccountVault_First || dbSlot > (int) eInventorySlot.AccountVault_Last)
                return -1;

            return (dbSlot - (int) eInventorySlot.AccountVault_First) / PageSize;
        }

        /// <summary>Whether this player may put items into the given page.</summary>
        public static bool IsPageUnlocked(GamePlayer player, int pageIndex)
        {
            if (pageIndex < 0 || pageIndex >= PageCount)
                return false;

            if (pageIndex < FreePageCount || !RealmStandingService.IsEnabled)
                return true;

            return RealmStandingBonusMgr.IsEligibleFor(player: player, bonus: EStandingBonus.AccountVault, value: out _);
        }

        /// <summary>
        /// Account scoped variant, for delivery code that has a name and a realm rather than a
        /// player in world.
        /// </summary>
        public static bool IsPageUnlocked(string accountName, eRealm realm, int pageIndex)
        {
            if (pageIndex < 0 || pageIndex >= PageCount)
                return false;

            if (pageIndex < FreePageCount || !RealmStandingService.IsEnabled)
                return true;

            return RealmStandingBonusMgr.IsEligibleFor(accountName: accountName, realm: realm, bonus: EStandingBonus.AccountVault, value: out _);
        }

        /// <summary>
        /// The last DB slot an unasked for delivery may land in. Craft orders and the like stop
        /// here rather than dropping an item into a page the owner cannot open.
        /// </summary>
        public static int GetLastDeliverableDbSlot(string accountName, eRealm realm)
        {
            int pages = FreePageCount;

            for (int page = FreePageCount; page < PageCount; page++)
            {
                if (!IsPageUnlocked(accountName, realm, page))
                    break;

                pages++;
            }

            return (int) eInventorySlot.AccountVault_First + (PageSize * pages) - 1;
        }

        /// <summary>Whether the page holds anything, which is the only reason to open a locked one.</summary>
        public static bool HasItems(GamePlayer player, int pageIndex)
        {
            if (player == null || pageIndex < 0 || pageIndex >= PageCount)
                return false;

            return AccountVault.ForPage(player, pageIndex).GetClientInventory(player).Count > 0;
        }

        /// <summary>
        /// Why the player may not open this page, phrased for them, or null when they may. Only a
        /// page that is both locked and empty is refused outright; a locked page with items in it
        /// still opens so they can be taken back.
        /// </summary>
        public static string GetOpenDenial(GamePlayer player, int pageIndex)
        {
            if (IsPageUnlocked(player, pageIndex) || HasItems(player, pageIndex))
                return null;

            return $"That page of your account vault is empty and closed to you. {Requirement}";
        }

        /// <summary>What the player is told when they try to put something into a locked page.</summary>
        public static string GetDepositDenial(GamePlayer player, int pageIndex)
        {
            if (IsPageUnlocked(player, pageIndex))
                return null;

            return $"You can only take items out of that page of your account vault, not put them in. {Requirement}";
        }

        /// <summary>The sentence naming what opens the second page, so the two denials cannot drift.</summary>
        public static string Requirement => $"It needs the {RealmStandingCatalog.GetBonusName(EStandingBonus.AccountVault)} realm standing bonus.";
    }
}
