namespace DOL.GS
{
    public static class HomelandProtection
    {
        public const int EnemyDamage = 10_000;

        public static bool ShouldDamagePlayer(eRealm playerRealm, ushort regionId, bool isRvRZone, uint privilegeLevel = (uint)ePrivLevel.Player)
        {
            if (privilegeLevel >= (uint)ePrivLevel.GM || isRvRZone || playerRealm is < eRealm.Albion or > eRealm.Hibernia)
                return false;

            eRealm homelandRealm = regionId switch
            {
                239 => eRealm.Albion,
                240 => eRealm.Midgard,
                241 => eRealm.Hibernia,
                _ => eRealm.None
            };

            return homelandRealm != eRealm.None && homelandRealm != playerRealm;
        }

        public static void ApplyTo(GamePlayer player, Zone zone)
        {
            if (player == null || zone == null || !player.IsAlive)
                return;

            if (ShouldDamagePlayer(player.Realm, zone.ZoneRegion.ID, zone.IsRvR, player.Client.Account.PrivLevel))
                player.TakeDamage(null, eDamageType.Natural, EnemyDamage, 0);
        }
    }
}
